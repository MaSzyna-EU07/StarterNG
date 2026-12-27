using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using StarterNG.Application.Abstractions;
using StarterNG.Domain.Sceneries;
using StarterNG.Infrastructure.Settings;

namespace StarterNG.Infrastructure.Sceneries;

/// <summary>
/// The text of a scenario stored only: its <c>.scn</c> gone from the scenery folder and its stored
/// scenario there, <c>scenery/source/files/&lt;scenario&gt;.eu07</c> (maszyna's
/// <c>docs/world-format-eu07.md</c>, section 13, "The stored scenario"). The simulator loads such
/// a scenario from the packages of the world source; the starter lists it and writes its copy for a
/// start from the text the simulator gives of it.
/// </summary>
public interface IStoredScenarioText
{
    /// <summary>The simulator that is asked, and its file as it stands: another one, or a newer build, may give what this one did not.</summary>
    string Simulator { get; }

    /// <summary>The bytes of the scenario, named from the scenery folder; null when they cannot be had.</summary>
    byte[]? Read(string scenario);

    /// <summary>
    /// The index of the scenario in its text form, which <see cref="ScenarioIndex"/> reads, from the
    /// index the simulator wrote in its binary form; null when it cannot be had.
    /// </summary>
    byte[]? Index(string scenario);
}

/// <summary>
/// The text of a scenario stored only, from the simulator: <c>eu07 -scenario-text scenery
/// &lt;scenario&gt; &lt;file&gt;</c> writes it into a file, which is read and removed. The bytes are
/// those of the scenario file, in its code page; its line ends are <c>\n</c>.
/// </summary>
public sealed class SimulatorScenarioText : IStoredScenarioText
{
    /// <summary>How many simulators are asked at once, as the sceneries are read on every core.</summary>
    public const int AtOnce = 4;

    private static readonly TimeSpan EndingPatience = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _room = new(AtOnce);
    private readonly TimeSpan _patience;
    private readonly IFileSystem _files;
    private readonly IGamePaths _paths;
    private readonly IProcessLauncher _processes;
    private readonly ExecutableLocator _executables;
    private readonly Func<string> _executable;
    private readonly IDiagnosticsLog _log;

    public SimulatorScenarioText(IFileSystem files, IGamePaths paths, IProcessLauncher processes,
                                 ExecutableLocator executables, Func<string> executable, IDiagnosticsLog log,
                                 TimeSpan? patience = null)
    {
        _files = files;
        _paths = paths;
        _processes = processes;
        _executables = executables;
        _executable = executable;
        _log = log;
        _patience = patience ?? TimeSpan.FromSeconds(30);
    }

    public string Simulator
    {
        get
        {
            string path = _executables.FullPath(_executable());
            return $"{path} {FileStamp.Of(_files, path)}";
        }
    }

    public byte[]? Read(string scenario) => Run("-scenario-text", scenario, "scenario-text", "text of the scenario");

    /// <summary>
    /// <c>eu07 -scenario-index scenery &lt;scenario&gt; &lt;file&gt;</c> writes the text form of the
    /// index into a file, which is read and removed.
    /// </summary>
    public byte[]? Index(string scenario) => Run("-scenario-index", scenario, "scenario-index", "index of the scenario");

    private byte[]? Run(string option, string scenario, string extension, string what)
    {
        // In the scenery folder, which the copies for a start are written to as well, named so that no
        // scan takes it for a scenery; named from the game folder, as the simulator runs there, under Wine too.
        string name = $"scenery/${Path.GetFileNameWithoutExtension(scenario)}.{extension}";
        string target = _paths.FromRoot(name);
        _room.Wait();
        try
        {
            var (program, arguments) = _executables.LaunchCommand(Path.GetFullPath(_executable()),
                                                                   new[] { option, "scenery", scenario, name });
            var process = _processes.Start(program, arguments, _paths.Root, new Dictionary<string, string>(),
                                           false, out string? error);
            if (process is null)
            {
                _log.Log($"scenery/{scenario}: the simulator could not be started for the {what}: {error}");
                return null;
            }
            if (!process.WaitForExitAsync().Wait(_patience))
            {
                _log.Log($"scenery/{scenario}: the simulator gave no text of the scenario in {_patience.TotalSeconds:0} s and is ended");
                // Gone before its file is removed, which it may hold open or write yet.
                process.Kill();
                process.WaitForExitAsync().Wait(EndingPatience);
                return null;
            }
            if (process.ExitCode != 0 || !_files.FileExists(target))
            {
                _log.Log($"scenery/{scenario}: the simulator gave no {what} (exit code {process.ExitCode?.ToString() ?? "none"})");
                return null;
            }
            return _files.ReadAllBytes(target);
        }
        catch (Exception ex)
        {
            _log.Log($"scenery/{scenario}: the {what}", ex);
            return null;
        }
        finally
        {
            _room.Release();
            if (_files.FileExists(target))
                _files.DeleteFile(target);
        }
    }
}
