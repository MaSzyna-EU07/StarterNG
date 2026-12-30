using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using StarterNG.Application;
using StarterNG.Controls;
using StarterNG.Domain.Settings;
using StarterNG.Infrastructure;
using StarterNG.Infrastructure.Vehicles;

namespace StarterNG.Views;

/// <summary>A vehicle of the consist picked, with the screens of its cab.</summary>
public sealed record VehicleScreens(string Name, IReadOnlyList<CabScreen> Screens);

/// <summary>
/// The screens of the cab on monitors of their own: which screen, on which monitor, which part of it. The windows are
/// kept by the screen, so they come with every vehicle that has it (<see cref="ScreenWindow"/>).
/// </summary>
public sealed class CabScreensWindow : Window
{
    /// <summary>A window as edited here; <see cref="Line"/> is its line of eu07.ini while nothing in it was changed.</summary>
    private sealed class Entry
    {
        public required ScreenWindow Window;
        public string? Line;
        // The numbers of a part of one's own are shown even while they make one of the parts on the list.
        public bool OwnPart;
    }

    private static readonly (string Text, ScreenPart Part)[] Parts =
    [
        ("CabScreensWhole", ScreenPart.Whole),
        ("CabScreensLeftHalf", new ScreenPart(0, 0, 0.5, 1)),
        ("CabScreensRightHalf", new ScreenPart(0.5, 0, 0.5, 1)),
        ("CabScreensTopHalf", new ScreenPart(0, 0, 1, 0.5)),
        ("CabScreensBottomHalf", new ScreenPart(0, 0.5, 1, 0.5))
    ];

    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9098A0"));
    private static readonly IBrush Warning = new SolidColorBrush(Color.Parse("#E0A030"));

    private readonly SettingsStore _store;
    private readonly IReadOnlyList<VehicleScreens> _vehicles;
    private readonly IReadOnlyList<DisplayMonitor> _monitors;
    private readonly string? _gameMonitor;
    private readonly List<Entry> _entries = new();

    // Lines that are no window the simulator would read: they stay in the file.
    private readonly List<string> _unread = new();

    private readonly CheckBox _shown = new();
    private readonly ListBox _list = new();
    private readonly StackPanel _details = new() { Spacing = 10 };
    private readonly TextBlock _failed = new() { Foreground = Warning, TextWrapping = TextWrapping.Wrap, IsVisible = false };

