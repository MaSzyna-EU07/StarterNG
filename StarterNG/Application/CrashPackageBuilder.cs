using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using StarterNG.Application.Abstractions;
using StarterNG.Infrastructure.Adapters;

namespace StarterNG.Application;

/// <summary>A crash report packed: a .zip of report.json, crash.upload.dmp and log.txt.</summary>
public sealed record CrashPackage(string CrashId, string? ShortId, byte[] Zip);

/// <summary>
/// Packs a report folder the simulator left (crashdumps/crash_*/) into the one file a player attaches to a bug report:
/// report.json (crash.json scrubbed, with the installation's random id), crash.upload.dmp when the simulator wrote one
/// and it isn't too big, and the end of the log, scrubbed. Never crash.dmp, the full dump, which holds more than a
/// report needs.
/// </summary>
public sealed class CrashPackageBuilder
{
    public const int MaxDumpBytes = 24 * 1024 * 1024;
    public const int LogLines = 1000;

    private readonly IFileSystem _files;
    private readonly CrashReportScrubber _scrubber;
    private readonly Func<string> _installId;
    private readonly string _packer;

    public CrashPackageBuilder(IFileSystem files, CrashReportScrubber scrubber, Func<string> installId, string packer)
    {
        _files = files;
        _scrubber = scrubber;
        _installId = installId;
        _packer = packer;
    }

    /// <summary>The package of the report in <paramref name="folder"/>.</summary>
    /// <exception cref="InvalidDataException">crash.json is no object, or has no crash_id as text.</exception>
    public CrashPackage Build(string folder)
    {
        var report = JsonNode.Parse(_files.ReadAllText(Path.Combine(folder, "crash.json"))) as JsonObject
                     ?? throw new InvalidDataException("crash.json is no object");
        _scrubber.Scrub(report);
        string crashId = Text(report, "crash_id") ?? throw new InvalidDataException("crash.json has no crash_id as text");
        string? shortId = Text(report, "short_id");
        report["install_id"] = _installId();
        report["packed_by"] = _packer;

        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, "report.json", Encoding.UTF8.GetBytes(report.ToJsonString()));
            string dump = Path.Combine(folder, "crash.upload.dmp");
            if (_files.FileExists(dump) && _files.GetFileSize(dump) <= MaxDumpBytes)
                Add(archive, "crash.upload.dmp", _files.ReadAllBytes(dump));
            string log = Path.Combine(folder, "log.txt");
            if (_files.FileExists(log))
                Add(archive, "log.txt", Encoding.UTF8.GetBytes(LogTail(log)));
        }
        return new CrashPackage(crashId, shortId, buffer.ToArray());
    }

    /// <summary>A text of the report; null when it is missing or of another kind (a number, an object).</summary>
    private static string? Text(JsonObject report, string name) =>
        report[name] is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private string LogTail(string path)
    {
        var lines = LegacyText.Decode(_files.ReadAllBytes(path)).Split('\n');
        var tail = lines.Skip(Math.Max(0, lines.Length - LogLines)).Select(line => _scrubber.Scrub(line.TrimEnd('\r')));
        return string.Join("\n", tail);
    }

    private static void Add(ZipArchive archive, string name, byte[] bytes)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(bytes, 0, bytes.Length);
    }
}
