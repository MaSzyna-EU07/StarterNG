using System.Text;
using StarterNG.Domain.Settings;
using StarterNG.Infrastructure.Vehicles;
using StarterNG.Tests.Fakes;

namespace StarterNG.Tests;

public class CabScreensTests
{
    // The one of issue 94: 800x600 out of the top left corner of a picture of 1280x1280.
    private const string Vectron =
        "dynamic/pkp/vectron_v1/vectron_renderer_d Generic_PnP_Monitor:1920,0 800 600 0 1.13333 1.6 2.13333";

    private static IReadOnlyList<CabScreen> Read(string folder, string mmd, params (string File, string Text)[] files)
    {
        var disk = new InMemoryFileSystem();
        foreach (var (file, text) in files)
            disk.WriteAllBytes(TestInstallation.At(["dynamic", .. file.Split('/')]), Encoding.ASCII.GetBytes(text));
        var installation = new TestInstallation(disk);
        return new CabScreensReader(disk, installation.Paths, installation.Log).Read(folder, mmd);
    }

    [Fact]
    public void Screens_are_named_as_the_simulator_looks_for_them()
    {
        var screens = Read("PKP/EN57AL_v1", "EN57AL", ("PKP/EN57AL_v1/EN57AL.mmd", """
            cab1definition: 0 0 0
            pyscreen: { Screen_EN57AL target: ekran_l parameters: zadajnik=1&ipsz=1 }
            // pyscreen: { old target: x }
            /* pyscreen: a b
            pyscreen: c d */
            pyscreen: ekran_wlaczony scripts/koliber
            """));

        Assert.Equal([new CabScreen("dynamic/pkp/en57al_v1/screen_en57al", 1), new CabScreen("scripts/koliber", 1)], screens);
    }

    [Fact]
    public void Includes_are_followed_with_their_parameters_from_the_folder_of_the_vehicle()
    {
        var screens = Read("pkp\\v", "a.mmd",
            ("pkp/v/a.mmd", "include\ninc/b.inc\nRenderer_D\nend\npyscreen: x last"),
            ("pkp/v/inc/b.inc", "include c.inc (p1) end pyscreen: { (p2) target: t }"),
            ("pkp/v/c.inc", "pyscreen: { pre_(p1) target: t }"));

        Assert.Equal(["dynamic/pkp/v/pre_renderer_d", "dynamic/pkp/v/none", "dynamic/pkp/v/last"], screens.Select(s => s.Surface));
    }

    [Fact]
    public void A_screen_shown_twice_in_the_cab_is_one_with_its_count()
    {
        var screen = Assert.Single(Read("v", "a", ("v/a.mmd", """
            cab1definition: 0 pyscreen: kartka scripts/timetable
            cab2definition: 0 pyscreen: kartka_podswietlona scripts/timetable
            cab0definition: 0 pyscreen: kartka scripts/timetable
            """)));

        Assert.Equal(new CabScreen("scripts/timetable", 2), screen);
    }

    [Fact]
    public void A_missing_file_or_one_including_itself_ends()
    {
        Assert.Empty(Read("v", "a"));
        Assert.Empty(Read("v", "a", ("v/a.mmd", "include a.mmd end include a.mmd end")));
        Assert.Empty(Read("v", "a", ("v/a.mmd", "pyscreen:")));
    }

    [Fact]
    public void The_line_of_the_issue_is_the_top_left_corner_and_writes_back_the_same()
    {
        var window = ScreenWindow.Parse(Vectron)!;

        Assert.Equal("Generic_PnP_Monitor:1920,0", window.Monitor);
        Assert.True(window.Part.IsNear(new ScreenPart(0, 0, 0.625, 0.46875)));
        Assert.Equal(Vectron, window.ToValue());
    }

    [Fact]
    public void The_whole_picture_is_no_offset_at_scale_one()
    {
        var window = new ScreenWindow("s", ScreenWindow.FreeWindow, 800, 600, ScreenPart.Whole);

        Assert.Equal("s window 800 600 0 0 1 1", window.ToValue());
        Assert.Equal(ScreenPart.Whole, ScreenWindow.Parse(window.ToValue())!.Part);
    }

