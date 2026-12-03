using System.Threading;
using System.Threading.Tasks;

namespace StarterNG.Application;

/// <summary>A crash report ready to go: a .zip of report.json, crash.upload.dmp and log.txt.</summary>
public sealed record CrashPackage(string CrashId, string? ShortId, byte[] Zip);

public enum CrashSendOutcome
{
    /// <summary>The server has it (now, or from an attempt before).</summary>
    Accepted,

    /// <summary>Not now: no network, the server busy or down, the limit for the hour reached. Tried again later.</summary>
    RetryLater,

    /// <summary>The server won't take it, and won't take it sent again either.</summary>
    Refused
}

public sealed record CrashSendResult(CrashSendOutcome Outcome, string? Detail = null);

/// <summary>
/// Where crash reports go. One implementation speaks eu07.ingest/1 (the project's own server, a Python file or a
/// Cloudflare Worker); one for Sentry can stand beside it without anything else changing.
/// </summary>
public interface ICrashTransport
{
    Task<CrashSendResult> SendAsync(CrashPackage package, CancellationToken token);
}
