using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using StarterNG.Application.Abstractions;
using StarterNG.Domain;
using StarterNG.Domain.Sceneries;
using StarterNG.Infrastructure.Adapters;

namespace StarterNG.Infrastructure.Sceneries;

public sealed class SceneryRepository : ISceneryRepository
{
    private const char ExcludedPrefix = '$';

    private readonly IFileSystem _files;
    private readonly IGamePaths _paths;
    private readonly IDiagnosticsLog _log;
    private readonly SceneryParser _parser;
    private readonly IStoredScenarioText? _storedTexts;

    /// <summary>The scenery folders' files and folders, listed once per load of them all.</summary>
    private readonly CaseInsensitivePaths _names;

    /// <param name="storedTexts">The text of a scenario stored only; without it such a scenario is not listed.</param>
    public SceneryRepository(IFileSystem files, IGamePaths paths, IDiagnosticsLog log, SceneryParser parser,
                             IStoredScenarioText? storedTexts = null)
    {
        _files = files;
        _paths = paths;
        _log = log;
        _parser = parser;
        _storedTexts = storedTexts;
        _names = new CaseInsensitivePaths(files, keepListings: true);
    }

    public IReadOnlyList<Scenery> LoadAll(IProgress<SceneryLoadProgress>? progress = null)
    {
        _names.Forget();
        var files = SceneryFiles().ToList();
        var loaded = new ConcurrentBag<Scenery>();
        int total = Math.Max(1, files.Count);
        int done = 0;

        Parallel.ForEach(files,
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
            file =>
            {
                var scenery = LoadOne(file);
                if (scenery is not null)
                    loaded.Add(scenery);

                progress?.Report(new SceneryLoadProgress(Interlocked.Increment(ref done), total,
                                                         Path.GetFileName(file)));
            });

        return loaded.ToList();
    }

    public Scenery? Load(string path)
    {
        _names.Forget();
        return LoadOne(path);
    }

    public IReadOnlyList<string>? ListFiles() =>
        _files.DirectoryExists(_paths.Scenery) ? SceneryFiles().ToList() : null;

    public IReadOnlyList<string> OwnFiles(string path) =>
        !_files.FileExists(path) && StoredFile(path) is { } stored ? new[] { path, stored } : new[] { path };

    public string? Simulator => _storedTexts?.Simulator;

    private Scenery? LoadOne(string path)
    {
        try
        {
            // Looked at ahead of the reading: changed meanwhile, it counts as changed.
            var sources = new Dictionary<string, FileStamp?> { [path] = FileStamp.Of(_files, path) };
            var encodings = new Dictionary<string, Encoding>(StringComparer.Ordinal);
            if (OwnBytes(path, sources) is not { } ownBytes)
                return null;

            // With its own .sbt the scenery's terrain comes from it, and the simulator
            // passes its terrain includes over without opening them.
            // Watched with the text: made by the simulator on a load, or removed, it changes the scenery too.
            string sbtName = Path.GetFileNameWithoutExtension(path) + ".sbt";
            string? sbt = ResolveInclude(sbtName);
            bool binaryTerrain = sbt is not null;
            string sbtPath = Path.Combine(_paths.Scenery, sbt ?? sbtName);
            sources[sbtPath] = FileStamp.Of(_files, sbtPath);
            // The maps in their packages, the files they were read from can be gone.
            string? missedBy = null;
            var index = ReadIndex(path, sources, simulator => missedBy = simulator);
            bool OpensInclude(string name) =>
                Opens(name) || index.Value?.Holds(name) == true ||
                (binaryTerrain && SimulatorNames.Lower(name).Contains("_ter.scm"));

            (string File, string Text)? ReadInclude(string name)
            {
                string? file = ResolveInclude(name);
                string full = Path.Combine(_paths.Scenery, file ?? name.Replace('\\', '/'));
                sources[full] = FileStamp.Of(_files, full);
                if (file is null)
                    return FromIndex(name);

                string included = LegacyText.Decode(_files.ReadAllBytes(full), out var encoding);
                encodings[file] = encoding;
                return (file, included);
            }

            // A file there wins over its text in the index: it may have been edited since.
            (string File, string Text)? FromIndex(string name)
            {
                if (index.Value?.Text(name) is not { } bytes)
                    return null;

                string file = name.Replace('\\', '/');
                string included = LegacyText.Decode(bytes, out var encoding);
                encodings[file] = encoding;
                return (file, included);
            }

            string own = LegacyText.Decode(ownBytes, out var ownEncoding);
            string text = SceneryIncludes.Inline(own, ReadInclude);
            var scenery = _parser.Parse(path, text, OpensInclude, LoadsVehicle);
            scenery.HasCompanionTimetable = binaryTerrain;
            scenery.Sources = sources;
            scenery.IndexMissedBy = missedBy;
            scenery.TextEncoding = ownEncoding;
            scenery.IncludeEncodings = encodings;
            return scenery;
        }
        catch (Exception ex)
        {
            _log.Log($"scenery/{Path.GetFileName(path)}", ex);
            return null;
        }
    }