    [Fact]
    public void The_bottom_right_quarter_comes_back()
    {
        var part = new ScreenPart(0.5, 0.5, 0.5, 0.5);
        string value = new ScreenWindow("s", "window", 8, 6, part).ToValue();

        Assert.Equal("s window 8 6 1 0 2 2", value);
        Assert.True(ScreenWindow.Parse(value)!.Part.IsNear(part));
    }

    [Theory]
    [InlineData("s window 800 600 0 0 1")]
    [InlineData("s window 800 600 0 0 1 0")]
    [InlineData("s window 800 x 0 0 1 1")]
    [InlineData("s window 800 600 0 0 1 nan")]
    [InlineData("")]
    public void A_line_that_is_no_window_is_none(string value) => Assert.Null(ScreenWindow.Parse(value));

    private static TestInstallation WithIni(string text)
    {
        var installation = new TestInstallation();
        installation.Files.WriteAllText(installation.SettingsPaths.UserConfigPath(), text);
        installation.SettingsStore.Load();
        return installation;
    }

    private static string Ini(TestInstallation installation) =>
        installation.Files.ReadAllText(installation.SettingsPaths.UserConfigPath()).Replace("\r\n", "\n");

    [Fact]
    public void Saving_the_windows_leaves_the_rest_of_the_file_alone()
    {
        var installation = WithIni("""
            fullscreen yes
            python.viewport a window 1 1 0 0 1 1 // mine
            python.viewport b window 1 1 0 0 1 1
            python.viewport broken /* a note
            python.viewport hidden */
            width 1234
            endconfig
            python.viewport past window 1 1 0 0 1 1
            """.Replace("\r\n", "\n"));
        installation.SettingsStore.Settings.Fullscreen = false;

        Assert.Equal(["a window 1 1 0 0 1 1", "b window 1 1 0 0 1 1", "broken"], installation.SettingsStore.ScreenWindowLines());
        Assert.True(installation.SettingsStore.SaveScreenWindows(["a window 1 1 0 0 1 1", "c window 2 2 0 0 1 1"], shown: true));

        Assert.Equal("""
            fullscreen yes
            python.viewport c window 2 2 0 0 1 1
            python.viewport a window 1 1 0 0 1 1 // mine
            /* a note
            python.viewport hidden */
            width 1234
            python.displaywindows yes
            endconfig
            python.viewport past window 1 1 0 0 1 1
            """.Replace("\r\n", "\n"), Ini(installation));
    }

    [Fact]
    public void A_later_save_of_the_settings_keeps_the_windows()
    {
        var installation = WithIni("python.displaywindows no\n");
        installation.SettingsStore.SaveScreenWindows([Vectron, Vectron], shown: true);

        installation.SettingsStore.Save();

        Assert.Equal([Vectron, Vectron], installation.SettingsStore.ScreenWindowLines());
        Assert.Contains("python.displaywindows yes", Ini(installation));
    }

    [Fact]
    public void Windows_go_onto_what_was_edited_elsewhere_and_the_change_is_still_seen()
    {
        var installation = WithIni("width 100\n");
        string path = installation.SettingsPaths.UserConfigPath();
        installation.Files.WriteAllText(path, "width 200\npython.viewport a window 1 1 0 0 1 1\n");
        installation.Files.WrittenAt(path, installation.Files.LastWriteTimeUtc.AddMinutes(5));

        Assert.Equal(["a window 1 1 0 0 1 1"], installation.SettingsStore.ScreenWindowLines());
        Assert.True(installation.SettingsStore.SaveScreenWindows([Vectron], shown: true));
        installation.Files.WrittenAt(path, installation.Files.LastWriteTimeUtc.AddMinutes(6));

        Assert.Contains("width 200", Ini(installation));
        Assert.True(installation.SettingsStore.IsConfigNewerOnDisk());
        installation.SettingsStore.Save();
        Assert.Contains("width 200", Ini(installation));
        Assert.Equal([Vectron], installation.SettingsStore.ScreenWindowLines());
    }
}
