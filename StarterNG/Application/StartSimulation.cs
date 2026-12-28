using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StarterNG.Application.Abstractions;
using StarterNG.Classes;
using StarterNG.Domain;
using StarterNG.Domain.Settings;
using StarterNG.Domain.Vehicles;
using StarterNG.Infrastructure;
using StarterNG.Infrastructure.Settings;

namespace StarterNG.Application;

public enum SimulationStartOutcome
{
    Started,

    NothingSelected,

    ExportFailed,

    ExecutableProblem,

    LaunchFailed,

    /// <summary>Windows refused the simulator: Smart App Control or a policy of the company (<see cref="AppControl"/>).</summary>
    BlockedByAppControl
}

public readonly record struct SimulationStartResult(
    SimulationStartOutcome Outcome,
    IProcessHandle? Process = null,
    string ExecutablePath = "",
    ExeProblem Problem = ExeProblem.None,
    string? Detail = null);

public sealed class StartSimulation
{
    private const char ExportPrefix = '$';


    private readonly AppState _state;
    private readonly SettingsStore _settings;
    private readonly VehicleCatalog _vehicles;
    private readonly ExecutableLocator _executables;
    private readonly IFileSystem _files;
    private readonly IGamePaths _paths;
    private readonly IProcessLauncher _processes;
    private readonly IRandomSource _random;
    private readonly IDiagnosticsLog _log;
    private readonly LinuxGpus _gpus;
    private readonly IEnvironment _environment;
    private readonly WineConfigLink _wineConfig;
    private readonly HaslerTapes _tapes;

    public StartSimulation(AppState state, SettingsStore settings, VehicleCatalog vehicles,
                           ExecutableLocator executables, IFileSystem files, IGamePaths paths,
                           IProcessLauncher processes, IRandomSource random, IDiagnosticsLog log,
                           LinuxGpus gpus, IEnvironment environment, WineConfigLink wineConfig,
                           HaslerTapes tapes)
    {
        _gpus = gpus;
        _wineConfig = wineConfig;
        _environment = environment;
        _tapes = tapes;
        _state = state;
        _settings = settings;
        _vehicles = vehicles;
        _executables = executables;
        _files = files;
        _paths = paths;
        _processes = processes;
        _random = random;
        _log = log;
    }

    /// <summary>
    /// What the start button says of the consist. The vehicle picked answers for it
    /// even with nobody in it, where the launch itself goes on to the first crew.
    /// </summary>
    public static bool HasCrewToStart(Trainset trainset, string? preferred)
    {
        static bool CanStart(Dynamic vehicle) =>
            vehicle.DriverType is eDriverType.Headdriver or eDriverType.Reardriver or eDriverType.Passenger;

        if (!string.IsNullOrEmpty(preferred))
        {
            var picked = trainset.Vehicles.FirstOrDefault(vehicle =>
                string.Equals(vehicle.Name, preferred, StringComparison.OrdinalIgnoreCase));
            if (picked is not null)
                return CanStart(picked);
        }

        return trainset.Vehicles.Any(CanStart);
    }

    public SimulationStartResult Execute(bool freeFly, bool saveSettings)
    {
        var scenery = _state.CurrentScenery;
        var trainset = _state.CurrentTrainset;
        if (scenery is null)
            return new SimulationStartResult(SimulationStartOutcome.NothingSelected);

        // A scenery with no consist picked starts with the free camera.
        string? vehicle = null;
        if (trainset is null)
        {
            freeFly = true;
        }
        else
        {
            vehicle = TrainsetDisplay.UniquifyForLaunch(trainset, scenery, _state.StartingVehicleName, _vehicles);
            _state.StartingVehicleName = vehicle;
        }

        // The player drives the consist only from a seat of its driver; started in a
        // wagon or with the free camera, the AI has it like all the others.
        var driven = !freeFly && trainset?.Vehicles.FirstOrDefault(v =>
                         string.Equals(v.Name, vehicle, StringComparison.OrdinalIgnoreCase)) is
                     { DriverType: eDriverType.Headdriver or eDriverType.Reardriver }
            ? trainset
            : null;

        // The depot checkbox is the consist's own state; this setting is a blanket
        // override for people who always want the same thing, and it wins. Both are
        // for this start only, and only for the consist the player drives.
        bool? ready = _settings.Settings.ReadyOverride switch
        {
            ConsistReadyOverride.AlwaysCold => false,
            ConsistReadyOverride.AlwaysReady => true,
            _ => null
        };

        float VelocityOf(Trainset t)
        {
            if (!ReferenceEquals(t, driven))
                return t.VelocityForAi;
            return ready is { } r ? t.VelocityWhen(r) : t.Velocity;
        }

        scenery.Weather.Dirty = true;

        // In lower case: that is the name the simulator looks for, and on Linux
        // "$Glinojeck.scn" is not "$glinojeck.scn".
        string exportName = ExportPrefix + SimulatorNames.Lower(Path.GetFileName(scenery.Path));
        string exportPath = Path.Combine(Path.GetDirectoryName(scenery.Path) ?? "scenery", exportName);
        try
        {
            _files.WriteAllBytes(exportPath,
                                 scenery.BuildExportBytes(_settings.Settings.IgnoreIrrelevantTrains, _random,
                                                          VelocityOf));
        }
        catch (Exception ex)
        {
            _log.Log($"writing {exportPath}", ex);
            return new SimulationStartResult(SimulationStartOutcome.ExportFailed, Detail: ex.Message,
                                             ExecutablePath: exportPath);
        }

        if (saveSettings)
            _settings.CaptureAndSave();

        if (_settings.Settings.PhysicsLog || _settings.Settings.BlackBox || _settings.Settings.PhysicsLogTrains)
            _tapes.RecordLaunch(scenery, trainset, freeFly ? null : vehicle);

        string[] arguments = freeFly || string.IsNullOrEmpty(vehicle)
            ? new[] { "-s", exportName }
            : new[] { "-s", exportName, "-v", vehicle };

        return Launch(arguments);
    }

