using StarterNG.Infrastructure.Adapters;

namespace StarterNG.Tests;

public class GamePathsTests
{
    [Fact]
    public void Wellknown_folders_hang_off_the_installation_root()
    {
        var paths = new GamePaths(Path.Combine("opt", "maszyna"));

        Assert.Equal(Path.Combine("opt", "maszyna", "scenery"), paths.Scenery);
        Assert.Equal(Path.Combine("opt", "maszyna", "dynamic"), paths.Dynamic);
        Assert.Equal(Path.Combine("opt", "maszyna", "textures", "mini"), paths.MiniTextures);
        Assert.Equal(Path.Combine("opt", "maszyna", "starter", "bledy.txt"), paths.DiagnosticsLog);
    }

    [Fact]
    public void Started_from_starter_app_the_starter_belongs_to_the_folder_holding_the_bundle()
    {
        string bundle = Path.Combine("Users", "kolejarz", "Games", "MaSzyna", "Starter.app");
        string macOs = Path.Combine(bundle, "Contents", "MacOS") + Path.DirectorySeparatorChar;

        Assert.Equal(bundle, GamePaths.BundleOf(macOs));
    }

    [Theory]
    [InlineData("opt/maszyna/")]
    [InlineData("Games/MaSzyna/Contents/MacOS/")]
    [InlineData("MacOS")]
    public void Outside_a_bundle_there_is_none(string folder)
    {
        Assert.Null(GamePaths.BundleOf(folder));
    }

    [Fact]
    public void A_bundle_that_was_not_moved_is_where_it_is()
    {
        string bundle = Path.Combine("Users", "kolejarz", "Games", "MaSzyna", "Starter.app");

        Assert.Equal(bundle, StarterNG.Infrastructure.MacTranslocation.Original(bundle));
    }

    [Fact]
    public void FromRoot_joins_segments_below_the_root()
    {
        var paths = new GamePaths("game");

        Assert.Equal(Path.Combine("game", "data", "load_weights.txt"),
                     paths.FromRoot("data", "load_weights.txt"));
    }
}
