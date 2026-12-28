using System.Text;
using StarterNG.Application;
using StarterNG.Application.Abstractions;
using StarterNG.Domain.Sceneries;
using StarterNG.Infrastructure.Adapters;
using StarterNG.Infrastructure.Sceneries;
using StarterNG.Tests.Fakes;

namespace StarterNG.Tests;

/// <summary>
/// A scenario stored only: its .scn gone, its stored scenario in scenery/source/files. The starter
/// lists it and gets its text from the simulator, which loads it from the packages of the world source.
/// </summary>
public class StoredScenarioTests
{
    private const string Scenery =
        "//$n Katowice\n" +
        "include mapy/tory.scm end\n" +
        "FirstInit\n" +
        "trainset Osobowy tor1 0 0\n" +
        "node -1 0 EN57 dynamic pkp/en57 en57 en57 0 headdriver 3 0 enddynamic\n" +
        "endtrainset\n";

    private static readonly string SceneryFolder = Path.Combine("game", "scenery");

    private static string InScenery(params string[] parts) => Path.Combine([SceneryFolder, .. parts]);

    /// <summary>The texts the simulator gives, and the scenarios it was asked for.</summary>
    private sealed class FakeStoredTexts : IStoredScenarioText
    {
        public string Simulator { get; set; } = "eu07.exe";