    /// <summary>
    /// Opens the selected scenery in the simulator's editor. The scenery file itself,
    /// not an export: what the editor saves has to land in the scenery. With none
    /// selected the simulator opens its wizard of a new scenery.
    /// </summary>
    public SimulationStartResult ExecuteEditor() =>
        Launch(_state.CurrentScenery is { } scenery
            ? new[] { "-edit", Path.GetFileName(scenery.Path) }
            : new[] { "-edit" });

    /// <summary>The simulator's wizard of a new scenery, whichever one is selected.</summary>
    public SimulationStartResult ExecuteNewSceneryEditor() => Launch(new[] { "-edit" });

    /// <summary>
    /// The safe mode for the next start, chosen by the player after a start that crashed
    /// (<see cref="LaunchGuard"/>). Set and dropped by <see cref="GuardedStart"/>: dropped once the
    /// simulator was started, kept when the start ended before (the export or the executable).
    /// </summary>
    public SafeModePlan? SafeModeForNextStart { get; set; }

    /// <summary>Where the settings of the safe mode are written for the simulator to read on top of eu07.ini.</summary>
    public string SafeModeSettingsPath => Path.Combine(_paths.StarterConfig, "safemode.ini");

    private SimulationStartResult Launch(IReadOnlyList<string> arguments)
    {
        string executable = Path.GetFullPath(_settings.ResolveExecutable(out var problem));

        // A binary for the other system is let through: on Linux a Windows build
        // runs under Wine, started below, or Proton, and only the launch can tell.
        if (problem is not (ExeProblem.None or ExeProblem.WrongPlatform))
            return new SimulationStartResult(SimulationStartOutcome.ExecutableProblem, ExecutablePath: executable,
                                             Problem: problem);

        // The installation, not the folder of the binary: a simulator picked from a
        // build tree lives beside the data, and the data is what it opens.
        var (program, programArguments) = _executables.LaunchCommand(executable, arguments);
        // Under Wine eu07.exe would read the prefix's own eu07.ini, not the one just saved.
        if (_executables.RunsThroughWine(executable))
            _wineConfig.Ensure();
        // Its error stream is kept for a report on a crash - unless the starter closes
        // now, leaving nobody to read it or to report.
        bool watched = !_settings.Settings.AutoCloseStarter;
        var environment = new Dictionary<string, string>(GraphicsCard());
        // the simulator leaves telling of a crash to the starter, which does it only when it stays to watch
        if (watched)
            environment[SafeMode.LauncherVariable] = LauncherName();
        if (SafeModeForNextStart is { } safeMode && SafeModeSettings(safeMode) is { } safeSettings)
        {
            (program, programArguments) = _executables.LaunchCommand(executable, arguments.Concat(new[] { "-ini", safeSettings }).ToList());
            environment[SafeMode.Variable] = "1";
        }
        var process = _processes.Start(program, programArguments, _paths.Root, environment, watched,
                                       out LaunchError? error);
        if (process is null)
            return new SimulationStartResult(AppControl.Blocked(error)
                                                 ? SimulationStartOutcome.BlockedByAppControl
                                                 : SimulationStartOutcome.LaunchFailed,
                                             ExecutablePath: executable, Detail: error?.Message);

        return new SimulationStartResult(SimulationStartOutcome.Started, process, executable);
    }

    /// <summary>
    /// Writes the settings of the safe mode for the simulator to read on top of eu07.ini, the
    /// player's own file left as it is; the shader cache goes when the plan says so. Null when they
    /// couldn't be written: the start goes on as the player's own then.
    /// </summary>
    private string? SafeModeSettings(SafeModePlan plan)
    {
        var settings = SafeMode.Apply(_settings.Settings, plan);
        if (!_settings.ExportTo(SafeModeSettingsPath, settings))
        {
            _log.Log("Safe mode: its settings could not be written, the start is the player's own");
            return null;
        }
        if (plan.RebuildShaderCache)
            SafeMode.RebuildShaderCache(_files, _environment, _log);
        _log.Log($"Safe mode: renderer {plan.Renderer}, {(plan.LeastSettings ? "the least" : "low")} settings, " +
                 $"settings in {SafeModeSettingsPath}");
        return Path.GetFullPath(SafeModeSettingsPath);
    }

    /// <summary>What the simulator is told started it: the starter and its version.</summary>
    public static string LauncherName() =>
        $"starterng/{typeof(StartSimulation).Assembly.GetName().Version?.ToString(3) ?? "?"}";

    /// <summary>
    /// What puts the simulator on the card the settings ask for, said in the log
    /// either way: a slow simulator on a laptop is the first thing to ask about.
    /// </summary>
    private IReadOnlyDictionary<string, string> GraphicsCard()
    {
        var gpus = _gpus.List();
        if (gpus.Count < 2)
            return new Dictionary<string, string>();

        var preference = _settings.Settings.Gpu;
        string cards = string.Join(", ", gpus);
        if (GpuOffload.Target(gpus, preference, _environment.GetVariable) is not { } target)
        {
            _log.Log($"GPU: {cards}; left to the system ({(preference == GpuPreference.System
                ? "chosen in the settings"
                : "set by the player, or no card to move to")})");
            return new Dictionary<string, string>();
        }

        var environment = GpuOffload.EnvironmentFor(target);
        _log.Log($"GPU: {cards}; simulator on {target} with " +
                 string.Join(' ', environment.Select(pair => $"{pair.Key}={pair.Value}")));
        return environment;
    }

}
