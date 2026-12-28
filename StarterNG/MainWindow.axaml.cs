using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using StarterNG.Classes;
using StarterNG.Controls;
using StarterNG.Infrastructure;
using StarterNG.Views;
using StarterNG.Application;
using StarterNG.Application.Abstractions;
using StarterNG.Domain;
using StarterNG.Domain.Settings;

namespace StarterNG;

public partial class MainWindow : Window
{

    private const int TitleBarHeight = 32;

    /// <summary>Under gamescope only, which draws the window no close button.</summary>
    private readonly Button? _exit;

    // The smallest window the pages are laid out for, as MainWindow.axaml sets it.
    private const double DesignMinWidth = 1010;
    private const double DesignMinHeight = 666;

    // The system frame, which a window's size does not count: at most 15 by 8 on Windows.
    private const double FrameAllowance = 16;

    // A start is over at once: a double click or a held key arrives after it.
    private static readonly TimeSpan StartCooldown = TimeSpan.FromSeconds(3);

    private DateTime _openedUtc = DateTime.UtcNow;
    private DateTime _startedUtc = DateTime.MinValue;
    private bool _starting;
    // Scenery files: looked at when they change, on coming back to the window or from the
    // simulator, and now and then anyway.
    private readonly FolderLooks _sceneryLooks;

    public MainWindow()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        InitializeComponent();
        // The top bar lets the version go first when it runs short of room, which at the usual widths it does;
        // the title has room for it at any width.
        Title = $"{Title} {AppInfo.Version}";

        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = TitleBarHeight;

        FitToScreen();
        // Gamescope does not maximize a window: it would stretch the first size over the screen.
        if (GamescopeWindows.Active)
        {
            GamescopeWindows.FillScreen(this);
            _exit = GamescopeWindows.ExitButton(this, App.Loc["ExitStarter"]);
            TopBarRight.Children.Add(_exit);
        }
        // Ahead of the layout a new size starts: changed during it, the bar keeps the old width.
        Resized += (_, e) => FitTopBar(e.ClientSize.Width);
        Opened += (_, _) => FitTopBar(ClientSize.Width);
        PageScroll.SizeChanged += (_, _) => KeepPagesUsable();

