using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Material.Icons;
using Material.Icons.Avalonia;

namespace StarterNG.Controls;

/// <summary>
/// The starter's windows under gamescope, SteamOS's game mode (or gamescope started by
/// hand): it shows one window at a time over the whole screen and is no window manager.
/// No window gets a title bar or a close button from it, and a request to maximize is
/// not answered, so gamescope stretches a window of its first size over the screen.
/// Here each window over another gets a bar with its title and a close button, Esc closes
/// it whatever it says otherwise, and every window takes the size of the screen itself.
/// </summary>
public static class GamescopeWindows
{
    private static readonly AttachedProperty<bool> FittedProperty =
        AvaloniaProperty.RegisterAttached<Window, bool>("GamescopeFitted", typeof(GamescopeWindows));

    private static readonly IBrush BarLine = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80));

    private static Func<string> _closeLabel = () => "Close";
    private static bool _installed;

    /// <summary>
    /// XDG_CURRENT_DESKTOP is gamescope in SteamOS's game mode and in the sessions made
    /// after it; GAMESCOPE_WAYLAND_DISPLAY is set by any gamescope for what it starts,
    /// one started by hand on a desktop too. Steam's Big Picture on a desktop is neither:
    /// its window manager still draws the bars.
    /// </summary>
    public static bool IsGamescope(Func<string, string?> variable) =>
        string.Equals(variable("XDG_CURRENT_DESKTOP"), "gamescope", StringComparison.OrdinalIgnoreCase)
        || !string.IsNullOrEmpty(variable("GAMESCOPE_WAYLAND_DISPLAY"));

    /// <summary>Whether the starter runs under gamescope; set once by <see cref="Install"/>.</summary>
    public static bool Active { get; set; }

    public static void Install(bool active, Func<string> closeLabel)
    {
        Active = active;
        _closeLabel = closeLabel;
        if (_installed)
            return;

        _installed = true;
        OwnedWindows.WhenOpened(OnOpened);
    }

    private static void OnOpened(Window window)
    {
        // The main window, with no owner, has a bar of its own and fills the screen from its
        // constructor; the splash goes by itself. A window may say twice that it opened.
        if (!Active || window.GetValue(FittedProperty))
            return;

        window.SetValue(FittedProperty, true);
        AddTitleBar(window);
        FillScreen(window);
    }

    /// <summary>
    /// The main window's way out, at the end of its own bar: gamescope draws it no close
    /// button either, and the starter could be left only from Steam's menu.
    /// </summary>
    public static Button ExitButton(Window window, string label)
    {
        var exit = new Button
        {
            Width = 48,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = new MaterialIcon { Kind = MaterialIconKind.Power, Width = 16, Height = 16 }
        };
        exit.Classes.Add("Basic");
        Relabel(exit, label);
        exit.Click += (_, _) => window.Close();
        return exit;
    }

    /// <summary>What the exit button says in a tooltip and to a screen reader, in the language now chosen.</summary>
    public static void Relabel(Button exit, string label)
    {
        ToolTip.SetTip(exit, label);
        AutomationProperties.SetName(exit, label);
    }

    /// <summary>The window's title and a close button above what it shows, after it in Tab order.</summary>
    public static void AddTitleBar(Window window)
    {
        if (window.Content is not Control content)
            return;

        // Over the whole screen a window sized to what it shows keeps it in the middle.
        if (window.SizeToContent != SizeToContent.Manual)
        {
            content.HorizontalAlignment = HorizontalAlignment.Center;
            content.VerticalAlignment = VerticalAlignment.Center;
        }

        var title = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0),
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        title[!TextBlock.TextProperty] = window[!Window.TitleProperty];

        var close = new Button
        {
            Content = _closeLabel(),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 4)
        };
        close.Classes.Add("Flat");
        close.Click += (_, _) => window.Close();

        var bar = new DockPanel
        {
            Background = Brushes.Transparent,
            Children = { close, title }
        };
        DockPanel.SetDock(close, Dock.Right);

        var line = new Border
        {
            BorderBrush = BarLine,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = bar
        };

        window.Content = null;
        Grid.SetRow(content, 1);
        Grid.SetRow(line, 0);
        // What the window shows first, so Tab and the first focus reach it before the bar.
        window.Content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Children = { content, line }
        };
    }

    /// <summary>The size and place of the screen's working area, which gamescope then shows as it is.</summary>
    public static void FillScreen(Window window)
    {
        var screen = window.Screens.ScreenFromWindow(window)
                     ?? window.Screens.ScreenFromPoint(window.Position)
                     ?? window.Screens.Primary;
        if (screen is null)
            return;

        var area = screen.WorkingArea;
        double width = area.Width / screen.Scaling;
        double height = area.Height / screen.Scaling;
        window.SizeToContent = SizeToContent.Manual;
        window.MinWidth = Math.Min(window.MinWidth, width);
        window.MinHeight = Math.Min(window.MinHeight, height);
        window.MaxWidth = Math.Max(window.MaxWidth, width);
        window.MaxHeight = Math.Max(window.MaxHeight, height);
        window.Position = area.Position;
        window.Width = width;
        window.Height = height;
    }
}
