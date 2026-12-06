using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using StarterNG.Application.Abstractions;
using StarterNG.Domain.Settings;
using StarterNG.Infrastructure.Adapters;

namespace StarterNG.Application;

/// <summary>
/// The crash reports the simulator leaves in crashdumps/crash_*/ on their way to the server, each sent only once the
/// player has said so. The state of a report is in its folder (upload.json): queued, sent, declined or failed, with
/// the attempts and when to try again, so a report queued while offline goes at a later start, and nothing is sent
/// twice. The package is made at the time of sending, from the files as they are then, and kept nowhere.
/// </summary>
public sealed class CrashReportOutbox
{
    public const string StateFile = "upload.json";
    public const int MaxDumpBytes = 24 * 1024 * 1024;
    public const int LogLines = 1000;
    public const int MaxAttempts = 8;
    public static readonly TimeSpan OfferFor = TimeSpan.FromDays(14);
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(30);

    private static readonly TimeSpan[] Backoff =
    {
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(10), TimeSpan.FromHours(1), TimeSpan.FromHours(6), TimeSpan.FromDays(1)
    };

    /// <summary>The wait after the server's limit when it doesn't say how long (its default is a report in 5 minutes).</summary>
    public static readonly TimeSpan ThrottledWait = TimeSpan.FromMinutes(10);

    private readonly IFileSystem _files;
    private readonly IGamePaths _paths;
    private readonly IClock _clock;
    private readonly IDiagnosticsLog _log;
    private readonly CrashReportScrubber _scrubber;
    private readonly Func<string> _installId;
    private readonly string _uploader;
    private readonly SemaphoreSlim _sending = new(1, 1);

    public CrashReportOutbox(IFileSystem files, IGamePaths paths, IClock clock, IDiagnosticsLog log,
                             CrashReportScrubber scrubber, Func<string> installId, string uploader)
    {
        _files = files;
        _paths = paths;
        _clock = clock;
        _log = log;
        _scrubber = scrubber;
        _installId = installId;
        _uploader = uploader;
    }

    public string Folder => _paths.FromRoot("crashdumps");

    /// <summary>The report folders, each with its crash.json.</summary>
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

    /// <summary>The reports nobody has answered for yet, from the last two weeks: the ones to ask about.</summary>
    public IReadOnlyList<string> Unanswered() =>
        Reports().Where(folder => State(folder) is null)
                 .Where(folder => _clock.UtcNow - _files.GetLastWriteTimeUtc(Path.Combine(folder, "crash.json")) <= OfferFor)
                 .ToList();

    /// <summary>The report folder a dump of it lies in, or null for a dump outside one.</summary>
    public string? ReportOf(string dump)
    {
        string? folder = Path.GetDirectoryName(dump);
        return folder is not null && _files.FileExists(Path.Combine(folder, "crash.json")) ? folder : null;
    }

    public UploadState? State(string folder)
    {
        string path = Path.Combine(folder, StateFile);
        try
        {
            return _files.FileExists(path) ? JsonSerializer.Deserialize(_files.ReadAllText(path), UploadStateJson.Default.UploadState) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _log.Log($"reading {path}", ex);
            return null;
        }
    }

    private void Save(string folder, UploadState state)
    {
        try
        {
            _files.WriteAllTextAtomic(Path.Combine(folder, StateFile), JsonSerializer.Serialize(state, UploadStateJson.Default.UploadState));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Log($"writing the upload state of {folder}", ex);
        }
    }

    /// <summary>The player agreed: the report goes with the next sending.</summary>
    public void Queue(string folder, CrashReportConsent consent)
    {
        if (State(folder) is { Status: UploadStatus.Sent })
            return;
        Save(folder, new UploadState(UploadStatus.Queued, _clock.UtcNow, consent == CrashReportConsent.Always ? "always" : "once"));
    }

    public void Decline(string folder) => Save(folder, new UploadState(UploadStatus.Declined, _clock.UtcNow, null));

    /// <summary>What the player said for good, applied to the reports nobody asked about: queued or declined.</summary>
    public void Apply(CrashReportConsent consent)
    {
        if (consent == CrashReportConsent.Ask)
            return;
        foreach (string folder in Unanswered())
        {
            if (consent == CrashReportConsent.Always)
                Queue(folder, consent);
            else
                Decline(folder);
        }
    }

