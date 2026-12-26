using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using StarterNG.Application;
using StarterNG.Controls;
using StarterNG.Domain.Settings;
using StarterNG.Infrastructure;
using StarterNG.Infrastructure.Vehicles;
using StarterNG.Tests.Fakes;
using StarterNG.Views;

namespace StarterNG.Tests;

[Collection(AvaloniaControls.Name)]
public class CabScreensWindowTests
{
    // The buttons are labelled in the starter's language.
    static CabScreensWindowTests()
    {
        HeadlessDrawing.Ensure();
        if (AppServices.CurrentOrNull is null)
        {
            var installation = new TestInstallation(new InMemoryFileSystem());
            AppServices.Initialize(installation.Paths, installation.Files, installation.Clock, installation.Environment);
        }
    }

    private static readonly DisplayMonitor First = new("Main:0,0", "Main", 2560, 1440, true);
    private static readonly DisplayMonitor Second = new("Side_LCD:-1920,0", "Side LCD", 1920, 1080, false);

    private static readonly VehicleScreens Ep09 =
        new("EP09-001", [new CabScreen("scripts/ente_ep09", 1), new CabScreen("scripts/timetable", 2)]);

    private static (CabScreensWindow Window, TestInstallation Installation) Open(string ini, params VehicleScreens[] vehicles)
    {
        HeadlessDrawing.Ensure();
        var installation = new TestInstallation();
        installation.Files.WriteAllText(installation.SettingsPaths.UserConfigPath(), ini);
        installation.SettingsStore.Load();
        var window = new CabScreensWindow(installation.SettingsStore, vehicles, [First, Second], First.Id);
        window.Show();
        Controls.Settle();
        return (window, installation);
    }

    private static List<T> All<T>(Window window) where T : Control => window.GetLogicalDescendants().OfType<T>().ToList();

    private static void Click(Window window, string text) =>
        All<Button>(window).First(button => Equals(button.Content, App.Loc[text])).RaiseEvent(Controls.Click());

    [Fact]
    public void A_window_added_goes_to_the_monitor_without_the_game_and_turns_the_windows_on()
    {
        var (window, installation) = Open("width 100\n", Ep09);

        Click(window, "CabScreensAdd");
        Click(window, "Save");

        Assert.True(window.Saved);
        Assert.True(window.WindowsShown);
        Assert.Equal(["scripts/ente_ep09 Side_LCD:-1920,0 1920 1080 0 0 1 1"], installation.SettingsStore.ScreenWindowLines());
        Assert.Equal("yes", installation.SettingsStore.FileValueOf("python.displaywindows"));
    }

    [Fact]
    public void Lines_not_touched_stay_as_written_and_other_vehicles_are_listed()
    {
        const string other = "dynamic/pkp/vectron_v1/vectron_renderer_d Gone:9,9 800 600 0 1.13333 1.6 2.13333";
        var (window, installation) = Open($"python.viewport {other}\npython.viewport broken\n", Ep09);

        var listed = All<ListBoxItem>(window).Where(item => item.Tag is CabScreen).Select(item => ((CabScreen)item.Tag!).Surface);
        Assert.Equal(["scripts/ente_ep09", "scripts/timetable", "dynamic/pkp/vectron_v1/vectron_renderer_d"], listed);
        Click(window, "Save");

        Assert.Equal([other, "broken"], installation.SettingsStore.ScreenWindowLines());
    }

    [Fact]
    public void Cancelled_nothing_is_written()
    {
        var (window, installation) = Open("width 100\n", Ep09);

        Click(window, "CabScreensAdd");
        Click(window, "Cancel");

        Assert.False(window.Saved);
        Assert.Empty(installation.SettingsStore.ScreenWindowLines());
    }

    [Fact]
    public void A_part_picked_from_the_list_is_written()
    {
        var (window, installation) = Open("width 100\n", Ep09);
        Click(window, "CabScreensAdd");

        All<ComboBox>(window)[^1].SelectedIndex = 2;
        Click(window, "Save");

        Assert.Equal(["scripts/ente_ep09 Side_LCD:-1920,0 1920 1080 1 0 2 1"], installation.SettingsStore.ScreenWindowLines());
    }

