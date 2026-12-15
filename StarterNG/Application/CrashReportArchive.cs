using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using StarterNG.Application.Abstractions;

namespace StarterNG.Application;

/// <summary>
/// The crash reports the simulator leaves in crashdumps/crash_*/, each packed once into the starter's own folder
/// (starter/crash-reports/) as a .zip named after its report folder, ready to attach to a bug report. Nothing leaves the computer. A package that is there is the
/// whole state: a report without one is packed, one with one is left alone. The archive keeps the newest packages up to
/// <see cref="MaxPackages"/> and <see cref="MaxBytes"/>; the simulator's own folders are never touched.
/// </summary>
public sealed class CrashReportArchive
{
    public const string ArchiveFolderName = "crash-reports";
    public const int MaxPackages = 20;
    public const long MaxBytes = 200L * 1024 * 1024;

    /// <summary>
    /// How long a report without log.txt is left to the simulator: it writes crash.json before it copies the log, and an
    /// error report while it goes on running.
    /// </summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(10);

    private readonly IFileSystem _files;
    private readonly IGamePaths _paths;
    private readonly IDiagnosticsLog _log;
    private readonly IClock _clock;
    private readonly CrashPackageBuilder _builder;
    private readonly System.Threading.Lock _packing = new();

    public CrashReportArchive(IFileSystem files, IGamePaths paths, IDiagnosticsLog log, IClock clock, CrashPackageBuilder builder)
    {
        _files = files;
        _paths = paths;
        _log = log;
        _clock = clock;
        _builder = builder;
    }

    /// <summary>Where the simulator leaves its reports.</summary>
    public string Folder => _paths.FromRoot("crashdumps");

    /// <summary>Where the packages are kept: the starter's folder, apart from the simulator's.</summary>
    public string ArchiveFolder => Path.Combine(_paths.StarterConfig, ArchiveFolderName);

    /// <summary>The report folders, each with its crash.json, oldest first (their names start with the time).</summary>
    public IReadOnlyList<string> Reports()
    {
        try
        {
            if (!_files.DirectoryExists(Folder))
                return Array.Empty<string>();
            return _files.GetDirectories(Folder)
                         .Where(folder => Path.GetFileName(folder).StartsWith("crash_", StringComparison.Ordinal))
                         .Where(folder => _files.FileExists(Path.Combine(folder, "crash.json")))
                         .OrderBy(folder => folder, StringComparer.Ordinal)
                         .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Log("looking for crash reports", ex);
            return Array.Empty<string>();
        }
    }

    /// <summary>The report folder a dump of it lies in, or null for a dump outside one.</summary>
    public string? ReportOf(string dump)
    {
        string? folder = Path.GetDirectoryName(dump);
        return folder is not null && _files.FileExists(Path.Combine(folder, "crash.json")) ? folder : null;
    }

    /// <summary>The package of a report folder, whether it is there yet or not.</summary>
    public string PackageOf(string folder) => Path.Combine(ArchiveFolder, Path.GetFileName(folder) + ".zip");

    /// <summary>
    /// The report in <paramref name="folder"/> packed into the archive, unless it is there already; the package, or null
    /// when the report can't be read or the package can't be written (said in the log).
    /// </summary>
    public string? Archive(string folder)
    {
        lock (_packing)
        {
            string? package = Pack(folder);
            Prune(keep: package);
            return package is not null && _files.FileExists(package) ? package : null;
        }
    }

    /// <summary>
    /// After a crash: the report the simulator left beside <paramref name="dump"/> packed into the archive; the package,
    /// or null for no dump, a dump outside a report folder, or a report that can't be packed.
    /// </summary>
    public string? ArchiveOfDump(string? dump) =>
        dump is not null && ReportOf(dump) is { } folder ? Archive(folder) : null;

    /// <summary>
    /// Every report not yet in the archive packed into it; the packages made now. A report the simulator may still be
    /// writing (<see cref="IsReady"/>) is left for the next pass. A report older than the oldest package kept is not
    /// packed: the limits of the archive removed its package, or would remove it as soon as it was made.
    /// </summary>
    public IReadOnlyList<string> ArchiveNew()
    {
        lock (_packing)
        {
            var made = new List<string>();
            string? oldestKept = Packages().Select(Path.GetFileNameWithoutExtension).LastOrDefault();
            foreach (string folder in Reports().Where(folder => !_files.FileExists(PackageOf(folder))))
            {
                if (oldestKept is not null && string.CompareOrdinal(Path.GetFileName(folder), oldestKept) < 0)
                    continue;
                if (!IsReady(folder))
                    continue;
                if (Pack(folder) is { } package)
                    made.Add(package);
            }
            Prune(keep: null);
            return made;
        }
    }

    /// <summary>
    /// Whether the simulator is done with the report: its log.txt is there, or crash.json was written at least
    /// <see cref="SettleTime"/> ago (a report the simulator could not copy the log into).
    /// </summary>
    public bool IsReady(string folder)
    {
        try
        {
            if (_files.FileExists(Path.Combine(folder, "log.txt")))
                return true;
            return _clock.UtcNow - _files.GetLastWriteTimeUtc(Path.Combine(folder, "crash.json")) >= SettleTime;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Log($"looking at the crash report {folder}", ex);
            return false;
        }
    }

    /// <summary>The packages in the archive, newest first.</summary>
    public IReadOnlyList<string> Packages()
    {
        try
        {
            return _files.DirectoryExists(ArchiveFolder)
                ? _files.GetFiles(ArchiveFolder, "crash_*.zip").OrderByDescending(path => Path.GetFileName(path), StringComparer.Ordinal).ToList()
                : Array.Empty<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Log("looking at the crash report archive", ex);
            return Array.Empty<string>();
        }
    }

    private string? Pack(string folder)
    {
        string path = PackageOf(folder);
        if (_files.FileExists(path))
            return path;
        try
        {
            var package = _builder.Build(folder);
            _files.CreateDirectory(ArchiveFolder);
            _files.WriteAllBytesAtomic(path, package.Zip);
            _log.Log($"crash report {package.ShortId ?? package.CrashId} archived: {path}");
            return path;
        }
        // InvalidOperationException: a value of crash.json of another kind than the report reads it as
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException
                                       or InvalidOperationException)
        {
            _log.Log($"archiving the crash report {folder}", ex);
            return null;
        }
    }

    /// <summary>
    /// The oldest packages removed past <see cref="MaxPackages"/> or <see cref="MaxBytes"/>. The newest stays whatever
    /// its size, and so does <paramref name="keep"/>, the one just asked for.
    /// </summary>
    private void Prune(string? keep)
    {
        string? keepName = keep is null ? null : Path.GetFileName(keep);
        int count = 0;
        long bytes = 0;
        foreach (string package in Packages())
        {
            try
            {
                count++;
                bytes += _files.GetFileSize(package);
                bool kept = count == 1 || string.Equals(Path.GetFileName(package), keepName, StringComparison.Ordinal) ||
                            (count <= MaxPackages && bytes <= MaxBytes);
                if (!kept)
                    _files.DeleteFile(package);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Log($"removing the old crash report {package}", ex);
            }
        }
    }
}