    /// <summary>
    /// The queued reports whose time has come, sent one after another; how many the server took. The pass stops at the
    /// server's limit, since the rest would only meet it too.
    /// </summary>
    public async Task<int> SendDueAsync(ICrashTransport transport, CancellationToken token)
    {
        if (!await _sending.WaitAsync(0, token).ConfigureAwait(false))
            return 0;
        try
        {
            int accepted = 0;
            var outcome = CrashSendOutcome.Accepted;
            var folders = Reports();
            for (int i = 0; i < folders.Count && outcome != CrashSendOutcome.Throttled; i++)
            {
                token.ThrowIfCancellationRequested();
                string folder = folders[i];
                if (State(folder) is not { Status: UploadStatus.Queued } state || state.NextUtc > _clock.UtcNow)
                    continue;
                outcome = await SendOneAsync(transport, folder, state, token).ConfigureAwait(false);
                if (outcome == CrashSendOutcome.Accepted)
                    accepted++;
            }
            return accepted;
        }
        finally
        {
            _sending.Release();
        }
    }

    /// <summary>One report sent, and its state saved; what came of it (Refused also for a report that can't go).</summary>
    private async Task<CrashSendOutcome> SendOneAsync(ICrashTransport transport, string folder, UploadState state, CancellationToken token)
    {
        if (_clock.UtcNow - state.QueuedUtc > GiveUpAfter)
        {
            Save(folder, state with { Status = UploadStatus.Failed, Detail = "not sent within 30 days" });
            return CrashSendOutcome.Refused;
        }

        CrashPackage package;
        try
        {
            package = Build(folder, state);
        }
        // InvalidOperationException: a value of crash.json of another kind than the report reads it as
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException
                                       or InvalidOperationException)
        {
            _log.Log($"packing the crash report {folder}", ex);
            Save(folder, state with { Status = UploadStatus.Failed, Detail = "the report can't be read" });
            return CrashSendOutcome.Refused;
        }

        var result = await transport.SendAsync(package, token).ConfigureAwait(false);
        int attempts = state.Attempts + 1;
        switch (result.Outcome)
        {
            case CrashSendOutcome.Accepted:
                Save(folder, state with { Status = UploadStatus.Sent, Attempts = attempts, SentUtc = _clock.UtcNow, Detail = result.Detail });
                return CrashSendOutcome.Accepted;
            case CrashSendOutcome.Throttled:
                Save(folder, state with { NextUtc = _clock.UtcNow + Bounded(result.RetryAfter ?? ThrottledWait), Detail = result.Detail });
                return CrashSendOutcome.Throttled;
            case CrashSendOutcome.RetryLater when attempts < MaxAttempts:
                var wait = result.RetryAfter is { } asked ? Bounded(asked) : Backoff[Math.Min(attempts - 1, Backoff.Length - 1)];
                Save(folder, state with { Attempts = attempts, NextUtc = _clock.UtcNow + wait, Detail = result.Detail });
                return CrashSendOutcome.RetryLater;
            default:
                _log.Log($"crash report {package.ShortId ?? package.CrashId} not sent: {result.Detail}");
                Save(folder, state with { Status = UploadStatus.Failed, Attempts = attempts, Detail = result.Detail });
                return CrashSendOutcome.Refused;
        }
    }

    /// <summary>A wait the server asked for, kept between the shortest and the longest of the backoff.</summary>
    private static TimeSpan Bounded(TimeSpan wait) =>
        TimeSpan.FromTicks(Math.Clamp(wait.Ticks, Backoff[0].Ticks, Backoff[^1].Ticks));

    /// <summary>
    /// The package of a report: report.json (crash.json scrubbed, with the installation's random id and the consent),
    /// crash.upload.dmp when the simulator wrote one and it isn't too big, and the end of the log, scrubbed. Never
    /// crash.dmp, the full dump, which holds more than a report needs.
    /// </summary>
    public CrashPackage Build(string folder, UploadState state)
    {
        var report = JsonNode.Parse(_files.ReadAllText(Path.Combine(folder, "crash.json"))) as JsonObject
                     ?? throw new InvalidDataException("crash.json is no object");
        _scrubber.Scrub(report);
        string crashId = Text(report, "crash_id") ?? throw new InvalidDataException("crash.json has no crash_id as text");
        string? shortId = Text(report, "short_id");
        report["install_id"] = _installId();
        report["uploaded_by"] = _uploader;
        report["consent"] = new JsonObject { ["mode"] = state.Consent ?? "once", ["given_utc"] = state.QueuedUtc.ToString("O") };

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

public enum UploadStatus
{
    Queued,
    Sent,
    Declined,
    Failed
}

/// <summary>upload.json in a report folder.</summary>
public sealed record UploadState(UploadStatus Status, DateTime QueuedUtc, string? Consent)
{
    public int Attempts { get; init; }
    public DateTime NextUtc { get; init; }
    public DateTime? SentUtc { get; init; }
    public string? Detail { get; init; }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(UploadState))]
internal sealed partial class UploadStateJson : JsonSerializerContext
{
}
