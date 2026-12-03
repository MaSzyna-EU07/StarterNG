using System;
using System.Collections.Generic;
using System.IO;
using StarterNG.Application.Abstractions;
using StarterNG.Domain.Settings;
using StarterNG.Infrastructure;
using StarterNG.Infrastructure.Adapters;
using StarterNG.Infrastructure.Sceneries;
using StarterNG.Infrastructure.Settings;
using StarterNG.Infrastructure.Vehicles;
using StarterNG.Services;

namespace StarterNG.Application;

// Skladany recznie: PublishAot i PublishTrimmed wykluczaja kontener oparty na
// refleksji. Current jest service locatorem i wolno go czytac tylko z entry
// pointu i z konstruktorow widokow, ktorych Avalonia nie potrafi parametryzowac.
public sealed class AppServices
{
    private static AppServices? _current;

    private AppServices(IGamePaths paths, IFileSystem files, IClock clock, IEnvironment environment)
    {
        Paths = paths;
        Files = files;
        Clock = clock;
        Environment = environment;

        var log = new FileDiagnosticsLog(files, clock, paths);
        Log = log;
        var random = new SystemRandomSource();
        Processes = new SystemProcessLauncher(log);
        var settingsPaths = new SettingsPaths(environment, paths);
        SettingsPaths = settingsPaths;
        // The player's own first: the game folder may need rights to write to, the user folder never.
        Localization = new LocalizationService(log, folders: new LanguageFolders(
            new[]
            {
                Path.Combine(settingsPaths.UserConfigDirectory(), "starter", "lang"),
                paths.FromRoot("starter", "lang"),
                LocalizationService.LangDirectory,
                paths.FromRoot("startercfg", "lang")
            },
            paths.FromRoot("starter"),
            paths.FromRoot("lang")));
        Sceneries = new SceneryRepository(files, paths, log, new SceneryParser(clock, random));
        BinaryTerrain = new BinaryTerrainFiles(files, paths, log, settingsPaths.SbtCleanupPath());
        SceneryImages = new SceneryImageLocator(files);
        MiniTextures = new MiniTextureIndex(files, paths);

        // textures.txt stays the truth; the starter reads its own JSON copy of it
        // and rebuilds that copy whenever the installation has moved on.
        var texturesTxt = new TexturesTxtVehicleRepository(files, paths, log, new TexturesTxtParser());
        var vehicleJson = new VehicleJsonSerializer();
        Vehicles = new VehicleCacheRepository(files, paths, log, texturesTxt, vehicleJson,
                                              settingsPaths.VehicleCacheDirectory());
        Physics = new FizPhysicsRepository(files, paths, log);
        var missingAssets = new MissingAssetScanner(files, paths);
        SceneryTexts = new SceneryTranslations(files, log);
        Timetables = new TimetableLocator(files);
        Attachments = new AttachmentLocator(files, paths);
        LoadWeights = new LoadWeightsRepository(files, paths, log);
        Library = new GameLibrary(Vehicles, Sceneries, MiniTextures, Physics, log);
        State = new AppState();
        SceneryFiles = new SceneryFileWatch(files, Sceneries, Library, State);

        Executables = new ExecutableLocator(files, paths, environment, log);
        // Read when a borderless screen with a smaller buffer is first written, and once.
        var monitors = new Lazy<IReadOnlyList<DisplayMonitor>>(() => Monitors.List(environment));
        SettingsStore = new SettingsStore(files, clock, log, settingsPaths,
                                          new SettingsSerializer(id => Monitors.SizeOf(monitors.Value, id)), Executables);
        MissingVehicleLog = new MissingVehicleLog(SettingsStore.Settings, missingAssets, Library, log);
        Favorites = new FavoriteSceneries(files, log, settingsPaths.FavoritesPath());
        Tapes = new HaslerTapes(files, paths, log, clock, Timetables, () => State.SimulatorRunning);
        Gpus = new LinuxGpus(files, environment);
        GraphicsCards = new GraphicsCards(files, environment, Gpus);
        StartSimulation = new StartSimulation(State, SettingsStore, Library.Vehicles, Executables,
                                              files, paths, Processes, random, log, Gpus, environment,
                                              new WineConfigLink(files, environment, settingsPaths, log), Tapes);
        Aftermath = new SimulatorAftermath(files, paths, log);
        LaunchGuard = new LaunchGuard(files, paths, log, ProcessStarted);
        GuardedStart = new GuardedStart(LaunchGuard, StartSimulation);
        InstallId = new InstallId(files, paths, log);
        GpuPolicy = new GpuPolicyStore(files, paths, clock, log, GpuPolicyStore.BuiltInKeys);
        CrashReports = new CrashReportOutbox(files, paths, clock, log, CrashReportScrubber.ForThisComputer(), InstallId.Get,
                                             StartSimulation.LauncherName());
        SaveTrainset = new SaveSceneryTrainset(files, log);
    }