    [Fact]
    public void A_window_put_on_no_monitor_gets_a_size_of_its_own()
    {
        var (window, installation) = Open("width 100\n", Ep09);
        Click(window, "CabScreensAdd");

        All<ComboBox>(window)[0].SelectedIndex = 0;
        Controls.Settle();
        var size = All<NumericUpDown>(window);
        size[0].Value = 1024;
        size[1].Value = 768;
        Click(window, "Save");

        Assert.Equal(["scripts/ente_ep09 none 1024 768 0 0 1 1"], installation.SettingsStore.ScreenWindowLines()
            .Select(line => line.Replace(ScreenWindow.FreeWindow, "none")));
    }

    [Fact]
    public void A_part_of_ones_own_is_taken_from_the_numbers_and_from_the_board()
    {
        var (window, installation) = Open("width 100\n", Ep09);
        Click(window, "CabScreensAdd");
        var parts = All<ComboBox>(window)[^1];
        parts.SelectedIndex = parts.ItemCount - 1;

        var numbers = All<NumericUpDown>(window)[^4..];
        numbers[2].Value = 50;
        numbers[3].Value = 50;
        var board = All<ScreenPartBoard>(window).Single();
        Assert.True(board.Part.IsNear(new ScreenPart(0, 0, 0.5, 0.5)));

        Controls.Lay(board, 320, 240);
        board.Press(new Point(80, 60));
        board.DragTo(new Point(240, 60));
        Assert.Equal(50m, numbers[0].Value);
        Click(window, "Save");

        var saved = ScreenWindow.Parse(installation.SettingsStore.ScreenWindowLines().Single());
        Assert.True(saved!.Part.IsNear(new ScreenPart(0.5, 0, 0.5, 0.5)));
    }

    [Fact]
    public void With_the_screens_turned_off_the_window_says_so()
    {
        var (off, _) = Open("python.enabled no\n", Ep09);
        var (on, _) = Open("python.enabled yes\n", Ep09);

        Assert.Contains(All<TextBlock>(off), text => text.Text == App.Loc["CabScreensOff"]);
        Assert.DoesNotContain(All<TextBlock>(on), text => text.Text == App.Loc["CabScreensOff"]);
    }

    [Fact]
    public void With_no_vehicle_the_window_opens_and_saves()
    {
        var (window, _) = Open("");

        Click(window, "Save");

        Assert.True(window.Saved);
    }

    [Fact]
    public void The_part_is_drawn_moved_and_resized_by_the_mouse()
    {
        var board = new ScreenPartBoard();
        Controls.Lay(board, 200, 100);

        board.Press(new Point(20, 10));
        board.DragTo(new Point(120, 60));
        Assert.True(board.Part.IsNear(new ScreenPart(0.1, 0.1, 0.5, 0.5)));

        board = Again(board.Part);
        board.Press(new Point(60, 30));
        board.DragTo(new Point(260, 30));
        Assert.True(board.Part.IsNear(new ScreenPart(0.5, 0.1, 0.5, 0.5)));

        board = Again(new ScreenPart(0, 0, 0.5, 0.5));
        board.Press(new Point(98, 48));
        board.DragTo(new Point(198, 98));
        Assert.True(board.Part.IsNear(ScreenPart.Whole));

        static ScreenPartBoard Again(ScreenPart part)
        {
            var board = new ScreenPartBoard { Part = part };
            Controls.Lay(board, 200, 100);
            return board;
        }
    }

    [Theory]
    [InlineData("Generic_PnP_Monitor:-1920,40", -1920, 40)]
    [InlineData("A:B:0,0", 0, 0)]
    public void The_place_of_a_monitor_is_in_its_id(string id, int x, int y) =>
        Assert.Equal(new PixelPoint(x, y), CabScreensWindow.PlaceOf(id));
}
