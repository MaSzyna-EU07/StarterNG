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
/// report.json (crash.json scrubbed), crash.upload.dmp when the simulator wrote one
/// and it isn't too big, and the end of the log, scrubbed. Never crash.dmp, the full dump, which holds more than a
/// report needs.
/// </summary>
public sealed class CrashPackageBuilder
{
    public const int MaxDumpBytes = 24 * 1024 * 1024;
    public const int LogLines = 1000;

    /// <summary>How much of the end of log.txt is read for its last <see cref="LogLines"/> lines, whatever the size of the log.</summary>
    public const int MaxLogBytes = 1024 * 1024;

    private readonly IFileSystem _files;
    private readonly CrashReportScrubber _scrubber;
    private readonly string _packer;

    public CrashPackageBuilder(IFileSystem files, CrashReportScrubber scrubber, string packer)
    {
        _files = files;
        _scrubber = scrubber;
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
        var lines = LegacyText.Decode(TailBytes(path)).Split('\n');
        var tail = lines.Skip(Math.Max(0, lines.Length - LogLines)).Select(line => _scrubber.Scrub(line.TrimEnd('\r')));
        return string.Join("\n", tail);
    }

    /// <summary>
    /// The last <see cref="MaxLogBytes"/> of the file at most, from the start of a line: a line cut by the limit is left
    /// out, and with it a letter cut in half.
    /// </summary>
    private byte[] TailBytes(string path)
    {
        using var stream = _files.OpenRead(path);
        byte[] tail;
        bool cut;
        if (stream.CanSeek)
        {
            long length = stream.Length;
            cut = length > MaxLogBytes;
            if (cut)
                stream.Seek(length - MaxLogBytes, SeekOrigin.Begin);
            tail = new byte[cut ? MaxLogBytes : length];
            stream.ReadExactly(tail);
        }
        else
        {
            // read through, keeping only the end
            var ring = new byte[MaxLogBytes];
            long total = 0;
            int read;
            var chunk = new byte[64 * 1024];
            while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
            {
                for (int i = 0; i < read; i++)
                    ring[(total + i) % MaxLogBytes] = chunk[i];
                total += read;
            }
            cut = total > MaxLogBytes;
            int kept = (int)Math.Min(total, MaxLogBytes);
            tail = new byte[kept];
            long start = total - kept;
            for (int i = 0; i < kept; i++)
                tail[i] = ring[(start + i) % MaxLogBytes];
        }
        if (!cut)
            return tail;
        int newline = Array.IndexOf(tail, (byte)'\n');
        return newline < 0 ? Array.Empty<byte>() : tail[(newline + 1)..];
    }

    private static void Add(ZipArchive archive, string name, byte[] bytes)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(bytes, 0, bytes.Length);
    }
}