    public static AppServices Current =>
        _current ?? throw new InvalidOperationException(
            "AppServices.Current read before Initialize(); the composition root must be built first.");

    /// <summary>The services once built, or null before: for what may run either way, such as a control in a test.</summary>
    public static AppServices? CurrentOrNull => _current;

    public static AppServices Initialize(IGamePaths? paths = null, IFileSystem? files = null, IClock? clock = null,
                                         IEnvironment? environment = null)
    {
        _current = new AppServices(
            paths ?? GamePaths.ForCurrentDirectory(),
            files ?? new PhysicalFileSystem(),
            clock ?? new SystemClock(),
            environment ?? new SystemEnvironment());
        return _current;
    }

    public IGamePaths Paths { get; }

    public IFileSystem Files { get; }

    public IClock Clock { get; }

    public IEnvironment Environment { get; }

    public IDiagnosticsLog Log { get; }

    public IProcessLauncher Processes { get; }

    public ISceneryRepository Sceneries { get; }

    public SceneryFileWatch SceneryFiles { get; }

    public BinaryTerrainFiles BinaryTerrain { get; }

    public SceneryImageLocator SceneryImages { get; }

    public IMiniTextureIndex MiniTextures { get; }

    public IVehicleRepository Vehicles { get; }

    public IPhysicsRepository Physics { get; }

    public ISceneryTranslations SceneryTexts { get; }

    public TimetableLocator Timetables { get; }

    public AttachmentLocator Attachments { get; }

    public LoadWeightsRepository LoadWeights { get; }

    public GameLibrary Library { get; }

    public AppState State { get; }

    public SettingsStore SettingsStore { get; }

    public SimulatorSettings Settings => SettingsStore.Settings;

    public ExecutableLocator Executables { get; }

    public LinuxGpus Gpus { get; }

    public GraphicsCards GraphicsCards { get; }

    public SettingsPaths SettingsPaths { get; }

    public MissingVehicleLog MissingVehicleLog { get; }

    public FavoriteSceneries Favorites { get; }

    public StartSimulation StartSimulation { get; }

    public SimulatorAftermath Aftermath { get; }

    /// <summary>The starts that never got to their first frame, and the safe mode offered after them.</summary>
    public LaunchGuard LaunchGuard { get; }

    public InstallId InstallId { get; }

    /// <summary>The GPU policy the starter keeps for the simulator (starter/gpupolicy.json).</summary>
    public GpuPolicyStore GpuPolicy { get; }

    /// <summary>The published GPU policy fetched, once a day at most, when an address is set and a key is trusted.</summary>
    public void FetchGpuPolicyInBackground()
    {
        string? address = Environment.GetVariable("EU07_GPU_POLICY_URL") ?? Settings.GpuPolicyUrl;
        if (!GpuPolicy.HasKeys || !Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return;
        _ = System.Threading.Tasks.Task.Run(() => GpuPolicyFetch.RunAsync(GpuPolicy, Http.Value, uri, Log, System.Threading.CancellationToken.None));
    }

    /// <summary>The crash reports on their way to the server, once the player says so.</summary>
    public CrashReportOutbox CrashReports { get; }

    private static readonly Lazy<System.Net.Http.HttpClient> Http = new(() => new System.Net.Http.HttpClient());

    /// <summary>
    /// Where crash reports go: EU07_CRASH_SERVER, or the server of the settings; null while there is none, and then
    /// nothing is offered or sent.
    /// </summary>
    public ICrashTransport? CrashTransport() => CrashServer() is { } server ? new IngestTransport(Http.Value, server) : null;

    /// <summary>Whether a crash server is set: without one the starter neither asks about reports nor offers the setting.</summary>
    public bool HasCrashServer => CrashServer() is not null;

    private Uri? CrashServer() =>
        IngestTransport.ServerOf(Environment.GetVariable("EU07_CRASH_SERVER")) ?? IngestTransport.ServerOf(Settings.CrashServer);

    /// <summary>A start after the question of the safe mode, counted only once the simulator was started.</summary>
    public GuardedStart GuardedStart { get; }

    /// <summary>When the process of that id that runs now was started; null when none runs or it can't be read.</summary>
    private static DateTimeOffset? ProcessStarted(int processId)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(processId);
            return process.HasExited ? null : new DateTimeOffset(process.StartTime);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return null;
        }
    }

    public HaslerTapes Tapes { get; }

    public SaveSceneryTrainset SaveTrainset { get; }

    public LocalizationService Localization { get; }
}
