using Avalonia.Controls;
using Avalonia.Input;
using Eu07.BlackBox.Views;
using StarterNG.Application;
using StarterNG.Controls;
using StarterNG.Tests.Fakes;
using StarterNG.Views;
using StarterNG.Views.Tapes;

namespace StarterNG.Tests;

/// <summary>
/// Every window the starter opens over another, opened as the starter opens it: under
/// gamescope, SteamOS's game mode, Esc and the bar it is given there are its only ways out.
/// </summary>
[Collection(AvaloniaControls.Name)]
public class EveryWindowEscapeTests
{
    private static bool _installed;

    // Not in a static constructor: the names below are read while the tests are found, on
    // another thread than the one the controls belong to.
    public EveryWindowEscapeTests()
    {
        HeadlessDrawing.Ensure();
        if (!_installed)
        {
            _installed = true;
            DialogKeyboard.Install();
            GamescopeWindows.Install(false, () => "Zamknij");
            // The starter's colours, which the windows written in XAML ask for by name.
            Avalonia.Application.Current!.Styles.Add(
                new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://Starter/"))
                {
                    Source = new Uri("avares://Starter/Styles/Carbon.axaml")
                });
        }
        if (AppServices.CurrentOrNull is null)
        {
            var installation = new TestInstallation(new InMemoryFileSystem());
            AppServices.Initialize(installation.Paths, installation.Files, installation.Clock, installation.Environment);
        }
    }

    // How the starter opens each of them over its owner, and what it waits on there, if anything.
    private static readonly Dictionary<string, Func<Window, Task?>> Windows = new()
    {
        [nameof(HaslerTapeWindow)] = owner =>
        {
            new HaslerTapeWindow().Show(owner);
            return null;
        },
        [nameof(BlackBoxWindow)] = owner =>
        {
            new BlackBoxWindow(new StarterBlackBoxStrings()) { CanOpenFiles = false }.Show(owner);
            return null;
        },
        [nameof(LogAndToolsWindow)] = owner => new LogAndToolsWindow().ShowDialog(owner),
        [nameof(RulesWindow)] = owner => new RulesWindow().ShowDialog(owner),
        [nameof(VehicleBaseWindow)] = owner => new VehicleBaseWindow().ShowDialog(owner),
        ["AboutWindow"] = owner => AboutWindow.Create().ShowDialog(owner),
        ["ShortcutsWindow"] = owner => ShortcutsWindow.Create().ShowDialog(owner),
        ["MessageBox"] = owner => MessageBox.Show(owner, "Treść", "Tytuł", MessageBoxButtons.YesNo),
        ["IniChangesWindow"] = owner => IniChangesWindow.Show(owner, "eu07.ini", Array.Empty<IniChange>(), false),
        ["TextureRandomizerDialog"] = owner =>
            new TextureRandomizerDialog(new Cursor(StandardCursorType.Hand)).ShowAsync(owner)
    };

    // One test over them all, not a theory: its cases would each run on a thread of their
    // own, and the controls belong to the one that made the first.
    [Fact]
    public void Under_gamescope_esc_closes_every_one_of_them()
    {
        var open = Windows.Keys.Where(name => !ClosesOnEscape(name)).ToList();

        Assert.True(open.Count == 0, $"Still open after Esc: {string.Join(", ", open)}");
    }

    private static bool ClosesOnEscape(string name)
    {
        GamescopeWindows.Active = true;
        var owner = new Window();
        owner.Show();
        try
        {
            var shown = Windows[name](owner);
            Controls.Settle();
            var window = Assert.Single(owner.OwnedWindows);
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            // Where the key comes in: at what has the focus, or else at the window.
            var at = window.FocusManager?.GetFocusedElement() as Control ?? window;
            Controls.Press(at, Key.Escape);
            // What waited on the window goes on through the dispatcher once it closed: left
            // to go on after the test, it ran on another thread and took the controls of
            // the tests after it with it.
            if (closed && shown is not null)
                Assert.True(SpinWait.SpinUntil(() =>
                {
                    Controls.Settle();
                    return shown.IsCompleted;
                }, TimeSpan.FromSeconds(5)), $"{name} closed, but what waited on it did not go on");
            Controls.Settle();
            return closed;
        }
        finally
        {
            GamescopeWindows.Active = false;
            foreach (var left in owner.OwnedWindows.ToList())
                left.Close();
            owner.Close();
        }
    }

    [Fact]
    public void Every_window_class_of_the_starter_is_tried()
    {
        // The main window and the splash have no owner; the others are opened over one.
        var own = new[] { typeof(MainWindow), typeof(SplashWindow) };
        var classes = new[] { typeof(MainWindow).Assembly, typeof(BlackBoxWindow).Assembly }
                      .SelectMany(a => a.GetTypes())
                      .Where(t => typeof(Window).IsAssignableFrom(t) && !t.IsAbstract && !own.Contains(t))
                      .Select(t => t.Name);

        Assert.All(classes, c => Assert.Contains(c, (IDictionary<string, Func<Window, Task?>>)Windows));
    }
}
