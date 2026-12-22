using System.Text;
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
}
