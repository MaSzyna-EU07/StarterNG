using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using StarterNG.Classes;
using StarterNG.Controls;
using StarterNG.Domain;
using StarterNG.Application;
using StarterNG.Domain.Sceneries;
using StarterNG.Presentation.Scenarios;
using StarterNG.Infrastructure.Adapters;

namespace StarterNG.Views;

public partial class Scenarios : UserControl
{
    public List<Scenery> Sceneries;

    private readonly VehicleInfo _info = new(AppServices.Current.Library.Vehicles, AppServices.Current.Physics);

    private Scenery? _currentScenery;

    private bool _loadingWeather;

    private bool _todaySeason;

    private bool _loadingFilters;

    public Scenarios()
    {
        InitializeComponent();
        SyncConsistRowHeight();
        Settings.AdvancedModeChanged += OnAdvancedModeChanged;

        Sceneries = AppServices.Current.Library.Sceneries;

        _loadingFilters = true;
        archivalSwitch.IsChecked = !AppServices.Current.Settings.ShowArchivalSceneries;
        _loadingFilters = false;

        BuildSceneryTree();
        RestoreLastScenery();

        AttachedToVisualTree += (_, _) => OnReentered();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
                OnReentered();
        };
    }

    private void OnReentered()
    {
        RefreshVehicleList();
        RefreshSelectedConsist();
    }

    /// <summary>
    /// The list again, as the depot page may have picked another consist or filled
    /// one. Selecting its row counts as no pick here: the vehicle to start in stays.
    /// </summary>
    private void RefreshVehicleList()
    {
        if (SelectedScenery is not { } scenery)
            return;

        var state = AppServices.Current.State;
        var trainset = state.CurrentTrainset;
        string? vehicle = state.StartingVehicleName;
        PopulateVehicleList(scenery);
        if (ReferenceEquals(state.CurrentTrainset, trainset))
            state.StartingVehicleName = vehicle;
    }

    private void OnAdvancedModeChanged()
    {
        RefreshVehicleList();
        RefreshFaultMarks(sceneryList.Items);
        if (SelectedScenery is { } scenery)
            PopulateFaults(scenery);
    }

    /// <summary>
    /// The scenery files' mistakes - written wrong, or vehicles the simulator will not
    /// find - are for those who mend sceneries: shown in the advanced mode only.
    /// </summary>
    private static bool ShowsFaults => AppServices.Current.Settings.AdvancedSettings;

    // The tree's marks put on or taken off where they stand, the selection and what is
    // unfolded kept.
    private void RefreshFaultMarks(ItemCollection items)
    {
        foreach (var obj in items)
        {
            if (obj is not TreeViewItem node)
                continue;
            if (node.Tag is int index && index < Sceneries.Count)
            {
                string? label = node.Header switch
                {
                    string text => text,
                    StackPanel { Children: [TextBlock name, ..] } => name.Text,
                    _ => null
                };
                if (label is not null)
                    node.Header = SceneryHeader(label, Sceneries[index]);
            }
            RefreshFaultMarks(node.Items);
        }
    }

    private void BuildSceneryTree()
    {
        sceneryList.Items.Clear();

        bool includeArchival = archivalSwitch.IsChecked != true;
        bool expandGroups = AppServices.Current.Settings.AutoExpandSceneryTree;

        var favorites = AppServices.Current.Favorites;
        var nodes = new SceneryTreeBuilder(AppServices.Current.SceneryTexts)
            .Build(Sceneries, includeArchival, App.Loc.CurrentLangCode, favorites.Contains, App.Loc["Favorites"]);

        foreach (var node in nodes)
            sceneryList.Items.Add(ToTreeItem(node, expandGroups));
    }

    private ExpandableTreeViewItem ToTreeItem(SceneryTreeNode node, bool expandGroups)
    {
        var item = new ExpandableTreeViewItem
        {
            Header = node.IsGroup ? node.Label : SceneryHeader(node.Label, Sceneries[node.SceneryIndex]),
            Tag = node.IsGroup ? null : node.SceneryIndex,
            IsExpanded = node.IsGroup && expandGroups
        };

        foreach (var child in node.Children)
            item.Items.Add(ToTreeItem(child, expandGroups));

        return item;
    }

    /// <summary>The scenery's name, marked when its files hold mistakes.</summary>
    private object SceneryHeader(string label, Scenery scenery)
    {
        if (!ShowsFaults || scenery.Faults.Count == 0)
            return label;

        var mark = new Material.Icons.Avalonia.MaterialIcon
        {
            Kind = Material.Icons.MaterialIconKind.AlertOutline,
            Width = 13,
            Height = 13,
            Margin = new Thickness(5, 0, 0, 0),
            Foreground = (Avalonia.Media.IBrush)Resources["SyntaxFaultBrush"]!
        };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(mark);
        ToolTip.SetTip(mark, string.Format(App.Loc["SyntaxTreeTip"], scenery.Faults.Count));
        return header;
    }

    private Scenery? SelectedScenery =>
        sceneryList.SelectedItem is TreeViewItem { Tag: int index } && index < Sceneries.Count
            ? Sceneries[index]
            : null;

    // A right click picks the scenery under it, so the menu speaks of that one. A
    // group has nothing to star, and the menu is not opened on it at all - it would
    // otherwise act on whatever scenery was selected before.
    private void SceneryList_OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        switch ((e.Source as Visual).FindAncestorOfType<TreeViewItem>(includeSelf: true))
        {
            case { Tag: int } item:
                sceneryList.SelectedItem = item;
                break;
            case not null:
                e.Handled = true;
                break;
        }
    }

    private void SceneryMenu_OnOpening(object? sender, CancelEventArgs e)
    {
        var scenery = SelectedScenery;
        favoriteMenuItem.IsEnabled = scenery is not null;
        favoriteMenuItem.Header = App.Loc[scenery is not null && AppServices.Current.Favorites.Contains(scenery)
            ? "FavoriteRemove"
            : "FavoriteAdd"];
        deleteSbtMenuItem.IsEnabled = scenery is not null
                                      && !AppServices.Current.State.SimulatorRunning
                                      && AppServices.Current.BinaryTerrain.Of(scenery.Path) is not null;
    }

    // Only a file the simulator can make again from the scenery's text goes: one
    // standing in for terrain files the installation lacks takes the terrain with it.
    private async void DeleteSbt_OnClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedScenery is not { } scenery || TopLevel.GetTopLevel(this) is not Window owner)
            return;

        var sbt = AppServices.Current.BinaryTerrain;
        if (sbt.Of(scenery.Path) is not { } file)
            return;

        string name = Path.GetFileName(file);
        string title = App.Loc["DeleteSbt"];
        if (await Task.Run(() => sbt.MissingOriginal(scenery.Path)) is { } missing)
        {
            await MessageBox.Show(owner, string.Format(App.Loc["DeleteSbtNoOriginal"], name, missing), title,
                                  MessageBoxButtons.Ok);
            return;
        }

        long megabytes = AppServices.Current.Files.GetFileSize(file) / (1024 * 1024);
        if (!await MessageBox.Show(owner, string.Format(App.Loc["DeleteSbtConfirm"], name, megabytes), title,
                                   MessageBoxButtons.YesNo))
            return;

        // Gone, the scenery follows by the watch on its files, as it would after any other change.
        if (!await Task.Run(() => sbt.Delete(scenery.Path)))
            await MessageBox.Show(owner, string.Format(App.Loc["DeleteSbtFailed"], name), title, MessageBoxButtons.Ok);
    }

    private void ToggleFavorite_OnClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedScenery is not { } scenery)
            return;

        AppServices.Current.Favorites.Toggle(scenery);
        BuildSceneryTree();
        AppServices.Current.Settings.LastScenery = Path.GetFileNameWithoutExtension(scenery.Path);
        RestoreLastScenery();
    }

    private void RestoreLastScenery()
    {
        string last = AppServices.Current.Settings.LastScenery;
        string want = Path.GetFileNameWithoutExtension(last);

        TreeViewItem? MatchLeaf(TreeViewItem node)
        {
            if (node.Tag is not int idx || idx < 0 || idx >= Sceneries.Count)
                return null;
            var scn = Sceneries[idx];
            if (string.IsNullOrWhiteSpace(want)) return null;
            if (string.Equals(scn.DisplayName, want, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetFileNameWithoutExtension(scn.Path), want, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(node.Header as string, want, StringComparison.OrdinalIgnoreCase))
                return node;
            return null;
        }

        TreeViewItem? firstLeaf = null;
        foreach (var obj in sceneryList.Items)
        {
            if (obj is not TreeViewItem node)
                continue;

            if (node.Tag is int)
            {
                firstLeaf ??= node;
                if (MatchLeaf(node) is { } hit)
                {
                    ExpandAncestors(hit);
                    sceneryList.SelectedItem = hit;
                    return;
                }
            }

            foreach (var childObj in node.Items)
            {
                if (childObj is not TreeViewItem { Tag: int } child)
                    continue;
                firstLeaf ??= child;
                if (MatchLeaf(child) is { } hit)
                {
                    node.IsExpanded = true;
                    sceneryList.SelectedItem = hit;
                    return;
                }
            }
        }

        if (firstLeaf != null)
        {
            if (firstLeaf.Parent is TreeViewItem parent)
                parent.IsExpanded = true;
            sceneryList.SelectedItem = firstLeaf;
        }
    }

    private static void ExpandAncestors(TreeViewItem node)
    {
        var parent = node.Parent;
        while (parent != null)
        {
            if (parent is TreeViewItem tvi)
                tvi.IsExpanded = true;
            parent = parent.Parent;
        }
    }

    private void PersistLastScenery(Scenery scenery)
    {

        string name = scenery.DisplayName;
        if (string.Equals(AppServices.Current.Settings.LastScenery, name, StringComparison.OrdinalIgnoreCase))
            return;
        AppServices.Current.Settings.LastScenery = name;
        AppServices.Current.SettingsStore.Save();
    }

    /// <summary>A consist's label in a list of them, here and on the depot page.</summary>
    internal static Control TrainsetListContent(Trainset trainset) => TrainsetRow.Build(trainset);

    private void PopulateVehicleList(Scenery scn)
    {
        vehicleList.Items.Clear();

        var state = AppServices.Current.State;
        var settings = AppServices.Current.Settings;
        var current = state.CurrentTrainset;
        ListBoxItem? currentRow = null;
        ListBoxItem? firstPickable = null;

        for (int i = 0; i < scn.Trainsets.Count; i++)
        {
            var trainset = scn.Trainsets[i];

            if (!TrainsetDisplay.ListedIn(trainset, settings, current)) continue;

            // In the standard mode the simulator's own consists and the decorations are shown
            // greyed out and cannot be picked here: the player does not start in them.
            bool pickable = TrainsetDisplay.StartableIn(trainset, settings);
            var listItem = new ListBoxItem
            {
                Content = TrainsetListContent(trainset),
                Tag = i,
                IsEnabled = pickable
            };

            if (pickable)
            {
                listItem.ContextMenu = ConsistContextMenu.Build(
                    listItem,
                    () => trainset,
                    vehicles => ApplyConsist(trainset, vehicles, listItem),
                    removeAll: () => ApplyConsist(trainset, new List<Dynamic>(), listItem));
                firstPickable ??= listItem;
                if (ReferenceEquals(trainset, current))
                    currentRow = listItem;
            }
            else
            {
                listItem.Opacity = LockedRowOpacity;
                ToolTip.SetTip(listItem, App.Loc[trainset.Decor ? "LockedDecorConsist" : "LockedAiConsist"]);
                ToolTip.SetShowOnDisabled(listItem, true);
            }
            vehicleList.Items.Add(listItem);
        }

        if ((currentRow ?? firstPickable) is { } row)
        {
            vehicleList.SelectedItem = row;
            return;
        }

        ClearConsistStrip();
        // Nothing here to start in: a consist of this scenery left picked from the depot,
        // one the player may not drive, gives way to the free camera.
        if (current is not null && scn.Trainsets.Contains(current) && !TrainsetDisplay.StartableIn(current, settings))
        {
            state.CurrentTrainset = null;
            state.StartingVehicleName = null;
        }
    }

    /// <summary>How faint a consist the standard mode does not start in stands in the list.</summary>
    private const double LockedRowOpacity = 0.7;

    /// <summary>No consist to show: what the scenery before had listed is not left standing.</summary>
    private void ClearConsistStrip()
    {
        consistStack.Children.Clear();
        _stripTrainset = null;
        trainStats.Children.Clear();
    }

    private void ArchivalSwitch_OnChanged(object? sender, RoutedEventArgs e)
    {
        if (_loadingFilters) return;

        AppServices.Current.Settings.ShowArchivalSceneries = archivalSwitch.IsChecked != true;
        AppServices.Current.SettingsStore.Save();

        BuildSceneryTree();
        RestoreLastScenery();
    }

    /// <param name="row">
    /// The list row it was chosen on, which may be of a consist not the picked one.
    /// Without one it comes from the strip, which redraws whichever consist it shows.
    /// </param>
    private void ApplyConsist(Trainset trainset, List<Dynamic> vehicles, ListBoxItem? row = null)
    {
        trainset.Vehicles = vehicles;
        if (row is null)
        {
            RedrawConsist(trainset);
        }
        else
        {
            row.Content = TrainsetListContent(trainset);
            if (!ReferenceEquals(AppServices.Current.State.CurrentTrainset, trainset))
                return;

            ShowConsist(trainset);
        }
        AppServices.Current.State.NotifyChanged();
    }

    private void RedrawConsist(Trainset trainset)
    {
        RefreshVehicleLabels();
        ShowConsist(trainset);
    }

    private void RefreshVehicleLabels()
    {
        if (SelectedScenery is not { } scn)
            return;

        foreach (var obj in vehicleList.Items)
        {
            if (obj is ListBoxItem { Tag: int vi } lbi && vi < scn.Trainsets.Count)
                lbi.Content = TrainsetListContent(scn.Trainsets[vi]);
        }
    }

    private void SceneryList_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        var item = sceneryList.SelectedItem as TreeViewItem;
        if (item?.Tag is not int tag)
        {
            foreach (TreeViewItem? toCollapse in sceneryList.Items)
            {
                if (toCollapse != null)
                    toCollapse.IsExpanded = false;
            }

            if (item != null)
                item.IsExpanded = true;
            if (item is { Items.Count: > 0 })
                sceneryList.SelectedItem = item.Items[0];
            return;
        }
        Scenery selectedScn = Sceneries[tag];

        // A scenery picked from code stays out of sight otherwise; after layout, as its group may have just opened.
        Dispatcher.UIThread.Post(item.BringIntoView, DispatcherPriority.Loaded);

        // The scenery is the one started from now on, whether or not it lists a
        // consist: left as it was, a scenery with none - or none the filters show -
        // started the one picked before.
        var state = AppServices.Current.State;
        if (!ReferenceEquals(state.CurrentScenery, selectedScn))
        {
            state.CurrentScenery = selectedScn;
            state.CurrentTrainset = null;
            state.StartingVehicleName = null;
        }

        ShowSceneryInfo(selectedScn);
        ShowWeather(selectedScn);
        PersistLastScenery(selectedScn);

        missionDescription.Text = "";
        timetableContent.Text = App.Loc["NoTimetable"];

        RefreshVehicleList();
    }

    private void ShowSceneryInfo(Scenery scenery)
    {
        AppServices.Current.SceneryTexts.LoadFor(scenery, App.Loc.CurrentLangCode);
        sceneryDescription.Text = scenery.LocalizedDescription(AppServices.Current.SceneryTexts);

        string? imagePath = AppServices.Current.SceneryImages.Resolve(scenery);
        // Under the mouse a reader hears what the picture is of.
        AutomationProperties.SetName(sceneryImage, $"{App.Loc["SceneryImage"]}: {scenery.Name}");
        if (imagePath is not null)
        {
            try
            {
                sceneryImage.Source = new Bitmap(imagePath);
            }
            catch (Exception ex)
            {
                sceneryImage.Source = null;
                StarterNG.Infrastructure.Diagnostics.Log($"Scenery image {imagePath}", ex);
            }
        }
        else
        {
            sceneryImage.Source = null;
        }

        PopulateAttachments(scenery);
        PopulateFaults(scenery);
        LogUnknownTextures(scenery);
    }

    /// <summary>Most a scenery's faults the tab lists; the rest are only counted.</summary>
    private const int FaultsShown = 500;

    private void PopulateFaults(Scenery scenery)
    {
        var faults = scenery.Faults;
        bool shown = ShowsFaults && faults.Count > 0;
        faultsTab.IsVisible = shown;
        if (!shown)
        {
            if (infoTabs.SelectedItem == faultsTab)
                infoTabs.SelectedIndex = 0;
            faultsText.Text = "";
        }
        else
        {
            faultsTabHeader.Text = string.Format(App.Loc["SyntaxTab"], faults.Count);
            faultsText.Text = SceneryFaultText.Format(faults, FaultsShown, key => App.Loc[key]);
        }
    }

    // Textures the vehicle library does not know are no fault of the text, only noted.
    private static void LogUnknownTextures(Scenery scenery)
    {
        var lines = new List<string>();
        var db = AppServices.Current.Library.Vehicles;
        foreach (var ts in scenery.Trainsets)
        {
            foreach (var v in ts.Vehicles)
            {
                if (string.IsNullOrEmpty(v.SkinFile)) continue;
                if (db.TextureFor(v.DataFolder, v.SkinFile, v.MmdFile) is null)
                    lines.Add($"# unknown texture: {v.Name} ({v.SkinFile})");
            }
        }

        foreach (var v in scenery.LooseVehicles)
        {
            if (db.TextureFor(v.DataFolder, v.SkinFile, v.MmdFile) is null)
                lines.Add($"# unknown loose texture: {v.Name} ({v.SkinFile})");
        }

        if (lines.Count > 0)
            StarterNG.Infrastructure.Diagnostics.Log(lines);
    }

    private void PopulateAttachments(Scenery scenery)
    {
        attachmentsPanel.Children.Clear();
        foreach (var att in scenery.Attachments)
        {
            var btn = new Button
            {
                Content = att.Label,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                Tag = att.FilePath
            };
            btn.Classes.Add("Flat");
            ToolTip.SetTip(btn, att.FilePath);
            // A button that does nothing is no way to say the file is not there.
            btn.IsEnabled = AppServices.Current.Attachments.Resolve(att) is not null;
            ToolTip.SetShowOnDisabled(btn, true);
            btn.Click += (_, _) => OpenAttachment(att);
            attachmentsPanel.Children.Add(btn);
        }
    }

    private static void OpenAttachment(SceneryAttachment attachment)
    {
        if (AppServices.Current.Attachments.Resolve(attachment) is not { } found)
            return;
        string full = Path.GetFullPath(found);
        try
        {
            Process.Start(new ProcessStartInfo(full) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StarterNG.Infrastructure.Diagnostics.Log($"opening {full}", ex);
        }
    }

    public void RebuildAfterLanguageChange()
    {
        string? selected = AppServices.Current.State.CurrentScenery?.Path;
        BuildSceneryTree();
        if (!string.IsNullOrEmpty(selected))
        {
            RememberScenery(selected);
            RestoreLastScenery();
        }
        if (AppServices.Current.State.CurrentScenery != null)
            ShowSceneryInfo(AppServices.Current.State.CurrentScenery);
        RefreshSelectedConsist();
    }

    /// <summary>The one the tree opens on next, if there was one.</summary>
    private static void RememberScenery(string? path)
    {
        if (!string.IsNullOrEmpty(path))
            AppServices.Current.Settings.LastScenery = Path.GetFileNameWithoutExtension(path);
    }

    private bool _reloading;

    private async void ReloadSceneries_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_reloading) return;
        _reloading = true;
        try
        {
            // Reading the files again drops every change not saved to them.
            if (Sceneries.Any(s => s.Trainsets.Any(SceneryTrainsetText.IsModified)) &&
                TopLevel.GetTopLevel(this) is Window owner &&
                !await MessageBox.Show(owner, App.Loc["ReloadSceneriesConfirm"],
                                       App.Loc["ReloadSceneries"], MessageBoxButtons.YesNo))
                return;

            string? selected = AppServices.Current.State.CurrentScenery?.Path;
            await Task.Run(() => AppServices.Current.Library.ReloadSceneries());
            Sceneries = AppServices.Current.Library.Sceneries;
            BuildSceneryTree();
            RememberScenery(selected);
            RestoreLastScenery();
        }
        finally
        {
            _reloading = false;
        }
    }

    /// <summary>
    /// The scenery files changed outside the starter: the list follows, and only a
    /// consist edited here whose text changed in the file too has to ask.
    /// </summary>
    /// <param name="mayAsk">False while the window is in the background: asked once it is back.</param>
    public async Task FollowSceneryFilesAsync(IReadOnlyList<SceneryChange> changes, bool mayAsk)
    {
        if (_reloading) return;

        var watch = AppServices.Current.SceneryFiles;
        bool followed = false;
        foreach (var change in changes)
        {
            var judgement = watch.Judge(change);
            if (judgement.Verdict == SceneryVerdict.Leave)
                continue;

            if (judgement.Verdict == SceneryVerdict.AskFirst)
            {
                if (!mayAsk || TopLevel.GetTopLevel(this) is not Window owner)
                    continue;

                string names = string.Join(", ", judgement.Lost.Select(t => t.Name));
                if (!await MessageBox.Show(owner,
                        string.Format(App.Loc["SceneryFileChangedConfirm"], Path.GetFileName(change.Current!.Path), names),
                        App.Loc["SceneryFileChangedTitle"], MessageBoxButtons.YesNo))
                {
                    change.Current!.Sources = change.Fresh!.Sources;
                    change.Current.IndexMissedBy = change.Fresh.IndexMissedBy;
                    continue;
                }
            }

            watch.Apply(change);
            followed = true;
        }

        if (followed)
            RebuildKeepingGroupsOpen();
    }

    private void RebuildKeepingGroupsOpen()
    {
        var open = TreeGroups(sceneryList.Items).Where(g => g.IsExpanded).Select(g => g.Header).ToHashSet();
        string? selected = AppServices.Current.State.CurrentScenery?.Path;

        BuildSceneryTree();
        foreach (var group in TreeGroups(sceneryList.Items))
            group.IsExpanded = open.Contains(group.Header);

        RememberScenery(selected);
        RestoreLastScenery();
    }

    private static IEnumerable<TreeViewItem> TreeGroups(ItemCollection items) =>
        items.OfType<TreeViewItem>().Where(i => i.Tag is null).SelectMany(i => TreeGroups(i.Items).Prepend(i));

    public event Action<Scenery>? RandomizeTexturesRequested;

    private void RandomTexturesButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (AppServices.Current.State.CurrentScenery is { } scenery)
            RandomizeTexturesRequested?.Invoke(scenery);
    }

    /// <summary>
    /// The floor of the consist row, so the small thumbnails do not sit in the
    /// height the large ones need.
    /// </summary>
    private const double SmallConsistRowHeight = 84;

    private const double LargeConsistRowHeight = 120;

    private void SyncConsistRowHeight() =>
        scenariosGrid.RowDefinitions[1].MinHeight = AppServices.Current.Settings.LargeThumbnails
            ? LargeConsistRowHeight
            : SmallConsistRowHeight;

    public void RefreshConsistView()
    {
        SyncConsistRowHeight();
        RefreshVehicleLabels();
        if (AppServices.Current.State.CurrentTrainset is { } trainset)
            ShowConsist(trainset);
    }

    private static readonly Avalonia.Media.IBrush SelectedVehicleBrush =
        new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#41C400"));

    private readonly Dictionary<string, Bitmap?> _miniCache = new();

    private Bitmap? LoadMini(string? name, int height)
    {
        string key = $"{name}@{height}";
        if (_miniCache.TryGetValue(key, out var cached))
            return cached;

        Bitmap? bmp = null;
        string? path = AppServices.Current.MiniTextures.PathFor(name);
        if (path != null)
        {
            try
            {
                using var fs = File.OpenRead(path);
                bmp = Bitmap.DecodeToHeight(fs, height);
            }
            catch (Exception ex)
            {
                StarterNG.Infrastructure.Diagnostics.Log($"Mini {path}", ex);
            }
        }
        _miniCache[key] = bmp;
        return bmp;
    }

    private void OpenSceneryDir_OnClick(object? sender, RoutedEventArgs e)
    {
        var scn = AppServices.Current.State.CurrentScenery;
        string dir = scn != null
            ? (Path.GetDirectoryName(Path.GetFullPath(scn.Path)) ?? "scenery")
            : Path.GetFullPath("scenery");
        StarterNG.Infrastructure.Diagnostics.OpenOrReport(dir);
    }

    private void VehicleList_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {

        if (SelectedScenery is not { } selectedScn)
            return;

        ListBoxItem? vItem = vehicleList.SelectedItem as ListBoxItem;
        if (vItem?.Tag is not int vTag)
            return;
        Trainset selectedTrainset = selectedScn.Trainsets[vTag];

        AppServices.Current.State.CurrentScenery = selectedScn;
        AppServices.Current.State.CurrentTrainset = selectedTrainset;
        AppServices.Current.State.StartingVehicleName = TrainsetDisplay.DefaultStartingVehicle(selectedTrainset);

        ShowConsist(selectedTrainset);
        ShowTimetable(selectedScn, selectedTrainset);
    }

    private void ShowWeather(Scenery scenery)
    {
        _currentScenery = scenery;
        _loadingWeather = true;
        try
        {
            weatherForm.IsEnabled = true;
            var weather = scenery.Weather;
            weatherTime.SelectedTime = ParseTime(weather.ScenarioTimeOverride);
            weatherDate.SelectedDate = Seasons.DateOf(weather.Day);
            weatherTemp.Value = weather.Temperature;
            weatherFog.Value = FogScale.ToSlider(weather.FogEnd);
            SelectByTag(weatherSeason, weather.Day.ToString(), excludeFromNearest: "0");
            SelectByTag(weatherOvercast, weather.OvercastRandom
                ? RandomTag
                : weather.Overcast.ToString(CultureInfo.InvariantCulture));

            ApplyTodayPreview(weather.Day == 0);
            UpdateWeatherLabels();
        }
        finally
        {
            _loadingWeather = false;
        }
    }

    private void CaptureWeather()
    {
        if (_loadingWeather || _currentScenery is null)
            return;

        var weather = _currentScenery.Weather;
        if (weatherTime.SelectedTime is { } t)
            weather.ScenarioTimeOverride = $"{t.Hours:D2}:{t.Minutes:D2}";

        weather.Day = _todaySeason ? 0 : SelectedDayOfYear();
        weather.Temperature = weatherTemp.Value;
        weather.FogEnd = FogScale.ToMetres(weatherFog.Value);
        if ((weatherOvercast.SelectedItem as ComboBoxItem)?.Tag is string ov)
        {
            weather.OvercastRandom = ov == RandomTag;
            if (!weather.OvercastRandom &&
                double.TryParse(ov, NumberStyles.Float, CultureInfo.InvariantCulture, out double oc))
                weather.Overcast = oc;
        }

        weather.Dirty = true;
        UpdateWeatherLabels();
    }

    private void UpdateWeatherLabels()
    {
        weatherTempLabel.Text = $"{(int)weatherTemp.Value} °C";
        weatherFogLabel.Text = FogScale2(FogScale.ToMetres(weatherFog.Value));
        weatherTemp.ValueText = weatherTempLabel.Text;
        weatherFog.ValueText = weatherFogLabel.Text;
        weatherDayDate.Text = string.Format(LanguageCulture, App.Loc["DayOfYear"], SelectedDayOfYear());
        weatherPrecipitationLight.Snow = weatherPrecipitation.Snow = SceneryWeather.Snows(weatherTemp.Value);

        weatherRestore.IsEnabled = _currentScenery?.Weather.Changed ?? false;
    }


    private static CultureInfo LanguageCulture
    {
        get
        {
            string code = App.Loc.CurrentLangCode;
            if (code is "en" or "")
                return CultureInfo.InvariantCulture;
            try
            {
                return CultureInfo.GetCultureInfo(code == "cz" ? "cs" : code);
            }
            catch (CultureNotFoundException)
            {
                return CultureInfo.InvariantCulture;
            }
        }
    }

    /// <summary>Day-of-year arithmetic for the weather tab's date and season pickers.</summary>
    private static SeasonDates Seasons => new(AppServices.Current.Clock);

    /// <summary>Fog read-out in the language the user is reading the rest in.</summary>
    private static string FogScale2(int metres) => FogScale.Format(metres, LanguageCulture);

    private const string RandomTag = "random";

    private static void SelectByTag(ComboBox combo, string tag, string? excludeFromNearest = null)
    {
        ComboBoxItem? first = null;
        ComboBoxItem? nearest = null;
        double bestDistance = double.MaxValue;
        bool haveValue = double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture,
                                         out double value);

        foreach (var obj in combo.Items)
        {
            if (obj is not ComboBoxItem item)
                continue;
            first ??= item;
            if ((item.Tag as string) == tag)
            {
                combo.SelectedItem = item;
                return;
            }
            if (haveValue && item.Tag is string itemTag && itemTag != excludeFromNearest &&
                double.TryParse(itemTag, NumberStyles.Float, CultureInfo.InvariantCulture,
                                out double itemValue))
            {
                double distance = System.Math.Abs(itemValue - value);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    nearest = item;
                }
            }
        }

        combo.SelectedItem = nearest ?? first;
    }

    private void WeatherTime_OnChanged(object? sender, TimePickerSelectedValueChangedEventArgs e) => CaptureWeather();

    private void WeatherTimeNow_OnClick(object? sender, RoutedEventArgs e)
    {
        var now = DateTime.Now;
        weatherTime.SelectedTime = new TimeSpan(now.Hour, now.Minute, 0);
        Announcer.Say(this, ScreenReaderNames.PickerText(App.Loc["Time"], ScreenReaderNames.TimeText(weatherTime.SelectedTime)));
    }

    private void WeatherRestore_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_currentScenery is null) return;
        _currentScenery.Weather.Restore();
        ShowWeather(_currentScenery);
        Announcer.Say(this, WeatherSummary());
    }

    /// <summary>The weather as a reader hears it once put back: every field and its value.</summary>
    private string WeatherSummary() => string.Join(", ",
        ScreenReaderNames.PickerText(App.Loc["Date"], ScreenReaderNames.DateText(weatherDate.SelectedDate, weatherDate.YearVisible)),
        ScreenReaderNames.PickerText(App.Loc["Season"], ScreenReaderNames.TextOf(weatherSeason.SelectedItem)),
        ScreenReaderNames.PickerText(App.Loc["Time"], ScreenReaderNames.TimeText(weatherTime.SelectedTime)),
        ScreenReaderNames.PickerText(App.Loc["Temperature"], weatherTempLabel.Text),
        ScreenReaderNames.PickerText(App.Loc["Visibility"], weatherFogLabel.Text),
        ScreenReaderNames.PickerText(App.Loc["Overcast"], ScreenReaderNames.TextOf(weatherOvercast.SelectedItem)));

    private static TimeSpan? ParseTime(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var m = Regex.Match(text, @"^\s*(\d{1,2})[:.](\d{2})");
        if (m.Success &&
            int.TryParse(m.Groups[1].Value, out int h) && h is >= 0 and <= 23 &&
            int.TryParse(m.Groups[2].Value, out int min) && min is >= 0 and <= 59)
            return new TimeSpan(h, min, 0);
        return null;
    }

    private void ApplyTodayPreview(bool today)
    {
        _todaySeason = today;
        if (today)
        {
            bool prev = _loadingWeather;
            _loadingWeather = true;
            weatherDate.SelectedDate = Seasons.DateOf(0);
            _loadingWeather = prev;
        }
    }

    private void Weather_OnSelectionChanged(object? sender, SelectionChangedEventArgs e) => CaptureWeather();

    private void Weather_OnSliderChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e) => CaptureWeather();

    private void WeatherDate_OnChanged(object? sender, DatePickerSelectedValueChangedEventArgs e)
    {
        if (!_loadingWeather)
        {
            _todaySeason = false;
            _loadingWeather = true;
            SelectByTag(weatherSeason, SelectedDayOfYear().ToString(), excludeFromNearest: "0");
            _loadingWeather = false;
        }
        CaptureWeather();
    }

    private int SelectedDayOfYear() =>
        weatherDate.SelectedDate is { } date ? date.DayOfYear : Seasons.Today;

    private void WeatherSeason_OnChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_loadingWeather)
            return;
        if ((weatherSeason.SelectedItem as ComboBoxItem)?.Tag is string tag &&
            int.TryParse(tag, out int day))
        {
            if (day == 0)
            {
                ApplyTodayPreview(true);
            }
            else
            {
                ApplyTodayPreview(false);
                _loadingWeather = true;
                weatherDate.SelectedDate = Seasons.DateOf(day);
                _loadingWeather = false;
            }
        }
        CaptureWeather();
    }

    private void ShowTimetable(Scenery scenery, Trainset trainset)
    {
        string? path = AppServices.Current.Timetables.Resolve(scenery, trainset.Name);
        if (path is null)
        {
            timetableContent.Text = App.Loc["NoTimetable"];
            UpdateTimetableTab(false);
            return;
        }

        try
        {
            timetableContent.Text = LegacyText.Decode(File.ReadAllBytes(path));
            UpdateTimetableTab(true);
        }
        catch
        {
            timetableContent.Text = App.Loc["NoTimetable"];
            UpdateTimetableTab(false);
        }
    }

    private void UpdateTimetableTab(bool hasTimetable)
    {
        bool usable = hasTimetable || attachmentsPanel.Children.Count > 0;

        timetableTab.IsEnabled = usable;
        ToolTip.SetTip(timetableTab, usable ? null : App.Loc["NoTimetable"]);

        if (!usable && timetableTab.IsSelected && timetableTab.Parent is TabControl tabs)
            tabs.SelectedIndex = 0;
    }

    private const double ConsistDragThreshold = 6;

    private Trainset? _stripTrainset;
    private int _pressIndex = -1;
    private Point _pressPoint;
    private bool _dragging;
    private bool _stripWired;

    private int _dragBlockStart = -1;
    private int _dragBlockLength;
    private double _dragBlockWidth = 32;
    private double _grabOffset;
    private Control? _carried;

    private readonly List<int> _reducedToVehicle = new();
    private readonly List<int> _unitStarts = new();

    private readonly Infrastructure.DropGap _dropGap = new();
    private readonly Infrastructure.DropIndexTracker _dropTracker = new();
    private readonly Infrastructure.EdgeScroller _edgeScroller = new();

    private void ShowConsist(Trainset trainset)
    {
        consistStack.Children.Clear();
        _stripTrainset = trainset;
        _dropGap.Forget();

        if (!_stripWired)
        {
            _stripWired = true;
            consistStack.PointerMoved += Strip_OnPointerMoved;
            consistStack.PointerReleased += Strip_OnPointerReleased;
            consistStack.PointerCaptureLost += (_, _) => CancelConsistDrag();
        }

        ContextMenu VehicleMenu(Dynamic vehicle) => ConsistContextMenu.Build(
            consistStack,
            () => trainset,
            vehicles => ApplyConsist(trainset, vehicles),
            removeAll: () => ApplyConsist(trainset, new List<Dynamic>()),
            getVehicle: () => vehicle,
            removeVehicle: v =>
            {
                int gap = trainset.Vehicles.IndexOf(v);
                trainset.Vehicles.Remove(v);

                bool wasPicked = !string.IsNullOrEmpty(v.Name) &&
                    string.Equals(v.Name, AppServices.Current.State.StartingVehicleName,
                                  StringComparison.OrdinalIgnoreCase);
                if (wasPicked && trainset.Vehicles.Count > 0)
                {
                    int next = Math.Clamp(gap, 0, trainset.Vehicles.Count - 1);
                    AppServices.Current.State.StartingVehicleName = trainset.Vehicles[next].Name;
                    AppServices.Current.State.NotifyChanged();
                }

                RedrawConsist(trainset);
            });

        var db = AppServices.Current.Library.Vehicles;
        // The start goes by the vehicle's name, so of several named alike only the first is the one marked.
        string? picked = AppServices.Current.State.StartingVehicleName;
        var pickedVehicle = string.IsNullOrEmpty(picked)
            ? null
            : trainset.Vehicles.FirstOrDefault(v => string.Equals(v.Name, picked, StringComparison.OrdinalIgnoreCase));
        foreach (var train in trainset.Vehicles)
        {

            string miniName = db.MiniFor(train.DataFolder, train.SkinFile, train.MmdFile) ?? train.SkinFile;
            if (!AppServices.Current.MiniTextures.Has(miniName) && AppServices.Current.MiniTextures.Has(train.SkinFile))
                miniName = train.SkinFile;
            int thumbH = AppServices.Current.Settings.LargeThumbnails ? 64 : 32;

            var bmp = LoadMini(miniName, thumbH);
            // Fill, not Uniform: at a scale such as 125 % layout rounds the slot up to whole pixels,
            // and a mini keeping its own width inside it left a line of the background between two vehicles.
            Control visual = bmp is not null
                ? MiniTextures.Sharp(new Image
                {
                    Source = bmp,
                    Height = thumbH,
                    Stretch = Avalonia.Media.Stretch.Fill,
                    Margin = new Thickness(0)
                })
                : MiniTextures.MissingVisual(train.SkinFile, thumbH);

            bool selected = ReferenceEquals(train, pickedVehicle);
            // The vehicle started in gets a frame over its picture as well as the lines above and below:
            // two thin lines alone were hard to see. Drawn over the picture, it moves no vehicle aside.
            if (selected)
                visual = new Panel
                {
                    Children =
                    {
                        visual,
                        new Border
                        {
                            BorderThickness = new Thickness(3),
                            BorderBrush = SelectedVehicleBrush,
                            IsHitTestVisible = false
                        }
                    }
                };

            var slot = new Border
            {
                Transitions = new Transitions
                {
                    new DoubleTransition
                    {
                        Property = OpacityProperty,
                        Duration = TimeSpan.FromMilliseconds(120)
                    }
                },
                Child = visual,
                Padding = new Thickness(0),
                BorderThickness = new Thickness(0, 2),
                BorderBrush = selected ? SelectedVehicleBrush : Avalonia.Media.Brushes.Transparent,
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                ContextMenu = VehicleMenu(train)
            };
            ToolTip.SetTip(slot, train.Name);

            int slotIndex = consistStack.Children.Count;

            slot.PointerPressed += (_, ev) =>
            {
                if (!ev.GetCurrentPoint(slot).Properties.IsLeftButtonPressed) return;
                _pressIndex = slotIndex;
                _pressPoint = ev.GetPosition(consistStack);
                _dragging = false;
            };

            consistStack.Children.Add(slot);
        }
        string desc = trainset.Description ?? "";
        if (desc.TrimStart().StartsWith('-'))
            desc = desc.TrimStart()[1..].TrimStart();
        missionDescription.Text = AppServices.Current.SceneryTexts.Translate(desc);
        UpdateTrainStats(trainset);
    }

    private void Strip_OnPointerMoved(object? sender, PointerEventArgs e)
    {
        var point = e.GetPosition(consistStack);

        if (!_dragging)
        {
            if (_pressIndex < 0 || !e.GetCurrentPoint(consistStack).Properties.IsLeftButtonPressed)
                return;

            var delta = point - _pressPoint;
            if (Math.Abs(delta.X) < ConsistDragThreshold && Math.Abs(delta.Y) < ConsistDragThreshold)
                return;

            BeginConsistDrag(e);
            if (!_dragging) return;
        }

        Canvas.SetLeft(_carried!, point.X - _grabOffset);

        double pointerX = e.GetPosition(consistScroll).X;
        if (_dropTracker.Update(pointerX + consistScroll.Offset.X))
        {
            int reduced = ReducedTarget();
            _dropGap.Show(consistStack,
                          reduced < _reducedToVehicle.Count
                              ? _reducedToVehicle[reduced]
                              : consistStack.Children.Count,
                          _dragBlockWidth);
        }

        _edgeScroller.Update(consistScroll, pointerX);
    }

    private void Strip_OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging)
        {
            int index = _pressIndex;
            _pressIndex = -1;

            if (e.InitialPressMouseButton != MouseButton.Left ||
                index < 0 || _stripTrainset is not { } clicked ||
                index >= clicked.Vehicles.Count)
                return;

            AppServices.Current.State.StartingVehicleName = clicked.Vehicles[index].Name;
            AppServices.Current.State.NotifyChanged();
            ShowConsist(clicked);
            return;
        }

        int target = _dropTracker.Index >= 0 ? ReducedTarget() : -1;
        int start = _dragBlockStart;
        int length = _dragBlockLength;
        var trainset = _stripTrainset;

        EndConsistDrag();

        if (trainset != null && start >= 0 && target >= 0)
            MoveConsistBlock(trainset, start, length, target);
    }

    private void BeginConsistDrag(PointerEventArgs e)
    {
        if (_stripTrainset is not { } trainset || _pressIndex < 0 ||
            _pressIndex >= trainset.Vehicles.Count)
            return;

        _dragBlockStart = SetStart(trainset.Vehicles, _pressIndex);
        _dragBlockLength = SetLength(trainset.Vehicles, _dragBlockStart);
        if (_dragBlockStart + _dragBlockLength > consistStack.Children.Count)
            return;

        var first = consistStack.Children[_dragBlockStart];
        var blockBounds = first.Bounds;
        _dragBlockWidth = 0;
        for (int i = _dragBlockStart; i < _dragBlockStart + _dragBlockLength; i++)
            _dragBlockWidth += consistStack.Children[i].Bounds.Width;
        _dragBlockWidth = Math.Max(_dragBlockWidth, 16);
        _grabOffset = Math.Clamp(_pressPoint.X - blockBounds.Left, 0, _dragBlockWidth);

        CaptureDropTargets(trainset);

        _carried = BuildCarriedVisual(blockBounds.Height);
        Canvas.SetTop(_carried, blockBounds.Top);
        Canvas.SetLeft(_carried, blockBounds.Left);
        consistOverlay.Children.Add(_carried);

        for (int i = _dragBlockStart; i < _dragBlockStart + _dragBlockLength; i++)
            consistStack.Children[i].IsVisible = false;

        _dragging = true;
        e.Pointer.Capture(consistStack);
    }

    private void CaptureDropTargets(Trainset trainset)
    {
        var vehicles = trainset.Vehicles;

        _reducedToVehicle.Clear();
        for (int i = 0; i < vehicles.Count && i < consistStack.Children.Count; i++)
            if (i < _dragBlockStart || i >= _dragBlockStart + _dragBlockLength)
                _reducedToVehicle.Add(i);

        _unitStarts.Clear();
        var midpoints = new List<double>();

        int r = 0;
        while (r < _reducedToVehicle.Count)
        {
            int length = 1;
            while (r + length < _reducedToVehicle.Count &&
                   _reducedToVehicle[r + length] == _reducedToVehicle[r + length - 1] + 1 &&
                   HoldsNext(vehicles[_reducedToVehicle[r + length - 1]]))
                length++;

            double left = ChildEdge(_reducedToVehicle[r], right: false);
            double right = ChildEdge(_reducedToVehicle[r + length - 1], right: true);
            midpoints.Add((left + right) / 2);
            _unitStarts.Add(r);
            r += length;
        }

        _dropTracker.Capture(midpoints);
    }

    private double ChildEdge(int childIndex, bool right)
    {
        var bounds = consistStack.Children[childIndex].Bounds;
        double edge = right ? bounds.Right : bounds.Left;
        return childIndex > _dragBlockStart ? edge - _dragBlockWidth : edge;
    }

    private int ReducedTarget()
    {
        int unit = _dropTracker.Index;
        if (unit < 0) return -1;
        return unit < _unitStarts.Count ? _unitStarts[unit] : _reducedToVehicle.Count;
    }

    private Control BuildCarriedVisual(double height)
    {
        var panel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal };

        for (int i = _dragBlockStart; i < _dragBlockStart + _dragBlockLength; i++)
        {
            var source = consistStack.Children[i];
            // The ghost mirrors what the slot shows, stand-in wagons included, so
            // dragging a vehicle with no thumbnail still carries something visible.
            // The picked vehicle's picture sits under its frame.
            var shown = source is Border { Child: Panel { Children: [Image framed, ..] } } ? framed : (source as Border)?.Child;
            Control copy = shown is Image image
                ? new Image { Source = image.Source, Height = image.Height, Stretch = image.Stretch }
                : MiniTextures.MissingVisual(null, (int)source.Bounds.Height);
            panel.Children.Add(copy);
        }

        return new Border
        {
            Child = panel,
            Height = height,
            Opacity = 0.85,
            BorderThickness = new Thickness(0, 2),
            BorderBrush = SelectedVehicleBrush
        };
    }

    private void CancelConsistDrag()
    {
        if (!_dragging) return;
        EndConsistDrag();
    }

    private void EndConsistDrag()
    {
        for (int i = _dragBlockStart; i >= 0 && i < _dragBlockStart + _dragBlockLength; i++)
            if (i < consistStack.Children.Count)
                consistStack.Children[i].IsVisible = true;

        if (_carried != null)
            consistOverlay.Children.Remove(_carried);
        _carried = null;

        _dropTracker.Reset();
        _edgeScroller.Stop();
        _dropGap.Hide(consistStack);

        _dragBlockStart = -1;
        _dragBlockLength = 0;
        _pressIndex = -1;
        _dragging = false;
    }

    private void MoveConsistBlock(Trainset trainset, int start, int length, int target)
    {
        var vehicles = trainset.Vehicles;
        if (start < 0 || length <= 0 || start + length > vehicles.Count)
            return;

        var block = vehicles.GetRange(start, length);
        vehicles.RemoveRange(start, length);

        target = Math.Clamp(target, 0, vehicles.Count);
        if (target == start)
        {
            vehicles.InsertRange(start, block);
            return;
        }

        vehicles.InsertRange(target, block);

        RedrawConsist(trainset);
    }

    private static bool HoldsNext(Dynamic car) =>
        car.Coupling.Has(Coupling.WorkshopLock) || car.Coupling.Locked;

    private static int SetStart(List<Dynamic> vehicles, int index)
    {
        while (index > 0 && HoldsNext(vehicles[index - 1]))
            index--;
        return index;
    }

    private static int SetLength(List<Dynamic> vehicles, int start)
    {
        int length = 1;
        while (start + length < vehicles.Count && HoldsNext(vehicles[start + length - 1]))
            length++;
        return length;
    }

    private void UpdateTrainStats(Trainset? trainset)
    {
        if (trainset is null)
        {
            trainStats.Children.Clear();
            return;
        }

        StarterNG.Infrastructure.StatsBar.Fill(trainStats, TrainsetDisplay.StatsFields(
            trainset, _info.PhysicsFor, _info.CategoryOf));
    }

    private void RefreshSelectedConsist()
    {
        if (AppServices.Current.State.CurrentTrainset is { } trainset)
            ShowConsist(trainset);
    }
}
