using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StarterNG.Application.Abstractions;
using StarterNG.Infrastructure.Adapters;

namespace StarterNG.Application;

/// <summary>What a simulator that went down left behind: its log and its crash dumps.</summary>
public sealed class SimulatorAftermath
{
    // A little slack: the start is taken just after the launch, not before it.
    private static readonly TimeSpan StartSlack = TimeSpan.FromSeconds(5);

    private readonly IFileSystem _files;
    private readonly IGamePaths _paths;
    private readonly IDiagnosticsLog _log;

    public SimulatorAftermath(IFileSystem files, IGamePaths paths, IDiagnosticsLog log)
    {
        _files = files;
        _paths = paths;
        _log = log;
    }

    /// <summary>
    /// Minidumps written since the simulator was started, newest first. The
    /// simulator names them crash_*.dmp relative to its working directory - the
    /// installation - and crashpad, where it is set up, keeps its own under
    /// crashdumps; the folder of the binary is looked at too, for a simulator that
    /// was once run from there.
    /// </summary>
    public IReadOnlyList<string> CrashDumpsSince(DateTime startedUtc, string executable)
    {
        var dumps = new List<string>();
        try
        {
            foreach (string directory in new[] { _paths.Root, Path.GetDirectoryName(executable) ?? _paths.Root }
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .Where(_files.DirectoryExists))
                dumps.AddRange(_files.GetFiles(directory, "*.dmp"));

            string crashpad = _paths.FromRoot("crashdumps");
            if (_files.DirectoryExists(crashpad))
                dumps.AddRange(_files.GetFilesRecursive(crashpad, "*.dmp"));

            var since = startedUtc - StartSlack;
            return dumps.Distinct(StringComparer.OrdinalIgnoreCase)
                        .Where(dump => _files.GetLastWriteTimeUtc(dump) >= since)
                        .OrderByDescending(_files.GetLastWriteTimeUtc)
                        .ToList();
        }
        catch (Exception ex)
        {
            _log.Log("looking for crash dumps", ex);
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// The end of the simulator's own log, for when it died without a word on its
    /// error stream. A log not written since the start is the session before's, the
    /// simulator having died before opening its own: it says nothing about this one.
    /// </summary>
    public IReadOnlyList<string> SimulatorLogTail(int count, DateTime startedUtc)
    {
        string path = _paths.FromRoot("log.txt");
        try
        {
            if (!_files.FileExists(path) || _files.GetLastWriteTimeUtc(path) < startedUtc - StartSlack)
                return Array.Empty<string>();

            var lines = LegacyText.Decode(_files.ReadAllBytes(path))
                .Split('\n')
                .Select(line => line.TrimEnd('\r'))
                .Where(line => line.Trim().Length > 0)
                .ToList();
            return lines.Skip(Math.Max(0, lines.Count - count)).ToList();
        }
        catch (Exception ex)
        {
            _log.Log($"reading {path}", ex);
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// The rule of the GPU policy that marks the card of the crashed run as not supported, from crash.json beside the
    /// dump (gpu.unsupported); null when there is none.
    /// </summary>
    public static string? UnsupportedRuleOf(IFileSystem files, string dump) =>
        ReportField(files, dump, root => root.TryGetProperty("gpu", out var gpu) && gpu.ValueKind == System.Text.Json.JsonValueKind.Object &&
                                         gpu.TryGetProperty("unsupported", out var rule) && rule.ValueKind == System.Text.Json.JsonValueKind.String
                                             ? rule.GetString()
                                             : null);

    private static string? ReportField(IFileSystem files, string dump, Func<System.Text.Json.JsonElement, string?> read)
    {
        try
        {
            string? folder = Path.GetDirectoryName(dump);
            string json = folder is null ? "" : Path.Combine(folder, "crash.json");
            if (json.Length == 0 || !files.FileExists(json))
                return null;
            using var document = System.Text.Json.JsonDocument.Parse(files.ReadAllText(json));
            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object ? read(document.RootElement) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The id of the crash report a dump belongs to (MSZ-XXXXX-XXXXX), from the crash.json the
    /// simulator writes beside it; null for a dump without one.
    /// </summary>
    public static string? CrashIdOf(IFileSystem files, string dump)
    {
        try
        {
            string? folder = Path.GetDirectoryName(Path.GetFullPath(dump));
            string json = folder is null ? "" : Path.Combine(folder, "crash.json");
            if (json.Length == 0 || !files.FileExists(json))
                return null;
            using var document = System.Text.Json.JsonDocument.Parse(files.ReadAllText(json));
            return document.RootElement.TryGetProperty("short_id", out var id) && id.ValueKind == System.Text.Json.JsonValueKind.String
                ? id.GetString()
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
