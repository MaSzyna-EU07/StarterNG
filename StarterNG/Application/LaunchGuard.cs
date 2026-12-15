using System;
using System.IO;
using System.Text.Json;
using StarterNG.Application.Abstractions;

namespace StarterNG.Application;

/// <summary>
/// A start of the simulator that never got to its first frame, as its start marker tells it: the
/// phase it reached (startup, gfx_init, scenery_loading, first_frame), the renderer it started
/// with, whether it ran in the safe mode, and the id its crash report carries.
/// </summary>
/// <param name="WrittenUnix">When the simulator last wrote the marker (written_unix), in seconds since 1970; 0 when it doesn't say.</param>
public sealed record FailedStart(string Phase, string Renderer, bool SafeMode, string ShortId, int ProcessId, long WrittenUnix = 0);

/// <summary>What the starter offers before the next start, after <paramref name="Failures"/> starts in a row failed.</summary>
public sealed record SafeModeOffer(FailedStart Last, int Failures)
{
    /// <summary>1: the other renderer and low settings; 2: the shaders compiled anew and the least settings; 3 and on: the same, and the report asked for.</summary>
    public int Level => Math.Clamp(Failures, 1, 3);
}

/// <summary>
/// Tells a start that crashed from one that went well. The simulator writes
/// crashdumps/session.json (eu07.session/1, utilities/sessionstate.cpp) as it starts and removes
/// it once its first frame with the scenery is on the screen, or when it ends as it should before
/// that. A marker left by a process that is gone is a start that crashed, was killed, or took the
/// machine down with it; the starter counts them in a row, and offers the safe mode before the next
/// start. The marker is read whether the starter watched the run or was closed meanwhile.
/// </summary>
public sealed class LaunchGuard
{
    private const string MarkerSchema = "eu07.session/1";
    private readonly IFileSystem _files;
    private readonly IGamePaths _paths;
    private readonly IDiagnosticsLog _log;
    private readonly Func<int, DateTimeOffset?> _processStarted;

    /// <summary>
    /// The leeway between the start of the process and written_unix: the marker gives whole seconds,
    /// cut down, so a simulator started at 12.7 s may write 12.
    /// </summary>
    private static readonly TimeSpan StartLeeway = TimeSpan.FromSeconds(2);

    /// <param name="processStarted">
    /// When the process of that id that runs now was started; null when none runs, or when its start
    /// can't be read (a process of another user, which the simulator started by the player is not).
    /// </param>
    public LaunchGuard(IFileSystem files, IGamePaths paths, IDiagnosticsLog log, Func<int, DateTimeOffset?> processStarted)
    {
        _files = files;
        _paths = paths;
        _log = log;
        _processStarted = processStarted;
    }

    public string MarkerPath => _paths.FromRoot("crashdumps", "session.json");

    /// <summary>The failures in a row, kept by the starter between its runs.</summary>
    public string CountPath => Path.Combine(_paths.StarterConfig, "failed-starts.txt");

    public int ConsecutiveFailures
    {
        get
        {
            try
            {
                return _files.FileExists(CountPath) && int.TryParse(_files.ReadAllText(CountPath).Trim(), out int count) ? Math.Max(0, count) : 0;
            }
            catch (IOException ex)
            {
                _log.Log("reading the failed starts", ex);
                return 0;
            }
        }
    }

    /// <summary>
    /// What the start before left: null when it went well (the count of failures goes back to 0),
    /// the offer of the safe mode when it didn't. Only a look: the marker and the count stay as they
    /// are until a start has really happened (<see cref="GuardedStart"/>), so going back from the
    /// question, or a start that failed before the simulator ran, brings the same offer at the next
    /// start. A marker of a simulator that still runs is no failure yet.
    /// </summary>
    public SafeModeOffer? Offer()
    {
        var failed = LeftBehind();
        if (failed is null)
        {
            if (!_files.FileExists(MarkerPath))
                SaveCount(0);
            return null;
        }
        return new SafeModeOffer(failed, ConsecutiveFailures + 1);
    }

    /// <summary>
    /// Right before the start after the offer: the marker moved to session.json.failed, so that the
    /// marker the new run writes is never taken for the old one. False when there was none to move
    /// (or it couldn't be moved): then nothing is to be counted or put back.
    /// </summary>
    public bool SetAside()
    {
        if (!_files.FileExists(MarkerPath))
            return false;
        try
        {
            // kept beside for whoever looks at the folder, the next start doesn't count it again
            _files.CopyFile(MarkerPath, FailedPath, overwrite: true);
            _files.DeleteFile(MarkerPath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Log("taking away the start marker", ex);
            return false;
        }
    }

    /// <summary>
    /// The start did not happen (the export, the executable or the launch failed): the marker set
    /// aside goes back, so the next start offers the safe mode again, and nothing is counted.
    /// </summary>
    public void PutBack()
    {
        try
        {
            if (_files.FileExists(MarkerPath) || !_files.FileExists(FailedPath))
                return;
            _files.CopyFile(FailedPath, MarkerPath, overwrite: false);
            _files.DeleteFile(FailedPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Log("putting back the start marker", ex);
        }
    }

    /// <summary>The start after the offer happened: the failure counted, once.</summary>
    public void Count(SafeModeOffer offer)
    {
        SaveCount(offer.Failures);
        var failed = offer.Last;
        _log.Log($"The start before did not get to its first frame: phase {failed.Phase}, renderer {failed.Renderer}" +
                 $"{(failed.SafeMode ? ", in the safe mode" : "")}, crash {failed.ShortId}; {offer.Failures} in a row");
    }

    private string FailedPath => MarkerPath + ".failed";

    /// <summary>The marker of a start whose process is gone, read; null without one, or while it runs.</summary>
    public FailedStart? LeftBehind()
    {
        if (!_files.FileExists(MarkerPath))
            return null;
        try
        {
            var marker = Parse(_files.ReadAllText(MarkerPath));
            if (marker is null)
            {
                _log.Log($"{MarkerPath} is no start marker, left as it is");
                return null;
            }
            return StillStarting(marker) ? null : marker;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Log("reading the start marker", ex);
            return null;
        }
    }

    /// <summary>
    /// Whether the process of the marker's id is the simulator that wrote it, still starting: one
    /// started after the marker was last written is another process that got the same id.
    /// </summary>
    private bool StillStarting(FailedStart marker)
    {
        if (marker.ProcessId <= 0 || _processStarted(marker.ProcessId) is not { } started)
            return false;
        return marker.WrittenUnix <= 0 ||
               started <= DateTimeOffset.FromUnixTimeSeconds(marker.WrittenUnix) + StartLeeway;
    }

    /// <summary>The start marker's JSON, read; null when it isn't one.</summary>
    public static FailedStart? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "schema") != MarkerSchema)
                return null;
            int processId = root.TryGetProperty("pid", out var pid) && pid.TryGetInt32(out int id) ? id : 0;
            bool safeMode = root.TryGetProperty("safe_mode", out var safe) && safe.ValueKind == JsonValueKind.True;
            long written = root.TryGetProperty("written_unix", out var unix) && unix.TryGetInt64(out long seconds) ? seconds : 0;
            return new FailedStart(Text(root, "phase"), Text(root, "renderer"), safeMode, Text(root, "short_id"), processId, written);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private void SaveCount(int failures)
    {
        try
        {
            if (failures == 0 && !_files.FileExists(CountPath))
                return;
            _files.CreateDirectory(_paths.StarterConfig);
            _files.WriteAllTextAtomic(CountPath, failures.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Log("saving the failed starts", ex);
        }
    }
}