    /// <summary>
    /// The bytes of the scenery file; of a scenario stored only, with its file gone, the text the
    /// simulator gives of its stored scenario, which is watched then. Null when there is neither.
    /// </summary>
    private byte[]? OwnBytes(string path, Dictionary<string, FileStamp?> sources)
    {
        if (_files.FileExists(path))
            return _files.ReadAllBytes(path);

        if (_storedTexts is null || StoredFile(path) is not { } stored)
            return null;

        sources[stored] = FileStamp.Of(_files, stored);
        return _storedTexts.Read(Path.GetFileName(path));
    }

    /// <summary>The stored scenario of a scenario, or null where there is none.</summary>
    private string? StoredFile(string path) =>
        ResolveInclude($"source/files/{Path.GetFileName(path)}.eu07") is { } stored
            ? Path.Combine(_paths.Scenery, stored)
            : null;

    /// <summary>
    /// The index the simulator wrote of the scenery beside the packages of its maps, if
    /// there is one it reads. Watched with the text: a conversion writes it anew. The
    /// simulator writes it in the binary form of the world source, whose text form it
    /// gives on asking; one written before is of the text form. Read when an include is
    /// first looked for in it, so that the simulator is asked only for a scenery whose
    /// files are gone.
    /// </summary>
    /// <param name="missed">Told the simulator that was asked and gave no index that can be read.</param>
    private Lazy<ScenarioIndex?> ReadIndex(string path, Dictionary<string, FileStamp?> sources, Action<string> missed)
    {
        string name = ScenarioIndex.FileName(path);
        string? file = ResolveInclude(name);
        string full = Path.Combine(_paths.Scenery, file ?? name);
        sources[full] = FileStamp.Of(_files, full);
        return new Lazy<ScenarioIndex?>(() =>
        {
            if (file is null)
                return null;
            byte[] bytes = _files.ReadAllBytes(full);
            if (!ScenarioIndex.IsBinary(bytes))
                return ScenarioIndex.Parse(bytes);
            if (_storedTexts is null)
                return null;

            // Looked at ahead of the asking: picked meanwhile, another one counts as another.
            string simulator = _storedTexts.Simulator;
            var index = _storedTexts.Index(Path.GetFileName(path)) is { } given ? ScenarioIndex.Parse(given) : null;
            if (index is null)
                missed(simulator);
            return index;
        });
    }

    /// <summary>
    /// Whether the simulator opens a file of the scenery folder named so: whatever the
    /// case of its letters, on Linux too. A shade more lenient than eu07 there, which
    /// folds only the letters A to Z and of two folders named alike takes the first.
    /// </summary>
    private bool Opens(string name) => ResolveInclude(name) is not null;

    /// <summary>
    /// Whether the simulator finds a vehicle's definition - its .fiz, named after its
    /// .mmd, in its folder under dynamic - whatever the case of the letters. Without
    /// it the simulator leaves the vehicle out; a folder there all the same, empty,
    /// makes no difference.
    /// </summary>
    private bool LoadsVehicle(string folder, string mmd) =>
        _names.Resolve(_paths.Dynamic, $"{folder}/{mmd}.fiz") is not null;

    /// <summary>
    /// An include's file as it is named on disk, from the scenery folder, whatever
    /// the case of its letters - as Windows, or Wine, finds it: whose consists the
    /// copy written for a start carries in place of the include, so they come along
    /// on Linux too.
    /// </summary>
    private string? ResolveInclude(string name) => _names.Resolve(_paths.Scenery, name);

    private IEnumerable<string> SceneryFiles()
    {
        var files = _files.GetFiles(_paths.Scenery, "*.scn")
                          .Where(path => Path.GetFileName(path).FirstOrDefault() != ExcludedPrefix)
                          .ToList();
        return _storedTexts is null ? files : files.Concat(StoredOnlyScenarios());
    }

    /// <summary>
    /// The scenarios stored only, named as their files would be: a stored scenario whose
    /// <c>.scn</c> is not there. The simulator loads them from the packages of the world source.
    /// </summary>
    private IEnumerable<string> StoredOnlyScenarios()
    {
        string folder = Path.Combine(_paths.Scenery, "source", "files");
        if (!_files.DirectoryExists(folder))
            yield break;

        const string extension = ".eu07";
        foreach (string stored in _files.GetFiles(folder, "*.scn" + extension))
        {
            string scenario = Path.GetFileName(stored)[..^extension.Length];
            if (scenario.FirstOrDefault() != ExcludedPrefix && !Opens(scenario))
                yield return Path.Combine(_paths.Scenery, scenario);
        }
    }
}