        if (AppServices.Current.Settings.WindowMaximized || wantsMaximized())
            WindowState = WindowState.Maximized;

        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty && WindowState != WindowState.Minimized)
                AppServices.Current.Settings.WindowMaximized = WindowState == WindowState.Maximized;
        };

        if (OperatingSystem.IsWindows())
            TopBar.Padding = new Thickness(0, TitleBarHeight, 0, 0);

        PopulateLangCombo();
        App.Loc.LanguageChanged += OnLanguageChanged;

        startButton.AddHandler(PointerReleasedEvent, StartButton_OnRightClick,
                               RoutingStrategies.Tunnel);


        SettingsView.ThumbnailSizeChanged += () =>
        {
            DepotView.RefreshConsistView();
            ScenariosView.RefreshConsistView();
        };

        ScenariosView.RandomizeTexturesRequested += async scenery =>
        {
            await DepotView.RandomizeSceneryTrainsetsAsync(scenery);
            ScenariosView.RefreshConsistView();
        };

        NavSettings.AddHandler(PointerReleasedEvent, NavSettings_OnRightClick,
                               RoutingStrategies.Tunnel);

        ApplyInitialNav();

        // Tunnelling: the shortcuts are checked before any view sees the key, which is
        // why OnShortcutKey has to be careful about text entry and key capture.
        AddHandler(KeyDownEvent, OnShortcutKey, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnTabWithNothingFocused, RoutingStrategies.Tunnel);

        AppServices.Current.State.Changed += UpdateStartButton;
        Views.Settings.AdvancedModeChanged += UpdateStartButton;
        // Settings an older starter left are brought into the standard mode, once.
        SettingsView.MoveToStandardOnce();
        Opened += (_, _) =>
        {

            _openedUtc = DateTime.UtcNow;
            UpdateStartButton();
            FollowLastRun();
            ArchiveCrashReportsInBackground();
            AppServices.Current.FetchGpuPolicyInBackground();
        };
        Activated += (_, _) =>
        {
            CheckExternalSettings();
            // Back from a build or a download: a new simulator is on the list already.
            if (SettingsView.IsVisible)
                SettingsView.RefreshExecutables();
        };
        // After the handlers above: back at the window, the settings are checked first.
        _sceneryLooks = new FolderLooks(this, () => AppServices.Current.Paths.Scenery, LookAtSceneryFilesAsync);
    }

    /// <summary>
    /// Scenery files changed outside the starter are picked up without a reload. Not
    /// with the simulator running: it is left in peace, and what it changes comes in after it.
    /// Run through <see cref="_sceneryLooks"/>, one look at a time.
    /// </summary>
    private async Task LookAtSceneryFilesAsync()
    {
        if (AppServices.Current.State.SimulatorRunning || !IsVisible || WindowState == WindowState.Minimized)
            return;

        try
        {
            var services = AppServices.Current;
            var held = services.Library.Sceneries.ToList();
            var changes = await Task.Run(() => services.SceneryFiles.Look(held));
            if (changes.Count == 0)
                return;

            await ScenariosView.FollowSceneryFilesAsync(changes, mayAsk: IsActive);
            DepotView.FollowSceneryFiles();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Following the scenery files", ex);
        }
    }

    /// <summary>
    /// Holds the window to what the screen shows of it, so a small or heavily scaled
    /// one (1366x768, or 1080p at 150%) keeps Start above the taskbar. The system lets
    /// a window open larger than its screen, and centring one then puts its top off it.
    /// </summary>
    private void FitToScreen()
    {
        if ((Screens.ScreenFromPoint(Position) ?? Screens.Primary) is not { } screen)
            return;

        double width = screen.WorkingArea.Width / screen.Scaling - FrameAllowance;
        double height = screen.WorkingArea.Height / screen.Scaling - FrameAllowance;
        MinWidth = Math.Min(MinWidth, width);
        MinHeight = Math.Min(MinHeight, height);
        Width = Math.Min(Width, width);
        Height = Math.Min(Height, height);
    }

    /// <summary>
    /// Below the size the pages are laid out for they keep it and scroll, rather than
    /// squeeze their controls over each other. Start is outside this and stays in view.
    /// </summary>
    private void KeepPagesUsable()
    {
        double floorWidth = DesignMinWidth - (ClientSize.Width - PageScroll.Bounds.Width);
        double floorHeight = DesignMinHeight - (ClientSize.Height - PageScroll.Bounds.Height);
        bool narrow = PageScroll.Bounds.Width < floorWidth;
        bool low = PageScroll.Bounds.Height < floorHeight;

        PageHost.Width = narrow ? floorWidth : double.NaN;
        PageHost.Height = low ? floorHeight : double.NaN;
        PageScroll.HorizontalScrollBarVisibility = narrow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        PageScroll.VerticalScrollBarVisibility = low ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
    }

    // The version is in the About window too, and the logo is one more link. What fits goes
    // by what is there: the version's length depends on the build, the rest on the language.
    private void FitTopBar(double width)
    {
        static double Needed(Control control)
        {
            control.Measure(Size.Infinity);
            return control.DesiredSize.Width;
        }

        VersionPanel.IsVisible = true;
        LogoLink.IsVisible = true;
        double room = width - Needed(TopBarLeft);
        if (Needed(TopBarRight) > room)
            VersionPanel.IsVisible = false;
        if (Needed(TopBarRight) > room)
            LogoLink.IsVisible = false;
    }

    private void FitTopBarAfterLayout() =>
        Dispatcher.UIThread.Post(() => FitTopBar(ClientSize.Width), DispatcherPriority.Loaded);

    private void TitleBar_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // A combo box opens on the release and leaves the press to pass on; a window
        // move started here would swallow that release.
        if (e.Source is Visual source && source.FindAncestorOfType<ComboBox>(includeSelf: true) is not null)
            return;

        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void NavSettings_OnRightClick(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Right)
            return;

        OpenLogAndTools();
        e.Handled = true;
    }

    public void OpenLogAndTools()
    {
        var win = new Views.LogAndToolsWindow();
        win.ToolRequested += async tool =>
        {
            switch (tool)
            {
                case "category": DepotView.ToolAddAllCategory(); break;
                case "mmd": DepotView.ToolAddUniqueMmd(); break;
                case "removeall": await DepotView.ToolRemoveAllTrainsAsync(); break;
            }
            ScenariosView.RefreshConsistView();
        };
        win.ShowDialog(this);
    }

    private void OnTabWithNothingFocused(object? sender, KeyEventArgs e)
    {
        if (FocusManager is not { } focus)
            return;

        var next = KeyboardFocus.TabFromNowhere(e.Key, e.KeyModifiers, focus.GetFocusedElement(), this,
                                                focus.FindFirstFocusableElement, focus.FindLastFocusableElement);
        if (next is not null && next.Focus(NavigationMethod.Tab))
            e.Handled = true;
    }

    private void OnShortcutKey(object? sender, KeyEventArgs e)
    {
        // A cab-control binding in Settings is waiting for this very keypress.
        if (SettingsView?.IsCapturingKey == true)
            return;

        var mods = e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt);
        if (Shortcuts.Match(e.Key, mods) is not { } id)
            return;

        // Bare keys belong to whatever is being typed into, and so do undo, redo and
        // Ctrl+Delete, which there takes a word and not the whole consist; other
        // Ctrl/Alt combinations do not collide with text entry, so those stay live
        // everywhere.
        if ((mods == KeyModifiers.None || id is Shortcuts.Undo or Shortcuts.Redo or Shortcuts.ClearConsist) &&
            IsTextEntryFocused())
            return;

        switch (id)
        {
            case Shortcuts.Start:
                _ = LaunchAsync(saveSettings: true, freeFly: false);
                break;

            case Shortcuts.PageScenarios: NavScenarios.IsChecked = true; break;
            case Shortcuts.PageDepot: NavDepot.IsChecked = true; break;
            case Shortcuts.PageSettings: NavSettings.IsChecked = true; break;

            case Shortcuts.ShowHelp:
                Views.ShortcutsWindow.Create().ShowDialog(this);
                break;

            default:
                if (!DepotView.IsVisible)
                    return;
                switch (id)
                {
                    case Shortcuts.FocusSearch: DepotView.KeyFocusSearch(); break;
                    case Shortcuts.AddVehicle: DepotView.KeyAddVehicle(); break;
                    case Shortcuts.RemoveVehicle: DepotView.KeyRemoveVehicle(); break;
                    case Shortcuts.ClearConsist: DepotView.KeyClearConsist(); break;
                    case Shortcuts.SetNumber: DepotView.KeySetWagonNumber(); break;
                    case Shortcuts.Undo: DepotView.Undo(); break;
                    case Shortcuts.Redo: DepotView.Redo(); break;
                    case Shortcuts.SaveToScenery: DepotView.KeySaveToScenery(); break;
                    default: return;
                }
                break;
        }

        e.Handled = true;
    }

    /// <summary>
    /// Anything that swallows plain typing: text boxes, but also the editable inner box
    /// of a NumericUpDown or AutoCompleteBox.
    /// </summary>
    private bool IsTextEntryFocused() =>
        FocusManager?.GetFocusedElement() is Visual focused
        && (focused is TextBox || focused.FindAncestorOfType<TextBox>() != null);

    private void Nav_OnCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { IsChecked: true } rb)
            return;

        if (ScenariosView is null || DepotView is null || SettingsView is null)
            return;

        ShowPage(rb.Tag as string);
    }

    private void ShowPage(string? page)
    {
        page ??= "scenarios";
        ScenariosView.IsVisible = page == "scenarios";
        DepotView.IsVisible = page == "depot";
        SettingsView.IsVisible = page == "settings";
        PageScroll.Offset = default;
    }

    private void ApplyInitialNav()
    {
        foreach (var rb in new[] { NavScenarios, NavDepot, NavSettings })
            if (rb.IsChecked == true)
            {
                ShowPage(rb.Tag as string);
                return;
            }
        ShowPage("scenarios");
    }

    private void PopulateLangCombo()
    {
        LangCombo.Items.Clear();
        foreach (var lang in App.Loc.Languages())
            LangCombo.Items.Add(new ComboBoxItem { Content = lang.Name, Tag = lang.Code });
        if (LangCombo.ItemCount == 0)
            LangCombo.Items.Add(new ComboBoxItem { Content = "English", Tag = "en" });

        SelectActiveLanguage();
    }

    private void SelectActiveLanguage()
    {
        var item = LangCombo.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(it => string.Equals(it.Tag as string, App.Loc.CurrentLangCode,
                                                StringComparison.OrdinalIgnoreCase))
            ?? LangCombo.Items.OfType<ComboBoxItem>().FirstOrDefault();

        if (item != null && !ReferenceEquals(LangCombo.SelectedItem, item))
            LangCombo.SelectedItem = item;
    }

    private void LangCombo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if ((LangCombo.SelectedItem as ComboBoxItem)?.Tag is string code)
            App.ChangeLanguage(code);
    }

    private void OnLanguageChanged()
    {
        SelectActiveLanguage();
        if (_exit is not null)
            GamescopeWindows.Relabel(_exit, App.Loc["ExitStarter"]);
        ScenariosView?.RebuildAfterLanguageChange();
        DepotView?.RebuildAfterLanguageChange();
        UpdateStartButton();
        FitTopBarAfterLayout();

        // A page not on the screen keeps what it measured: back in view, a tab strip
        // in a fixed column went on clipping its new headers at the old words' widths.
        foreach (var control in PageHost.GetVisualDescendants().OfType<Layoutable>())
            control.InvalidateMeasure();
    }

    private void HelpButton_OnClick(object? sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();

        menu.AddItem(App.Loc["ShortcutsTitle"], () => Views.ShortcutsWindow.Create().ShowDialog(this),
                     gesture: new KeyGesture(Key.F1));
        menu.Items.Add(new Separator());

        menu.AddItem(App.Loc["HelpWiki"], () => OpenPathOrUrl("https://wiki.eu07.pl/"));

        string readme = string.Equals(App.Loc.CurrentLangCode, "pl", StringComparison.OrdinalIgnoreCase)
            ? "readme.html" : "en-readme.html";
        if (File.Exists(readme) || File.Exists(Path.Combine(Directory.GetCurrentDirectory(), readme)))
            menu.AddItem(App.Loc["HelpReadme"], () => OpenPathOrUrl(readme));

        string regs = Path.Combine(Directory.GetCurrentDirectory(), "przepisy_kolejowe");
        if (Directory.Exists(regs))
        {
            menu.Items.Add(new Separator());
            foreach (string pdf in Directory.GetFiles(regs, "*.pdf").OrderBy(Path.GetFileName))
            {
                string file = pdf;
                menu.AddItem(Path.GetFileName(file), () => OpenPathOrUrl(file));
            }
        }

        menu.Items.Add(new Separator());
        menu.AddItem(App.Loc["LogAndTools"], OpenLogAndTools);

        // "About" belongs with the other informational entries, not next to the
        // Save/Reset buttons of the settings panel where it used to sit.
        menu.Items.Add(new Separator());
        var about = new MenuItem { Header = App.Loc["About"] };
        about.Click += (_, _) => Views.AboutWindow.Create().ShowDialog(this);
        menu.Items.Add(about);

        menu.Open(HelpButton);
    }

    private bool wantsMaximized()
    {
        // make sure the window fills the whole screen on gamescope sessions
        if (GamescopeWindows.Active)
            return true;

        // catch being launched via Steam Big Picture mode as well
        if (Environment.GetEnvironmentVariable("SteamGamepadUI") == "1")
            return true;

        return false;
    }

    private void linkClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button btn)
            return;

        if (btn.Tag is not string url || string.IsNullOrWhiteSpace(url))
            return;

        OpenPathOrUrl(url);
    }

    private static void OpenPathOrUrl(string pathOrUrl)
    {
        try
        {
            string target = pathOrUrl;
            if (!pathOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                target = Path.GetFullPath(pathOrUrl);
                if (!File.Exists(target) && !Directory.Exists(target))
                {
                    Diagnostics.ReportOnUiThread(string.Format(App.Loc["FaultFileNotFound"], target));
                    return;
                }
            }
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Diagnostics.Log($"Open {pathOrUrl}", ex);
        }
    }

    private void openLastLogClick(object? sender, RoutedEventArgs e) =>
        Diagnostics.OpenOrReport(Path.GetFullPath("log.txt"));

    private void openHaslerTapesClick(object? sender, RoutedEventArgs e)
    {
        var window = new Views.Tapes.HaslerTapeWindow();
        window.LogEnabled += SettingsView.SyncLogs;
        window.Show(this);
    }

    private void UpdateStartButton()
    {
        if (startButton is null) return;

        var scenery = AppServices.Current.State.CurrentScenery;
        var trainset = AppServices.Current.State.CurrentTrainset;
        startEditorButton.Content = App.Loc[scenery is null ? "StartEditorWizard" : "StartEditorShort"];
        ToolTip.SetTip(startEditorButton, App.Loc[scenery is null ? "StartEditorWizardTip" : "StartEditor"]);
        startEditorMoreButton.IsVisible = scenery is not null;

        if (scenery is null)
        {
            startButton.Content = App.Loc["StartNoScenery"];
            startButton.IsEnabled = false;
            return;
        }
        if (trainset is null)
        {
            // Nothing to drive in this scenery - none listed, or none the filters
            // show: the free camera is what a start gives.
            startButton.Content = App.Loc["StartFreeFly"];
            ToolTip.SetTip(startButton, null);
            startButton.IsEnabled = true;
            return;
        }

        // The standard mode edits every consist but starts only in one the player drives.
        if (!TrainsetDisplay.StartableIn(trainset, AppServices.Current.Settings))
        {
            startButton.Content = App.Loc[trainset.Decor ? "StartDecor" : "StartAi"];
            ToolTip.SetTip(startButton, null);
            startButton.IsEnabled = false;
            return;
        }

        bool staffed = HasStartableVehicle(trainset);
        startButton.Content = staffed ? App.Loc["Start"] : App.Loc["StartNoStaff"];
        ToolTip.SetTip(startButton, staffed ? null : App.Loc["StartNoStaffConfirm"]);
        startButton.IsEnabled = true;
    }

    private static bool HasStartableVehicle(Trainset trainset) =>
        StartSimulation.HasCrewToStart(trainset, AppServices.Current.State.StartingVehicleName);

    private Task<bool> ShowExeProblem(ExeProblem problem, string exe) =>
        MessageBox.Show(this, $"{exe}\n\n{App.Loc[ExeProblemText.Key(problem)]}",
            App.Loc["ExeLaunchFailed"], MessageBoxButtons.Ok);

    /// <summary>Says that Windows blocked the simulator, and offers what Microsoft tells of turning that off.</summary>
    private async Task ShowAppControlBlockAsync(string executable, string? detail)
    {
        string blocked = string.IsNullOrEmpty(detail) ? executable : $"{executable}\n{detail}";
        if (await MessageBox.Show(this, $"{blocked}\n\n{App.Loc["AppControlBlocked"]}", App.Loc["ExeLaunchFailed"],
                                  MessageBoxButtons.YesNo, App.Loc["AppControlGuide"], App.Loc["Cancel"]))
            AppServices.Current.Processes.OpenInShell(AppControl.Guide);
    }

    private const string SimulatorBuildGuide = "https://github.com/MaSzyna-EU07/maszyna#getting-started";

    /// <summary>
    /// Tells a user whose processor lacks AVX2 that the simulator that would start will
    /// not run. With a build without AVX2 in the folder, chosen away from by hand, the
    /// notice offers to go back to the automatic choice, which takes it; with none, it
    /// says what such a build is called and where the instructions for one's own are.
    /// </summary>
    public async Task ShowCpuNoticeAsync(string executable)
    {
        var services = AppServices.Current;
        if (services.Executables.NewestNoAvx2() is { } noAvx2)
        {
            var (useIt, quiet) = await MessageBox.ShowNotice(
                this, string.Format(App.Loc["CpuNoAvx2Chosen"], Path.GetFileName(executable), noAvx2),
                App.Loc["CpuNoAvx2Title"], App.Loc["CpuNoAvx2UseIt"], App.Loc["DontShowAgain"]);
            if (useIt)
            {
                services.Settings.SelectExeAutomatically = true;
                services.SettingsStore.Save();
                SettingsView.ReloadFromSettings();
                UpdateStartButton();
            }
            if (quiet)
            {
                services.Settings.CpuNotice = false;
                services.SettingsStore.Save();
            }
            return;
        }

        var (open, silence) = await MessageBox.ShowNotice(
            this, string.Format(App.Loc["CpuNoAvx2"], SimulatorBuildGuide), App.Loc["CpuNoAvx2Title"],
            App.Loc["CpuNoAvx2Open"], App.Loc["DontShowAgain"]);

        if (open)
            OpenPathOrUrl(SimulatorBuildGuide);
        if (silence)
        {
            AppServices.Current.Settings.CpuNotice = false;
            AppServices.Current.SettingsStore.Save();
        }
    }

    /// <summary>
    /// Asks for the simulator when the installation holds none, and keeps the pick
    /// straight away, so the question is not back on the next start.
    /// </summary>
    public async Task OfferExecutablePickAsync()
    {
        var services = AppServices.Current;
        string paragraph = Environment.NewLine + Environment.NewLine;
        string message = string.Format(App.Loc["FaultNoExe"], services.Executables.CanonicalName, services.Paths.Root) +
                         paragraph + App.Loc["FaultNoExePick"];
        if (!services.Environment.IsWindows)
            message += paragraph + App.Loc["FaultNoExeWine"];

        if (!await MessageBox.Show(this, message, App.Loc["FaultNoExeTitle"], MessageBoxButtons.YesNo,
                                   App.Loc["FaultNoExePickNow"], App.Loc["NotNow"]))
            return;

        NavSettings.IsChecked = true;
        if (await SettingsView.BrowseForExecutableAsync())
            SettingsView.Save();
    }

    private async void StartButton_OnClick(object? sender, RoutedEventArgs e) =>
        await LaunchAsync(saveSettings: true, freeFly: false);

    private void StartButton_OnRightClick(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Right)
            return;

        OpenStartMenu(startButton);
    }

    private void StartMoreButton_OnClick(object? sender, RoutedEventArgs e) => OpenStartMenu(startMoreButton);

    private async void StartEditorButton_OnClick(object? sender, RoutedEventArgs e) => await LaunchEditorAsync();

    private void StartEditorMoreButton_OnClick(object? sender, RoutedEventArgs e)
    {
        var create = new MenuItem { Header = App.Loc["StartEditorWizard"] };
        create.Click += async (_, _) => await StartGuardedAsync(start => start.ExecuteNewSceneryEditor());
        var menu = new ContextMenu();
        menu.Items.Add(create);
        menu.Open(startEditorMoreButton);
    }

    private void OpenStartMenu(Control anchor)
    {
        var menu = new ContextMenu();

        // Both need a consist to start in, as the start button itself does.
        menu.AddItem(App.Loc["StartWithoutSaving"], async () => await LaunchAsync(saveSettings: false, freeFly: false),
                     startButton.IsEnabled);
        menu.AddItem(App.Loc["StartFreeFly"], async () => await LaunchAsync(saveSettings: true, freeFly: true),
                     startButton.IsEnabled);

        menu.Open(anchor);
    }

    /// <summary>
    /// Runs the start use case and turns whatever it reports into something the
    /// user sees. Everything that is not a dialog lives in <see cref="StartSimulation"/>.
    /// </summary>
    private async Task LaunchAsync(bool saveSettings, bool freeFly)
    {
        // A second press while the first is still on its way, or right after it,
        // would start a second simulator.
        if (_starting || DateTime.UtcNow - _startedUtc < StartCooldown)
            return;
        // A shortcut starts the same way the button does, and only where the button may.
        if (!freeFly && !startButton.IsEnabled)
            return;

        _starting = true;
        try
        {
            var scenery = AppServices.Current.State.CurrentScenery;
            var trainset = AppServices.Current.State.CurrentTrainset;
            if (scenery is null)
                return;
            freeFly |= trainset is null;

            if (!freeFly && trainset != null && !HasStartableVehicle(trainset) &&
                !await MessageBox.Show(this, App.Loc["StartNoStaffConfirm"],
                                       App.Loc["StartNoStaffTitle"], MessageBoxButtons.YesNo))
                return;

            // edits on the settings page not saved: saved, or let go - kept, the starter would write them when it
            // closes, perhaps while the simulator reads the file
            if (saveSettings && SettingsView.HasUnsavedChanges)
            {
                var save = await MessageBox.Choose(this, App.Loc["StartUnsavedMessage"], App.Loc["UnsavedChanges"],
                                                   App.Loc["StartUnsavedSave"], App.Loc["StartUnsavedWithout"]);
                if (save is null)
                    return;
                if (save == false)
                    SettingsView.DiscardEdits();
                else
                {
                    SettingsView.Save();
                    // eu07.ini or the keys' file not written: still there to be saved
                    if (SettingsView.HasUnsavedChanges)
                    {
                        await MessageBox.Show(this, App.Loc["SettingsNotSaved"], App.Loc["UnsavedChanges"],
                                              MessageBoxButtons.Ok);
                        return;
                    }
                }
            }

            LoadingScreen.Prepare(trainset?.Logo, Path.GetFileNameWithoutExtension(scenery.Path));

            await StartGuardedAsync(start => start.Execute(freeFly, saveSettings));
        }
        finally
        {
            _starting = false;
        }
    }

    /// <summary>
    /// The scenery editor on the selected scenery; with none selected, the
    /// simulator's wizard makes a new one.
    /// </summary>
    private Task LaunchEditorAsync() => StartGuardedAsync(start => start.ExecuteEditor());

    /// <summary>
    /// Every start of the simulator: the safe mode offered after a start that crashed, then the start,
    /// which counts the failure only once the simulator was started (<see cref="GuardedStart"/>).
    /// </summary>
    private async Task StartGuardedAsync(Func<StartSimulation, SimulationStartResult> start)
    {
        if (await OfferSafeModeAsync() is not { } answer)
            return;
        var guarded = AppServices.Current.GuardedStart;
        await FollowStartAsync(() => guarded.Run(answer.Offer, answer.Plan, start));
    }

    /// <summary>Reports a start that failed, or steps aside for the simulator that started.</summary>
    /// <param name="start">The start, run again once what stopped it is put right.</param>
    private async Task FollowStartAsync(Func<SimulationStartResult> start)
    {
        var result = start();
        switch (result.Outcome)
        {
            case SimulationStartOutcome.NothingSelected:
                return;

            case SimulationStartOutcome.ExportFailed:
                await Diagnostics.ReportAsync(
                    $"{result.ExecutablePath}{Environment.NewLine}{Environment.NewLine}{result.Detail}",
                    App.Loc["FaultTitle"]);
                return;

            case SimulationStartOutcome.ExecutableProblem:
                await ShowExeProblem(result.Problem, result.ExecutablePath);
                return;

            case SimulationStartOutcome.BlockedByAppControl:
                await ShowAppControlBlockAsync(result.ExecutablePath, result.Detail);
                return;

            case SimulationStartOutcome.LaunchFailed:
                await MessageBox.Show(this, $"{result.ExecutablePath}\n\n{result.Detail}",
                                      App.Loc["ExeLaunchFailed"], MessageBoxButtons.Ok);
                return;
        }

        _startedUtc = DateTime.UtcNow;

        if (AppServices.Current.Settings.AutoCloseStarter)
        {
            Close();
            return;
        }

        // The starter sits idle while the simulator runs; give the memory back.
        GC.Collect();
        GC.WaitForPendingFinalizers();

        WatchSimulator(result.Process, result.ExecutablePath);
    }

    /// <summary>
    /// After a start that never got to its first frame (the simulator's start marker left behind),
    /// the safe mode for this start: the other renderer and low settings, at a second failure in a
    /// row the least settings and the shaders made anew. The offer and the plan chosen (null for the
    /// player's own settings), both null without an offer; null when the player goes back instead.
    /// </summary>
    private async Task<(SafeModeOffer? Offer, SafeModePlan? Plan)?> OfferSafeModeAsync()
    {
        if (AppServices.Current.GuardedStart.Offer() is not { } offer)
            return (null, null);

        var plan = SafeModePlan.For(offer);
        var message = new StringBuilder();
        message.AppendLine(string.Format(App.Loc["SafeModeFailed"], offer.Failures, offer.Last.Phase))
               .AppendLine()
               .AppendLine(string.Format(App.Loc[plan.LeastSettings ? "SafeModeLeast" : "SafeModeLow"],
                                         SafeMode.IsVulkan(plan.Renderer) ? "Vulkan" : "OpenGL"));
        if (plan.RebuildShaderCache)
            message.AppendLine(App.Loc["SafeModeShaders"]);
        message.AppendLine().Append(App.Loc["SafeModeOwnSettings"]);
        if (offer.Last.ShortId.Length > 0)
            message.AppendLine().AppendLine().Append(string.Format(App.Loc["SafeModeCrashId"], offer.Last.ShortId));
        if (offer.Level >= 3)
            message.AppendLine().AppendLine().Append(App.Loc["SafeModeReport"]);

        var choice = await MessageBox.Choose(this, message.ToString(), App.Loc["SafeModeTitle"],
                                             App.Loc["SafeModeStart"], App.Loc["SafeModeNormal"]);
        // back: the marker and the count stay, the same offer comes at the next start
        if (choice is null)
            return null;
        return (offer, choice == true ? plan : null);
    }

    /// <summary>
    /// Brings the starter back when the simulator exits. Adopts an already
    /// running simulator when we did not start it ourselves.
    /// </summary>
    private void WatchSimulator(IProcessHandle? simulator, string executable)
    {
        var started = DateTime.UtcNow;
        simulator ??= AppServices.Current.Processes.FindRunning(
            Path.GetFileNameWithoutExtension(AppServices.Current.SettingsStore.ResolveExecutable()));

        if (simulator is null)
        {
            Dispatcher.UIThread.Post(RestoreFromSimulator);
            return;
        }

        AppServices.Current.State.SimulatorRunning = true;
        _ = simulator.WaitForExitAsync().ContinueWith(_ => Dispatcher.UIThread.Post(() =>
        {
            AppServices.Current.State.SimulatorRunning = false;
            FollowLastRun();
            RestoreFromSimulator();
            ReportIfCrashed(simulator, executable, started);
            // What the simulator or its editor wrote while it ran comes in now.
            _ = _sceneryLooks.LookAsync();
        }), TaskScheduler.Default);
    }

    /// <summary>
    /// The player's vehicles in the last run, read from its log off the UI thread
    /// while nobody waits: the next start has to have them before the log begins anew.
    /// </summary>
    private static void FollowLastRun()
    {
        var settings = AppServices.Current.Settings;
        if (settings.PhysicsLog || settings.BlackBox || settings.PhysicsLogTrains)
            _ = Task.Run(AppServices.Current.Tapes.FollowLastRun);
    }

    /// <summary>
    /// Says why the simulator is gone when it did not end the way a session does:
    /// an error code, or a close so soon after the start that nobody played - a
    /// window that only flashed. Its own words come from the error stream, or from
    /// its log when that stayed silent, and a minidump it left is pointed at.
    /// </summary>
    private async void ReportIfCrashed(IProcessHandle simulator, string executable, DateTime startedUtc)
    {
        if (simulator.ExitCode is not { } code)
            return;

        var runTime = DateTime.UtcNow - startedUtc;

        var exit = new SimulatorExit(code, runTime, simulator.ErrorTail);
        if (!exit.Failed)
            return;

        if (AppControl.BlockedLibrary(code))
        {
            Diagnostics.Log($"{executable}: a library blocked by application control, exit code {exit.DescribeCode()}");
            await ShowAppControlBlockAsync(executable, string.Format(App.Loc["SimExitCode"], exit.DescribeCode()));
            return;
        }

        var words = exit.CleanErrors.Count > 0
            ? exit.CleanErrors
            : AppServices.Current.Aftermath.SimulatorLogTail(12, startedUtc);

        var message = new StringBuilder();
        message.AppendLine(string.Format(App.Loc["SimExitCode"], exit.DescribeCode()));
        if (exit.Quick)
            message.AppendLine(string.Format(App.Loc["SimExitQuick"], runTime.TotalSeconds));
        if (words.Count > 0)
        {
            message.AppendLine().AppendLine(App.Loc["SimExitMessages"]);
            foreach (string line in words)
                message.AppendLine(line);
        }
        message.AppendLine().Append(App.Loc["SimExitSeeLog"]);

        string? dump = AppServices.Current.Aftermath.CrashDumpsSince(startedUtc, executable).FirstOrDefault();
        // the id the report of the crash carries, to give when telling of it (Discord, an issue)
        if (dump is not null && SimulatorAftermath.CrashIdOf(AppServices.Current.Files, dump) is { } crashId)
            message.AppendLine().AppendLine(string.Format(App.Loc["SimExitCrashId"], crashId));
        if (AppServices.Current.LaunchGuard.LeftBehind() is not null)
            message.AppendLine().AppendLine(App.Loc["SimExitSafeModeNext"]);
        // the card or its driver is one the project knows the simulator crashes on
        if (dump is not null && SimulatorAftermath.UnsupportedRuleOf(AppServices.Current.Files, dump) is { } rule)
            message.AppendLine().AppendLine(string.Format(App.Loc["SimExitGpuUnsupported"],
                                                          AppServices.Current.GpuPolicy.NoteOf(rule) ?? rule));
        // the report packed into the archive, the one file to attach; the bare dump when there is no report to pack
        string? package = await ArchiveCrashReportAsync(dump);
        string? shown = package ?? dump;
        if (package is not null)
            message.AppendLine().AppendLine().AppendLine(string.Format(App.Loc["SimExitReport"], package))
                   .Append(App.Loc["SimExitOpenReport"]);
        else if (dump is not null)
            message.AppendLine().AppendLine().AppendLine(string.Format(App.Loc["SimExitDump"], dump))
                   .Append(App.Loc["SimExitOpenDump"]);

        Diagnostics.Log(message.ToString().Replace(Environment.NewLine, " | "));
        bool open = await MessageBox.Show(this, message.ToString(), App.Loc["SimExitTitle"],
                                          shown is null ? MessageBoxButtons.Ok : MessageBoxButtons.YesNo);
        if (open && shown is not null && Path.GetDirectoryName(Path.GetFullPath(shown)) is { } folder)
            AppServices.Current.Processes.OpenInShell(folder);
    }

    // The window is activated again as the question closes, before the answer is in.
    private bool _askingAboutSettings;

    private async void CheckExternalSettings()
    {
        if (_askingAboutSettings || (DateTime.UtcNow - _openedUtc).TotalSeconds < 3)
            return;
        if (!AppServices.Current.SettingsStore.HasChangeOnDiskToAskAbout())
            return;

        _askingAboutSettings = true;
        try
        {
            var result = await MessageBox.Show(
                this,
                App.Loc["SettingsFileChanged"],
                App.Loc["SettingsFileChangedTitle"],
                MessageBoxButtons.YesNo);
            if (result)
            {
                AppServices.Current.SettingsStore.Load();
                SettingsView?.ReloadFromSettings();
            }
            else
                AppServices.Current.SettingsStore.LeaveChangeOnDisk();
        }
        finally
        {
            _askingAboutSettings = false;
        }
    }

    private void RestoreFromSimulator()
    {
        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = wantsMaximized() ? WindowState.Maximized : WindowState.Normal;
    }
}
