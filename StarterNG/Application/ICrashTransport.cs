using System;
using System.Threading;
using System.Threading.Tasks;

namespace StarterNG.Application;

/// <summary>A crash report ready to go: a .zip of report.json, crash.upload.dmp and log.txt.</summary>
public sealed record CrashPackage(string CrashId, string? ShortId, byte[] Zip);

public enum CrashSendOutcome
{
    /// <summary>The server has it (now, or from an attempt before).</summary>
    Accepted,

    /// <summary>Not now: no network, the server busy or down. Tried again later, and the try counts as an attempt.</summary>
    RetryLater,

    /// <summary>The server won't take it, and won't take it sent again either.</summary>
    Refused,

    /// <summary>
    /// The server's limit for this address is reached (429). The limit is per address, not per report, so the rest of
    /// the queue waits too, and the try doesn't count as an attempt: only the 30 days end a report held back by it.
    /// </summary>
    Throttled
}

/// <param name="RetryAfter">How long the server asked to wait (its Retry-After), when it said.</param>
public sealed record CrashSendResult(CrashSendOutcome Outcome, string? Detail = null, TimeSpan? RetryAfter = null);

/// <summary>
/// Where crash reports go. One implementation speaks eu07.ingest/1 (the project's own server, a Python file or a
/// Cloudflare Worker); one for Sentry can stand beside it without anything else changing.
/// </summary>
public interface ICrashTransport
{
    Task<CrashSendResult> SendAsync(CrashPackage package, CancellationToken token);
}
