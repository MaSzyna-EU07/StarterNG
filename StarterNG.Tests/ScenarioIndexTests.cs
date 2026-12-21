using System.Text;
using StarterNG.Domain.Sceneries;
using StarterNG.Infrastructure.Adapters;
using StarterNG.Infrastructure.Sceneries;
using StarterNG.Tests.Fakes;

namespace StarterNG.Tests;

/// <summary>
/// The index the simulator writes of a scenario beside the packages of its maps: with
/// the files of the maps gone, the scenario still lists the trainsets of its files of
/// consists, from the text the index keeps of them.
/// </summary>
public class ScenarioIndexTests
{
    private const string Scenery =
        "//$n Katowice\r\n" +
        "include mapy/tory.scm end\r\n" +
        "FirstInit\r\n" +
        "include mapy/sklady.scm end\r\n";

    private const string Consists =
        "trainset Osobowy tor1 0 0\r\n" +
        "//$o Osobowy do Gliwic\r\n" +
        "node -1 0 EN57 dynamic pkp/en57 en57 en57 0 headdriver 3 0 enddynamic\r\n" +
        "endtrainset\r\n" +
        "node -1 0 auto dynamic road/zuk zuk zuk 0 nobody 0 0 enddynamic\r\n";

    private static readonly string SceneryFolder = Path.Combine("game", "scenery");

    private static string InScenery(params string[] parts) => Path.Combine([SceneryFolder, .. parts]);

    private static SceneryRepository Build(InMemoryFileSystem files)
    {
        var paths = new GamePaths("game");
        var clock = new FixedClock(new DateTime(2026, 1, 1));
        return new SceneryRepository(files, paths, new FileDiagnosticsLog(files, clock, paths),
                                     new SceneryParser(clock, new StubRandom()));
    }

    private static byte[] Index(int version, string consists)
    {
        byte[] text = LegacyText.CodePage1250.GetBytes(consists);
        byte[] head = Encoding.ASCII.GetBytes(
            "// the index of a scenario\n" +
            $"version\t{version}\n" +
            "scenario\tkato.scn\n" +
            "mark\t1\tn Katowice\n" +
            "held\tmapy/tory.scm\n" +
            "held\tmapy/sklady.scm\n" +
            "trainset\tmapy/sklady.scm\t1\t4\tosobowy\ttor1\t0\t0\t0\n" +
            $"text\tmapy/sklady.scm\t{text.Length}\n");
        return [.. head, .. text, (byte)'\n'];
    }

    private static InMemoryFileSystem WithIndex(InMemoryFileSystem files, byte[] index)
    {
        files.WriteAllBytes(InScenery("source", "kato.scenario.eu07"), index);
        return files;
    }

    [Fact]
    public void Without_the_files_of_its_maps_a_scenery_lists_the_trainsets_its_index_keeps()
    {
        var files = WithIndex(new InMemoryFileSystem().WithFile(InScenery("kato.scn"), Scenery), Index(1, Consists));

        var scenery = Assert.Single(Build(files).LoadAll());

        var trainset = Assert.Single(scenery.Trainsets);
        Assert.Equal("Osobowy", trainset.Name);
        Assert.Equal("Osobowy do Gliwic", trainset.Description);
        Assert.Equal("mapy/sklady.scm", trainset.SourceFile);
        // Neither the map nor the file of consists is missing: the simulator reads them from the packages.
        Assert.DoesNotContain(scenery.Faults, fault => fault.Kind == SceneryFaultKind.MissingInclude);

        // The copy written for a start carries the file of consists, as with the file there.
        string exported = LegacyText.CodePage1250.GetString(
            scenery.BuildExportBytes(skipDecorTrainsets: false, new StubRandom()));
        Assert.Contains("node -1 0 auto dynamic road/zuk", exported);
        Assert.Contains("EN57", exported);
        Assert.DoesNotContain("include mapy/sklady.scm end", exported);
        Assert.Contains("include mapy/tory.scm end", exported);
    }

    [Fact]
    public void A_file_there_wins_over_the_text_of_the_index()
    {
        var files = WithIndex(new InMemoryFileSystem()
                                  .WithFile(InScenery("kato.scn"), Scenery)
                                  .WithFile(InScenery("mapy", "sklady.scm"), Consists.Replace("Osobowy", "Pospieszny")),
                              Index(1, Consists));

        var scenery = Assert.Single(Build(files).LoadAll());

        Assert.Equal("Pospieszny", Assert.Single(scenery.Trainsets).Name);
    }

    [Fact]
    public void An_index_of_a_newer_version_is_not_read()
    {
        var files = WithIndex(new InMemoryFileSystem().WithFile(InScenery("kato.scn"), Scenery), Index(2, Consists));

        var scenery = Assert.Single(Build(files).LoadAll());

        Assert.Empty(scenery.Trainsets);
        Assert.Contains(scenery.Faults, fault => fault.Kind == SceneryFaultKind.MissingInclude);
    }

    [Fact]
    public void The_text_of_a_file_keeps_its_bytes_and_its_names_are_found_in_any_case_and_with_either_slash()
    {
        string consists = "trainset Łódź tor 0 0\r\nendtrainset\n";

        var index = ScenarioIndex.Parse(Index(1, consists));

        Assert.NotNull(index);
        Assert.Equal(LegacyText.CodePage1250.GetBytes(consists), index.Text(@"MAPY\Sklady.scm"));
        Assert.True(index.Holds("Mapy/Tory.scm"));
        Assert.False(index.Holds("mapy/inne.scm"));
        Assert.Null(index.Text("mapy/tory.scm"));
    }

    [Fact]
    public void An_index_cut_short_or_with_no_version_is_not_read()
    {
        Assert.Null(ScenarioIndex.Parse(Encoding.ASCII.GetBytes("version\t1\ntext\tmapy/a.scm\t100\nkrotko\n")));
        Assert.Null(ScenarioIndex.Parse(Encoding.ASCII.GetBytes("held\tmapy/a.scm\n")));
        Assert.NotNull(ScenarioIndex.Parse(Encoding.ASCII.GetBytes("version\t1\nfuture\tkey\nheld\tmapy/a.scm\n")));
    }
}
