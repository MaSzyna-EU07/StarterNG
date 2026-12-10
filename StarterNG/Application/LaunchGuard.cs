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
public sealed record FailedStart(string Phase, string Renderer, bool SafeMode, string ShortId, int ProcessId);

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
    private readonly Func<int, bool> _processRuns;

    /// <param name="processRuns">Whether the process of that id still runs (the simulator, still starting).</param>
    public LaunchGuard(IFileSystem files, IGamePaths paths, IDiagnosticsLog log, Func<int, bool> processRuns)
    {
        _files = files;
        _paths = paths;
        _log = log;
        _processRuns = processRuns;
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
    /// are until the player starts (<see cref="Consume"/>), so going back from the question brings
    /// the same offer at the next start. A marker of a simulator that still runs is no failure yet.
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
    /// The player starts after the offer, in the safe mode or not: the failure is counted, once, and
    /// the marker taken away (kept as session.json.failed). Nothing when it was counted already.
    /// </summary>
    public void Consume(SafeModeOffer offer)
    {
        if (!_files.FileExists(MarkerPath))
            return;
        SaveCount(offer.Failures);
        TakeAwayMarker();
        var failed = offer.Last;
        _log.Log($"The start before did not get to its first frame: phase {failed.Phase}, renderer {failed.Renderer}" +
                 $"{(failed.SafeMode ? ", in the safe mode" : "")}, crash {failed.ShortId}; {offer.Failures} in a row");
    }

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
            return marker.ProcessId > 0 && _processRuns(marker.ProcessId) ? null : marker;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Log("reading the start marker", ex);
            return null;
        }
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
            return new FailedStart(Text(root, "phase"), Text(root, "renderer"), safeMode, Text(root, "short_id"), processId);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private void TakeAwayMarker()
    {
        try
        {
            // kept beside for whoever looks at the folder, the next start doesn't count it again
            _files.CopyFile(MarkerPath, MarkerPath + ".failed", overwrite: true);
            _files.DeleteFile(MarkerPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Log("taking away the start marker", ex);
        }
    }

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
