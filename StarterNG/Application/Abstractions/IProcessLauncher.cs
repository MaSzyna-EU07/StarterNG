using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace StarterNG.Application.Abstractions;

public interface IProcessHandle
{
    bool HasExited { get; }

    /// <summary>Once it has ended; null while running, or for a process the starter did not start.</summary>
    int? ExitCode { get; }

    /// <summary>The last lines of the error stream, when it was captured.</summary>
    IReadOnlyList<string> ErrorTail { get; }

    Task WaitForExitAsync(CancellationToken cancellationToken = default);

    /// <summary>Ends the process, and only it, if the starter started it and it still runs.</summary>
    void Kill();
}

/// <summary>Why a process was not started.</summary>
/// <param name="Code">The error code of the system, 0 when it gave none.</param>
public sealed record LaunchError(string Message, int Code = 0)
{
    public override string ToString() => Message;
}

public interface IProcessLauncher
{
    /// <summary>
    /// Starts a process, with <paramref name="environment"/> added to the starter's
    /// own. With captureErrors its error stream is kept for the handle - only for a
    /// process the starter outlives: a write to a pipe nobody reads any more can
    /// kill the writer.
    /// </summary>
    IProcessHandle? Start(string executablePath, IReadOnlyList<string> arguments, string? workingDirectory,
                          IReadOnlyDictionary<string, string> environment, bool captureErrors,
                          out LaunchError? error);

    bool OpenInShell(string pathOrUrl);

    IProcessHandle? FindRunning(string processName);
}
