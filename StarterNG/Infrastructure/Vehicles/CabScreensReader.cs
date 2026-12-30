using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using StarterNG.Application.Abstractions;
using StarterNG.Infrastructure.Adapters;

namespace StarterNG.Infrastructure.Vehicles;

/// <summary>A screen of a cab drawn by a Python script.</summary>
/// <param name="Surface">Its script with the folder, as python.viewport names it.</param>
/// <param name="Count">How many of the driver's cab show it: the simulator opens a window for each.</param>
public sealed record CabScreen(string Surface, int Count);

/// <summary>
/// The Python screens of a vehicle: the pyscreen: entries of its .mmd and of what it includes, read as the simulator
/// reads them (vehicle/cab/setup.cpp, utilities/parser.cpp), so that their names are the ones it looks for.
/// </summary>
public sealed class CabScreensReader
{
    private const int MaxIncludeDepth = 8;

    // The largest .mmd of the game has some tens of thousands; one of more includes itself over and over.
    private const int MaxWords = 500_000;

    private readonly IFileSystem _files;
    private readonly IGamePaths _paths;
    private readonly IDiagnosticsLog _log;
    private readonly CaseInsensitivePaths _names;

    public CabScreensReader(IFileSystem files, IGamePaths paths, IDiagnosticsLog log)
    {
        _files = files;
        _paths = paths;
        _log = log;
        _names = new CaseInsensitivePaths(files);
    }

    /// <summary>The screens of the vehicle, each once, in the order of the file; none when it cannot be read.</summary>
    /// <param name="dataFolder">Its folder under dynamic, as the scenery writes it.</param>
    /// <param name="mmdFile">The name of its .mmd, with the extension or without.</param>
    public IReadOnlyList<CabScreen> Read(string? dataFolder, string? mmdFile)
    {
        if (string.IsNullOrWhiteSpace(dataFolder) || string.IsNullOrWhiteSpace(mmdFile))
            return Array.Empty<CabScreen>();

        string folder = dataFolder.Replace('\\', '/').Trim('/');
        string file = mmdFile.EndsWith(".mmd", StringComparison.OrdinalIgnoreCase) ? mmdFile : mmdFile + ".mmd";
        var words = new List<string>();
        try
        {
            if (_names.Find(_paths.Dynamic, folder, directory: true) is not { } directory)
                return Array.Empty<CabScreen>();
            Collect(words, directory, file, Array.Empty<string>(), 0);
        }
        catch (Exception ex)
        {
            _log.Log($"reading the screens of {folder}/{file}", ex);
            return Array.Empty<CabScreen>();
        }

        return Screens(words, $"dynamic/{folder}/".ToLowerInvariant());
    }

    private static IReadOnlyList<CabScreen> Screens(List<string> words, string baseFolder)
    {
        // Setting up the cab of the first end, the simulator reads on over the other end's, up to the engine room's.
        int from = words.IndexOf("cab1definition:");
        int to = from < 0 ? -1 : words.IndexOf("cab0definition:", from);
        var counts = new OrderedDictionary<string, int>(StringComparer.Ordinal);
        for (int at = words.IndexOf("pyscreen:"); at >= 0; at = words.IndexOf("pyscreen:", at + 1))
        {
            if (ScriptAt(words, at + 1) is not { Length: > 0 } script)
                continue;
            string surface = script.Contains('/') ? script : baseFolder + script;
            bool inCab = from < 0 || (at > from && (to < 0 || at < to));
            counts[surface] = counts.GetValueOrDefault(surface) + (inCab ? 1 : 0);
        }
        return counts.Select(pair => new CabScreen(pair.Key, Math.Max(1, pair.Value))).ToList();
    }

    // "{ script target: submodel ... }", or the older "submodel script".
    private static string? ScriptAt(List<string> words, int at) => words.ElementAtOrDefault(at + 1);

    private void Collect(List<string> words, string directory, string file, IReadOnlyList<string> parameters, int depth)
    {
        if (depth > MaxIncludeDepth || _names.Find(directory, file) is not { } path)
            return;

        var own = Words(LegacyText.Decode(_files.ReadAllBytes(path)));
        for (int i = 0; i < own.Count && words.Count < MaxWords; i++)
        {
            string word = WithParameters(own[i], parameters);
            if (word != "include")
            {
                words.Add(word);
                continue;
            }

            if (++i >= own.Count)
                return;
            string included = WithParameters(own[i], parameters);
            var given = new List<string>();
            while (++i < own.Count && own[i] != "end")
                given.Add(WithParameters(own[i], parameters));
            // Always from the folder of the vehicle, whichever file includes it.
            Collect(words, directory, included, given, depth + 1);
        }
    }

    /// <summary>The word with each "(p1)" in it replaced by that parameter of the include; one not given is "none".</summary>
    private static string WithParameters(string word, IReadOnlyList<string> parameters)
    {
        if (parameters.Count == 0)
            return word;

        for (int at = word.IndexOf("(p", StringComparison.Ordinal); at >= 0;)
        {
            int close = word.IndexOf(')', at);
            if (close < 0)
                break;
            string value = int.TryParse(word[(at + 2)..close], out int number) && number >= 1 && number <= parameters.Count
                ? parameters[number - 1]
                : "none";
            word = word[..at] + value + word[(close + 1)..];
            at = word.IndexOf("(p", at + value.Length, StringComparison.Ordinal);
        }
        return word;
    }

    /// <summary>The words of the text in lower case, without its comments; what quotes enclose is one word.</summary>
    private static List<string> Words(string text)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (quoted)
            {
                word.Append(c);
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] is '/' or '*')
            {
                string end = text[i + 1] == '/' ? "\n" : "*/";
                int close = text.IndexOf(end, i + 2, StringComparison.Ordinal);
                End();
                i = close < 0 ? text.Length : close + end.Length - 1;
            }
            else if (char.IsWhiteSpace(c) || c == ';')
            {
                End();
            }
            else
            {
                word.Append(char.ToLowerInvariant(c));
            }
        }
        End();
        return words;

        void End()
        {
            if (word.Length > 0)
                words.Add(word.ToString());
            word.Clear();
        }
    }
}