    /// <param name="gameMonitor">The monitor the simulator itself fills or opens on; null when unknown.</param>
    public CabScreensWindow(SettingsStore store, IReadOnlyList<VehicleScreens> vehicles,
                            IReadOnlyList<DisplayMonitor> monitors, string? gameMonitor)
    {
        _store = store;
        _vehicles = vehicles;
        _monitors = monitors;
        _gameMonitor = gameMonitor;

        foreach (string line in store.ScreenWindowLines())
            if (ScreenWindow.Parse(line) is { } window)
                _entries.Add(new Entry { Window = window, Line = line });
            else
                _unread.Add(line);

        Title = App.Loc["CabScreensTitle"];
        Width = 940;
        Height = 640;
        MinWidth = 700;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _shown.Content = App.Loc["CabScreensShow"];
        _shown.IsChecked = SimulatorKeys.Named(SettingsStore.ScreenWindowsKey).RawIn(store.Settings) is { } raw &&
                           SimulatorKey.ParseToggle(raw);
        AutomationProperties.SetName(_list, App.Loc["CabScreensList"]);
        _list.SelectionChanged += (_, _) => ShowDetails();

        var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 12) };
        top.Children.Add(Text(App.Loc["CabScreensIntro"]));
        if (!store.Settings.PythonScreens)
            top.Children.Add(Text(App.Loc["CabScreensOff"], Warning));
        top.Children.Add(_shown);

        var middle = new Grid { ColumnDefinitions = new ColumnDefinitions("270,14,*") };
        var right = new ScrollViewer { Content = _details };
        Grid.SetColumn(right, 2);
        middle.Children.Add(_list);
        middle.Children.Add(right);

        var root = new DockPanel { Margin = new Thickness(16) };
        var bottom = Bottom();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(middle);
        Content = root;

        FillList();
    }

    /// <summary>Whether the windows were saved.</summary>
    public bool Saved { get; private set; }

    /// <summary>Whether the windows are to show, as last set here.</summary>
    public bool WindowsShown => _shown.IsChecked == true;

    private Control Bottom()
    {
        var identify = ActionButton("CabScreensIdentify", "Flat", Identify);
        identify.IsVisible = _monitors.Count > 0;
        var save = ActionButton("Save", "Accent", SaveAndClose);
        save.IsDefault = true;
        var cancel = ActionButton("Cancel", "Flat", Close);
        cancel.IsCancel = true;

        var row = new DockPanel();
        DockPanel.SetDock(identify, Dock.Left);
        row.Children.Add(identify);
        row.Children.Add(MessageBox.ButtonRow(save, cancel));

        return new StackPanel { Spacing = 8, Margin = new Thickness(0, 12, 0, 0), Children = { _failed, row } };
    }

    internal void SaveAndClose()
    {
        var lines = _entries.Select(entry => entry.Line ?? entry.Window.ToValue()).Concat(_unread).ToList();
        Saved = _store.SaveScreenWindows(lines, WindowsShown);
        if (Saved)
        {
            Close();
            return;
        }
        _failed.Text = App.Loc["SettingsNotSaved"];
        _failed.IsVisible = true;
    }

    // ── The screens ────────────────────────────────────────────────────────

    private void FillList()
    {
        var listed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var vehicle in _vehicles.Where(vehicle => vehicle.Screens.Count > 0))
        {
            AddHeader(vehicle.Name);
            foreach (var screen in vehicle.Screens)
            {
                listed.Add(screen.Surface);
                AddScreen(screen);
            }
        }
        if (listed.Count == 0)
            AddHeader(App.Loc[_vehicles.Count == 0 ? "CabScreensNoVehicle" : "CabScreensNone"]);

        var others = _entries.Select(entry => entry.Window.Surface).Distinct().Where(surface => !listed.Contains(surface)).ToList();
        if (others.Count > 0)
            AddHeader(App.Loc["CabScreensOthers"]);
        foreach (string surface in others)
            AddScreen(new CabScreen(surface, 1));

        var items = _list.Items.OfType<ListBoxItem>().Where(item => item.Tag is CabScreen).ToList();
        _list.SelectedItem = items.FirstOrDefault(item => WindowsOf((CabScreen)item.Tag!).Any()) ?? items.FirstOrDefault();
        ShowDetails();
    }

    private void AddHeader(string text) =>
        _list.Items.Add(new ListBoxItem
        {
            IsEnabled = false,
            Content = new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }
        });

    private void AddScreen(CabScreen screen)
    {
        var item = new ListBoxItem { Tag = screen };
        ToolTip.SetTip(item, screen.Surface);
        _list.Items.Add(item);
        Label(item);
    }

    private void Label(ListBoxItem item)
    {
        var screen = (CabScreen)item.Tag!;
        int windows = WindowsOf(screen).Count();
        string name = NameOf(screen);
        string count = windows == 0 ? App.Loc["CabScreensCabOnly"] : string.Format(App.Loc["CabScreensCount"], windows);
        AutomationProperties.SetName(item, $"{name}, {count}");
        item.Content = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = count, FontSize = 11, Foreground = windows == 0 ? Dim : Brushes.LimeGreen }
            }
        };
    }

    private static string NameOf(CabScreen screen) => screen.Surface[(screen.Surface.LastIndexOf('/') + 1)..];

    private IEnumerable<Entry> WindowsOf(CabScreen screen) => _entries.Where(entry => entry.Window.Surface == screen.Surface);

    // ── The windows of the screen picked ───────────────────────────────────

    private void ShowDetails()
    {
        _details.Children.Clear();
        if (_list.SelectedItem is not ListBoxItem { Tag: CabScreen screen })
        {
            _details.Children.Add(Text(App.Loc["CabScreensPick"], Dim));
            return;
        }

        _details.Children.Add(new TextBlock { Text = NameOf(screen), FontSize = 18, FontWeight = FontWeight.SemiBold });
        if (screen.Count > 1)
            _details.Children.Add(Text(string.Format(App.Loc["CabScreensTwice"], screen.Count), Dim));

        var windows = WindowsOf(screen).ToList();
        for (int i = 0; i < windows.Count; i++)
            _details.Children.Add(Card(windows[i], i + 1));
        if (windows.Count == 0)
            _details.Children.Add(Text(App.Loc["CabScreensNoWindow"], Dim));

        var add = ActionButton(windows.Count == 0 ? "CabScreensAdd" : "CabScreensAddNext", windows.Count == 0 ? "Accent" : "Flat",
                               () => AddWindow(screen));
        add.HorizontalAlignment = HorizontalAlignment.Left;
        _details.Children.Add(add);
    }

    private void AddWindow(CabScreen screen)
    {
        // A monitor nothing is on yet, or else a window that covers none.
        var free = _monitors.FirstOrDefault(m => m.Id != _gameMonitor && _entries.All(entry => entry.Window.Monitor != m.Id));
        _entries.Add(new Entry
        {
            Window = free is null || _gameMonitor is null
                ? new ScreenWindow(screen.Surface, ScreenWindow.FreeWindow, 800, 600, ScreenPart.Whole)
                : new ScreenWindow(screen.Surface, free.Id, free.Width, free.Height, ScreenPart.Whole)
        });
        _shown.IsChecked = true;
        Refresh();
    }

    private void Refresh()
    {
        foreach (var item in _list.Items.OfType<ListBoxItem>().Where(item => item.Tag is CabScreen))
            Label(item);
        ShowDetails();
    }

    private static void Change(Entry entry, ScreenWindow window)
    {
        if (entry.Window == window)
            return;
        entry.Window = window;
        entry.Line = null;
    }

    private Border Card(Entry entry, int number)
    {
        var rows = new StackPanel { Spacing = 8 };

        var remove = ActionButton("CabScreensRemove", "Flat", () => { _entries.Remove(entry); Refresh(); });
        var head = new DockPanel();
        DockPanel.SetDock(remove, Dock.Right);
        head.Children.Add(remove);
        head.Children.Add(new TextBlock
        {
            Text = string.Format(App.Loc["CabScreensWindow"], number),
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        rows.Children.Add(head);

        rows.Children.Add(Row("CabScreensWhere", MonitorList(entry)));
        if (entry.Window.IsFree)
            rows.Children.Add(Row("CabScreensSize", SizeBoxes(entry)));
        else if (entry.Window.Monitor == _gameMonitor)
            rows.Children.Add(Text(App.Loc["CabScreensCoversGame"], Warning));
        else if (_monitors.All(m => m.Id != entry.Window.Monitor))
            rows.Children.Add(Text(App.Loc["CabScreensNoMonitor"], Warning));
        AddPart(rows, entry);

        return new Border
        {
            BorderBrush = new SolidColorBrush(Color.Parse("#3A424A")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(12),
            Child = rows
        };
    }

    private ComboBox MonitorList(Entry entry)
    {
        var list = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        list.Items.Add(new ComboBoxItem { Tag = ScreenWindow.FreeWindow, Content = App.Loc["CabScreensFree"] });
        for (int i = 0; i < _monitors.Count; i++)
        {
            var m = _monitors[i];
            string text = $"{i + 1}. {m.Name} – {m.Width}×{m.Height}";
            list.Items.Add(new ComboBoxItem
            {
                Tag = m.Id,
                Content = m.Id == _gameMonitor ? $"{text} ({App.Loc["CabScreensGameHere"]})" : text
            });
        }
        if (Item(list, entry.Window.Monitor) is null)
            list.Items.Add(new ComboBoxItem { Tag = entry.Window.Monitor, Content = entry.Window.Monitor });
        list.SelectedItem = Item(list, entry.Window.Monitor);

        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not ComboBoxItem { Tag: string monitor } || monitor == entry.Window.Monitor)
                return;
            var (width, height) = _monitors.FirstOrDefault(m => m.Id == monitor) is { } m ? (m.Width, m.Height) : (800, 600);
            Change(entry, entry.Window with { Monitor = monitor, Width = width, Height = height });
            // The rows below depend on it; the list is on its way through its own change.
            Dispatcher.UIThread.Post(ShowDetails);
        };
        return list;
    }

    private static ComboBoxItem? Item(ComboBox list, string tag) =>
        list.Items.OfType<ComboBoxItem>().FirstOrDefault(item => item.Tag as string == tag);

    private static StackPanel SizeBoxes(Entry entry)
    {
        var width = NumberBox("CabScreensWidth", entry.Window.Width, 100, 16384);
        var height = NumberBox("CabScreensHeight", entry.Window.Height, 100, 16384);
        width.ValueChanged += (_, _) => Change(entry, entry.Window with { Width = (int)(width.Value ?? entry.Window.Width) });
        height.ValueChanged += (_, _) => Change(entry, entry.Window with { Height = (int)(height.Value ?? entry.Window.Height) });
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { width, new TextBlock { Text = "×", VerticalAlignment = VerticalAlignment.Center }, height }
        };
    }

    /// <summary>The list of the parts, and for one of one's own the board to draw it on and its numbers.</summary>
    private static void AddPart(StackPanel rows, Entry entry)
    {
        var list = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var (text, _) in Parts)
            list.Items.Add(new ComboBoxItem { Content = App.Loc[text] });
        list.Items.Add(new ComboBoxItem { Content = App.Loc["CabScreensOwnPart"] });
        int known = Array.FindIndex(Parts, part => part.Part.IsNear(entry.Window.Part));
        if (known < 0)
            entry.OwnPart = true;
        list.SelectedIndex = entry.OwnPart ? Parts.Length : known;
        rows.Children.Add(Row("CabScreensWhat", list));

        var own = OwnPart(entry, out var refresh);
        own.IsVisible = entry.OwnPart;
        rows.Children.Add(own);
        list.SelectionChanged += (_, _) =>
        {
            entry.OwnPart = list.SelectedIndex == Parts.Length;
            own.IsVisible = entry.OwnPart;
            if (!entry.OwnPart && list.SelectedIndex >= 0)
                Change(entry, entry.Window with { Part = Parts[list.SelectedIndex].Part });
            refresh();
        };
    }

    private static StackPanel OwnPart(Entry entry, out Action refresh)
    {
        var board = new ScreenPartBoard { Width = 320, Height = 240, Cursor = new Cursor(StandardCursorType.Cross) };
        var left = NumberBox("CabScreensLeft", 0, 0, 99);
        var top = NumberBox("CabScreensTop", 0, 0, 99);
        var width = NumberBox("CabScreensWidth", 100, 1, 100);
        var height = NumberBox("CabScreensHeight", 100, 1, 100);

        bool showing = false;
        void Show()
        {
            showing = true;
            var part = entry.Window.Part;
            board.Part = part;
            left.Value = Percent(part.Left);
            top.Value = Percent(part.Top);
            width.Value = Percent(part.Width);
            height.Value = Percent(part.Height);
            showing = false;
        }

        void Take()
        {
            if (showing)
                return;
            Change(entry, entry.Window with
            {
                Part = new ScreenPart(Share(left), Share(top), Share(width), Share(height)).Inside()
            });
            board.Part = entry.Window.Part;
        }

        board.PartDragged += part =>
        {
            Change(entry, entry.Window with { Part = part });
            Show();
        };
        foreach (var box in new[] { left, top, width, height })
            box.ValueChanged += (_, _) => Take();
        Show();
        refresh = Show;

        var numbers = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,10,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto") };
        int row = 0;
        foreach (var (text, box) in new[] { ("CabScreensLeft", left), ("CabScreensTop", top), ("CabScreensWidth", width), ("CabScreensHeight", height) })
        {
            var label = new TextBlock { Text = App.Loc[text] + " %", VerticalAlignment = VerticalAlignment.Center };
            box.Margin = new Thickness(0, 0, 0, 6);
            Grid.SetRow(label, row);
            Grid.SetRow(box, row++);
            Grid.SetColumn(box, 2);
            numbers.Children.Add(label);
            numbers.Children.Add(box);
        }

        return new StackPanel
        {
            Spacing = 6,
            Children =
            {
                Text(App.Loc["CabScreensDraw"], Dim),
                new WrapPanel { ItemSpacing = 14, LineSpacing = 10, Children = { board, numbers } }
            }
        };
    }

    private static decimal Percent(double share) => Math.Round((decimal)share * 100, 1);

    private static double Share(NumericUpDown box) => (double)(box.Value ?? box.Minimum) / 100;

    // ── Which monitor is which ─────────────────────────────────────────────

    /// <summary>Shows on each monitor its number on the list, for a moment.</summary>
    private void Identify()
    {
        var shown = new List<Window>();
        for (int i = 0; i < _monitors.Count; i++)
        {
            if (PlaceOf(_monitors[i].Id) is not { } place)
                continue;
            var window = new Window
            {
                WindowDecorations = WindowDecorations.None,
                CanResize = false,
                ShowInTaskbar = false,
                ShowActivated = false,
                Topmost = true,
                Width = 220,
                Height = 220,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Position = new PixelPoint(place.X + 60, place.Y + 60),
                Background = new SolidColorBrush(Color.Parse("#177F00")),
                Content = new TextBlock
                {
                    Text = (i + 1).ToString(CultureInfo.InvariantCulture),
                    FontSize = 130,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            window.Show();
            shown.Add(window);
        }
        DispatcherTimer.RunOnce(() => shown.ForEach(window => window.Close()), TimeSpan.FromSeconds(3));
    }

    /// <summary>Where the monitor starts on the desktop, out of its id ("name:x,y").</summary>
    internal static PixelPoint? PlaceOf(string id)
    {
        var place = id[(id.LastIndexOf(':') + 1)..].Split(',');
        return place.Length == 2 && int.TryParse(place[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) &&
               int.TryParse(place[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y)
            ? new PixelPoint(x, y)
            : null;
    }

    // ── Controls ───────────────────────────────────────────────────────────

    private static TextBlock Text(string text, IBrush? brush = null)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        if (brush is not null)
            block.Foreground = brush;
        return block;
    }

    private static Grid Row(string label, Control control)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("120,*") };
        row.Children.Add(new TextBlock { Text = App.Loc[label], VerticalAlignment = VerticalAlignment.Center });
        if (control is ComboBox)
            AutomationProperties.SetName(control, App.Loc[label]);
        Grid.SetColumn(control, 1);
        row.Children.Add(control);
        return row;
    }

    private static NumericUpDown NumberBox(string label, int value, int minimum, int maximum)
    {
        var box = new NumericUpDown { Minimum = minimum, Maximum = maximum, Increment = 1, FormatString = "0.#", Value = value, MinWidth = 130 };
        AutomationProperties.SetName(box, App.Loc[label]);
        return box;
    }

    private static Button ActionButton(string text, string cssClass, Action onClick)
    {
        var button = new Button { Content = App.Loc[text], MinWidth = 80, Cursor = new Cursor(StandardCursorType.Hand) };
        button.Classes.Add(cssClass);
        button.Click += (_, _) => onClick();
        return button;
    }
}