        public Dictionary<string, byte[]> Texts { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> Asked { get; } = new();

        public Dictionary<string, byte[]> Indexes { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> AskedIndexes { get; } = new();

        public byte[]? Read(string scenario)
        {
            Asked.Add(scenario);
            return Texts.GetValueOrDefault(scenario);
        }

        public byte[]? Index(string scenario)
        {
            AskedIndexes.Add(scenario);
            return Indexes.GetValueOrDefault(scenario);
        }
    }

    private static SceneryRepository Build(InMemoryFileSystem files, IStoredScenarioText? texts)
    {
        var paths = new GamePaths("game");
        var clock = new FixedClock(new DateTime(2026, 1, 1));
        return new SceneryRepository(files, paths, new FileDiagnosticsLog(files, clock, paths),
                                     new SceneryParser(clock, new StubRandom()), texts);
    }

    private static InMemoryFileSystem StoredOnly(string scenario) =>
        new InMemoryFileSystem()
            .WithFile(InScenery("source", "files", scenario + ".eu07"), "EU07ESSC")
            .WithFile(InScenery("source", "kato.scenario.eu07"), "version\t1\nscenario\tkato.scn\nheld\tmapy/tory.scm\n");

    private static FakeStoredTexts Texts()
    {
        var texts = new FakeStoredTexts();
        texts.Texts["kato.scn"] = LegacyText.CodePage1250.GetBytes(Scenery);
        return texts;
    }

    [Fact]
    public void A_scenario_stored_only_is_listed_with_its_trainsets_from_the_text_the_simulator_gives()
    {
        var texts = Texts();

        var scenery = Assert.Single(Build(StoredOnly("kato.scn"), texts).LoadAll());

        Assert.Equal("kato.scn", Path.GetFileName(scenery.Path));
        Assert.Equal(new[] { "kato.scn" }, texts.Asked);
        Assert.Equal("Osobowy", Assert.Single(scenery.Trainsets).Name);
        // the map is read from its package, which the index names
        Assert.DoesNotContain(scenery.Faults, fault => fault.Kind == SceneryFaultKind.MissingInclude);
        // the copy written for a start is a text scenario, which the simulator reads with the packages
        string exported = LegacyText.CodePage1250.GetString(
            scenery.BuildExportBytes(skipDecorTrainsets: false, new StubRandom()));
        Assert.Contains("include mapy/tory.scm end", exported);
        Assert.Contains("EN57", exported);
    }

    [Fact]
    public void A_scenario_file_there_wins_and_the_simulator_is_not_asked()
    {
        var texts = Texts();
        var files = StoredOnly("kato.scn").WithFile(InScenery("kato.scn"), Scenery.Replace("Osobowy", "Pospieszny"));

        var scenery = Assert.Single(Build(files, texts).LoadAll());

        Assert.Equal("Pospieszny", Assert.Single(scenery.Trainsets).Name);
        Assert.Empty(texts.Asked);
    }

    [Fact]
    public void Without_a_text_from_the_simulator_or_a_reader_of_it_the_scenario_is_not_listed()
    {
        Assert.Empty(Build(StoredOnly("kato.scn"), new FakeStoredTexts()).LoadAll());
        Assert.Empty(Build(StoredOnly("kato.scn"), null).LoadAll());
    }

    [Fact]
    public void An_index_of_the_binary_form_is_read_in_its_text_form_from_the_simulator()
    {
        var texts = Texts();
        texts.Indexes["kato.scn"] = Encoding.ASCII.GetBytes("version\t1\nscenario\tkato.scn\nheld\tmapy/tory.scm\n");
        var files = StoredOnly("kato.scn").WithFile(InScenery("source", "kato.scenario.eu07"), "EU07ESIX");

        var scenery = Assert.Single(Build(files, texts).LoadAll());

        Assert.Equal(new[] { "kato.scn" }, texts.AskedIndexes);
        Assert.DoesNotContain(scenery.Faults, fault => fault.Kind == SceneryFaultKind.MissingInclude);
    }

    [Fact]
    public void Without_the_text_form_of_a_binary_index_the_files_it_holds_are_missing()
    {
        var files = StoredOnly("kato.scn").WithFile(InScenery("source", "kato.scenario.eu07"), "EU07ESIX");

        var scenery = Assert.Single(Build(files, Texts()).LoadAll());

        Assert.Contains(scenery.Faults, fault => fault.Kind == SceneryFaultKind.MissingInclude);
    }

    [Fact]
    public void A_scenery_without_its_index_is_read_anew_with_another_simulator_only()
    {
        var texts = Texts();
        var files = StoredOnly("kato.scn").WithFile(InScenery("source", "kato.scenario.eu07"), "EU07ESIX");
        var repository = Build(files, texts);
        var held = repository.LoadAll();
        var watch = new SceneryFileWatch(files, repository, new TestInstallation(files).Library, new AppState());
        Assert.Empty(watch.Look(held));

        // another that gives none either is asked once
        texts.Simulator = "eu07_older.exe";
        held = new[] { Assert.Single(watch.Look(held)).Fresh! };
        Assert.Empty(watch.Look(held));

        texts.Simulator = "eu07_new.exe";
        texts.Indexes["kato.scn"] = Encoding.ASCII.GetBytes("version\t1\nscenario\tkato.scn\nheld\tmapy/tory.scm\n");
        var fresh = Assert.Single(watch.Look(held)).Fresh!;
        Assert.DoesNotContain(fresh.Faults, fault => fault.Kind == SceneryFaultKind.MissingInclude);

        // with its index it stays as it is, whatever the simulator
        texts.Simulator = "eu07_newest.exe";
        Assert.Empty(watch.Look(new[] { fresh }));
    }

    [Fact]
    public void The_simulator_is_not_asked_for_the_index_of_a_scenery_whose_files_are_there()
    {
        var texts = Texts();
        var files = StoredOnly("kato.scn").WithFile(InScenery("source", "kato.scenario.eu07"), "EU07ESIX")
                                          .WithFile(InScenery("mapy", "tory.scm"), "");

        Assert.Single(Build(files, texts).LoadAll());

        Assert.Empty(texts.AskedIndexes);
    }

    [Fact]
    public void A_starters_copy_stored_is_not_listed()
    {
        var texts = Texts();

        Assert.Empty(Build(StoredOnly("$kato.scn"), texts).LoadAll());
        Assert.Empty(texts.Asked);
    }

    /// <summary>A scenario the simulator gave no text of, looked at twice: tried, then left as nothing changed.</summary>
    private static (FakeStoredTexts Texts, Func<IReadOnlyList<SceneryChange>> Look) NotGiven(InMemoryFileSystem files)
    {
        var texts = new FakeStoredTexts();
        var watch = new SceneryFileWatch(files, Build(files, texts), new TestInstallation(files).Library, new AppState());
        IReadOnlyList<SceneryChange> Look() => watch.Look(Array.Empty<Scenery>());

        Assert.Empty(Look());
        Assert.Empty(Look());
        Assert.Single(texts.Asked);
        texts.Texts["kato.scn"] = LegacyText.CodePage1250.GetBytes(Scenery);
        return (texts, Look);
    }

    [Fact]
    public void A_scenario_not_given_is_asked_for_again_once_its_stored_scenario_is_saved()
    {
        var files = StoredOnly("kato.scn");
        var (_, look) = NotGiven(files);

        files.WriteAllText(InScenery("source", "files", "kato.scn.eu07"), "EU07ESSC saved");

        Assert.Equal("Katowice", Assert.Single(look()).Fresh!.Name);
    }

    [Fact]
    public void A_scenario_not_given_is_asked_for_again_with_another_simulator()
    {
        var (texts, look) = NotGiven(StoredOnly("kato.scn"));

        texts.Simulator = "eu07_new.exe";

        Assert.Equal("Katowice", Assert.Single(look()).Fresh!.Name);
    }

    [Fact]
    public void Another_simulator_is_one_picked_or_built_anew()
    {
        var installation = new TestInstallation();
        string picked = "eu07";
        installation.Files.WithExecutable(TestInstallation.At("eu07"));
        installation.Files.WithExecutable(TestInstallation.At("eu07_new"));
        var texts = Simulator(installation, new Simulators(installation.Files), () => picked);

        string first = texts.Simulator;
        Assert.Equal(first, texts.Simulator);
        picked = "eu07_new";
        string second = texts.Simulator;
        installation.Files.WrittenAt(TestInstallation.At("eu07_new"), new DateTime(2026, 2, 1));

        Assert.NotEqual(first, second);
        Assert.NotEqual(second, texts.Simulator);
    }

    private static SimulatorScenarioText Simulator(TestInstallation installation, IProcessLauncher processes,
                                                   Func<string> executable) =>
        new(installation.Files, installation.Paths, processes, installation.Executables, executable, installation.Log,
            TimeSpan.FromMilliseconds(200));

    [Fact]
    public void A_simulator_out_of_time_is_ended_and_the_file_it_left_removed()
    {
        var installation = new TestInstallation();
        installation.Files.WithExecutable(TestInstallation.At("eu07"));
        var simulators = new Simulators(installation.Files);

        Assert.Null(Simulator(installation, simulators, () => TestInstallation.At("eu07")).Read("kato.scn"));

        Assert.Equal(1, simulators.Started);
        Assert.Equal(0, simulators.Running);
        Assert.False(installation.Files.FileExists(TestInstallation.At("scenery", "$kato.scenario-text")));
    }

    [Fact]
    public async Task Only_a_few_simulators_are_asked_at_once()
    {
        var installation = new TestInstallation();
        installation.Files.WithExecutable(TestInstallation.At("eu07"));
        var simulators = new Simulators(installation.Files);
        var texts = Simulator(installation, simulators, () => TestInstallation.At("eu07"));

        await Task.WhenAll(Enumerable.Range(0, SimulatorScenarioText.AtOnce * 2).Select(i =>
            Task.Factory.StartNew(() => texts.Read($"kato{i}.scn"), TaskCreationOptions.LongRunning)));

        Assert.Equal(SimulatorScenarioText.AtOnce * 2, simulators.Started);
        Assert.InRange(simulators.Most, 1, SimulatorScenarioText.AtOnce);
    }

    /// <summary>Simulators that never end by themselves, and leave their file as they are ended.</summary>
    private sealed class Simulators(InMemoryFileSystem files) : IProcessLauncher
    {
        private readonly object _gate = new();

        public int Started { get; private set; }

        public int Running { get; private set; }

        public int Most { get; private set; }

        public IProcessHandle? Start(string executablePath, IReadOnlyList<string> arguments, string? workingDirectory,
                                     IReadOnlyDictionary<string, string> environment, bool captureErrors,
                                     out LaunchError? error)
        {
            error = null;
            lock (_gate)
            {
                Started++;
                Most = Math.Max(Most, ++Running);
            }
            return new Handle(() =>
            {
                lock (_gate)
                {
                    Running--;
                    files.WriteAllText(TestInstallation.At(arguments[^1].Split('/')), "half of it");
                }
            });
        }

        public bool OpenInShell(string pathOrUrl) => false;

        public IProcessHandle? FindRunning(string processName) => null;

        private sealed class Handle(Action ended) : IProcessHandle
        {
            private readonly TaskCompletionSource _exit = new();

            public bool HasExited => _exit.Task.IsCompleted;

            public int? ExitCode => HasExited ? -1 : null;

            public IReadOnlyList<string> ErrorTail => Array.Empty<string>();

            public Task WaitForExitAsync(CancellationToken cancellationToken = default) => _exit.Task;

            public void Kill()
            {
                ended();
                _exit.SetResult();
            }
        }
    }
}
