using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using StarterNG.Controls;
using StarterNG.Domain.Settings;

namespace StarterNG.Views;

/// <summary>
/// The rows of the <see cref="SimulatorKeys"/>, one section per group, added to
/// the end of their settings category. A row writes its key only once the user
/// moves it away from what it showed, so a value the control cannot show - a draw
/// range above the slider's end - survives a save untouched.
/// </summary>
internal sealed class SimulatorKeyRows
{
    private sealed record Row(SimulatorKey Key, SettingRow Setting, Control Input)
    {
        public string Shown = string.Empty;

        // Whether the settings applied or saved last had the key, and whether it was since put back to the default:
        // both only for the keys the simulator describes.
        public bool Held;
        public bool Unset;
    }

    private readonly List<Row> _rows = new();

    private readonly List<(SettingsSection Section, string HeaderKey)> _sections = new();

    public event Action? Changed;

    /// <summary>Raised on every move of a row, the starter's own setting of it included.</summary>
    public event Action<SimulatorKey>? Moved;

    /// <summary>
    /// Puts each row where the layout has a <see cref="KeySlot"/> for it; the rest
    /// go to sections of their own at the end of their category.
    /// </summary>
    public void Build(Panel categories)
    {
        var slots = categories.GetLogicalDescendants().OfType<KeySlot>()
            .Where(slot => slot.Key is not null)
            .ToDictionary(slot => slot.Key!, StringComparer.OrdinalIgnoreCase);

        foreach (var key in SimulatorKeys.All)
            if (slots.TryGetValue(key.Key, out var slot))
                slot.Child = BuildRow(key);

        foreach (var group in SimulatorKeys.All.Where(k => !slots.ContainsKey(k.Key))
                                               .GroupBy(k => (k.Category, k.Section)))
        {
            var category = categories.Children.OfType<StackPanel>()
                .FirstOrDefault(p => string.Equals(p.Tag as string, group.Key.Category, StringComparison.Ordinal));
            if (category is null)
                continue;

            var rows = new StackPanel();
            foreach (var key in group)
                rows.Children.Add(BuildRow(key));

            var section = new SettingsSection { Content = rows };
            _sections.Add((section, group.Key.Section));
            category.Children.Add(section);
        }

        UpdateTexts();
    }

    private SettingRow BuildRow(SimulatorKey key)
    {
        Control input = key.Kind switch
        {
            SimulatorKeyKind.Toggle => new CheckBox(),
            SimulatorKeyKind.Number => new ReadableSlider
            {
                Minimum = key.Minimum,
                Maximum = key.Maximum,
                TickFrequency = key.Step,
                IsSnapToTickEnabled = true
            },
            SimulatorKeyKind.Choice => ChoiceList(key),
            _ => new TextBox { MinWidth = 200 }
        };

        // Marks the input as one of these rows, which tell about their own changes.
        input.Tag = key;

        var setting = new SettingRow { ConfigKey = key.Key, Content = input, Advanced = !SimulatorKeys.Standard.Contains(key.Key) };
        var row = new Row(key, setting, input);
        _rows.Add(row);

        switch (input)
        {
            case CheckBox box:
                box.IsCheckedChanged += (_, _) => OnEdited(row);
                break;
            case Slider slider:
                slider.ValueChanged += (_, _) =>
                {
                    UpdateValueText(row);
                    OnEdited(row);
                };
                break;
            case TextBox text:
                text.TextChanged += (_, _) => OnEdited(row);
                break;
            case ComboBox list:
                list.SelectionChanged += (_, _) => OnEdited(row);
                break;
        }

        return setting;
    }

    /// <summary>The list of the words of a <see cref="SimulatorKeyKind.Choice"/>, each item tagged with its word.</summary>
    private static ComboBox ChoiceList(SimulatorKey key)
    {
        var list = new ComboBox { MinWidth = 160 };
        foreach (string choice in key.Choices ?? Array.Empty<string>())
            list.Items.Add(new ComboBoxItem { Tag = choice, Content = ChoiceText(key, choice) });
        return list;
    }

    /// <summary>
    /// A word of a list as the player reads it: as that key names it (the "new" of the derailment), else as every
    /// list names it (no, low, high...), translated where the language has it, else in English, else as the
    /// simulator writes it (DLSS's preset letters).
    /// </summary>
    private static string ChoiceText(SimulatorKey key, string choice) =>
        App.Loc.OptOrEnglish(SimulatorKey.ChoiceLabelKey(key.Key + "." + choice)) is { Length: > 0 } own ? own
        : App.Loc.OptOrEnglish(SimulatorKey.ChoiceLabelKey(choice)) is { Length: > 0 } text ? text : choice;

    /// <summary>The developer tab's rows are named in the language where it has them, else in English.</summary>
    private static string Text(string key) => App.Loc.OptOrEnglish(key);

    /// <summary>
    /// Only a value other than the one shown counts: a text box reports the text it
    /// was given after the fact, and a slider reports its own clamping.
    /// </summary>
    private void OnEdited(Row row)
    {
        row.Unset = false;
        Moved?.Invoke(row.Key);
        if (Current(row) != row.Shown)
            Changed?.Invoke();
    }

    /// <summary>What the row of <paramref name="key"/> holds now, in the file's words; null for a key with no row.</summary>
    public string? ValueOf(string key) => Find(key) is { } row ? Current(row) : null;

    /// <summary>The row of <paramref name="key"/>, wherever it was put.</summary>
    public SettingRow? RowOf(string key) => Find(key)?.Setting;

    private Row? Find(string key) =>
        _rows.FirstOrDefault(row => string.Equals(row.Key.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The number a row holds once it says something: moved by the user, or read
    /// from a file that has the key. Null while it only shows the default, which
    /// the simulator may not share.
    /// </summary>
    public double? NumberIfSet(string key, SimulatorSettings settings)
    {
        var row = Find(key);
        if (row is null || row.Input is not Slider slider)
            return null;
        if (Current(row) == row.Shown && !settings.Extra.ContainsKey(row.Key.Key))
            return null;
        return slider.Value;
    }

    /// <summary>Labels in the current language; called again when it changes.</summary>
    public void UpdateTexts()
    {
        foreach (var (section, headerKey) in _sections)
            section.Header = HeaderOf(headerKey);

        foreach (var row in _rows)
        {
            string label = LabelOf(row.Key);
            row.Setting.Description = Text(row.Key.DescriptionKey);

            switch (row.Input)
            {
                case CheckBox box:
                    box.Content = label;
                    break;
                case TextBox text:
                    row.Setting.Label = label;
                    text.PlaceholderText = App.Loc["IniDefault"];
                    break;
                case ComboBox list:
                    row.Setting.Label = label;
                    foreach (var item in list.Items.OfType<ComboBoxItem>())
                        item.Content = ChoiceText(row.Key, item.Tag as string ?? string.Empty);
                    break;
                default:
                    row.Setting.Label = label;
                    UpdateValueText(row);
                    break;
            }
        }
    }

    /// <summary>
    /// The label of a key in the current language. A key the simulator describes itself has the label of its
    /// description to fall back on, in English, so a new parameter of the simulator shows at once, whatever
    /// the texts of the starter have of it yet; the others have all theirs.
    /// </summary>
    private static string LabelOf(SimulatorKey key) =>
        Text(key.LabelKey) is { Length: > 0 } named ? named : key.FallbackLabel ?? key.Key;

    /// <summary>
    /// The title of a section. One of the simulator's weather groups that the starter has no title for (a group the
    /// simulator has added) is titled by its name, capitalised, rather than by the key of a translation that is not there.
    /// </summary>
    private static string HeaderOf(string headerKey)
    {
        if (!headerKey.StartsWith(WeatherSchema.SectionPrefix, StringComparison.Ordinal))
            return App.Loc[headerKey];

        string own = App.Loc.OptOrEnglish(headerKey);
        if (own.Length > 0)
            return own;

        string group = headerKey[WeatherSchema.SectionPrefix.Length..].Replace('_', ' ');
        return group.Length == 0 ? headerKey : char.ToUpperInvariant(group[0]) + group[1..];
    }

    public void Apply(SimulatorSettings settings)
    {
        foreach (var row in _rows)
        {
            Put(row, row.Key.RawIn(settings));
            row.Shown = Current(row);
            row.Held = settings.Extra.ContainsKey(row.Key.Key);
            row.Unset = false;
        }
    }

    /// <param name="remember">
    /// Whether what is handed over counts as shown from now on: for the settings a
    /// save writes, not for a copy to try something on.
    /// </param>
    public void Capture(SimulatorSettings settings, bool remember)
    {
        foreach (var row in _rows)
        {
            string now = Current(row);
            if (row.Unset)
                settings.Extra.Remove(row.Key.Key);
            else if (now != row.Shown)
                settings.Extra[row.Key.Key] = now;
            else
                continue;

            if (remember)
            {
                row.Shown = now;
                row.Held = !row.Unset;
                row.Unset = false;
            }
        }
    }

    /// <summary>
    /// Puts <paramref name="raw"/> in the row of <paramref name="key"/> as an edit
    /// by hand would: what it shows stays what it showed, so a save writes it.
    /// </summary>
    public void Show(string key, string raw)
    {
        if (Find(key) is not { } row)
            return;
        row.Unset = false;
        Put(row, raw);
    }

    /// <summary>Puts a value already in the file in the row of <paramref name="key"/>: no edit, nothing to save.</summary>
    public void ShowSaved(string key, string raw)
    {
        if (Find(key) is not { } row)
            return;
        row.Unset = false;
        row.Shown = raw;
        Put(row, raw);
    }

    /// <summary>
    /// Puts the simulator's own value in the row of <paramref name="key"/>, as <see cref="Show"/> does. A key the
    /// simulator describes is not written with that value: a save takes it out of the file.
    /// </summary>
    public void ShowDefault(string key)
    {
        if (Find(key) is not { } row)
            return;
        Put(row, row.Key.Default);
        if (!row.Key.IsDescribed)
            return;
        row.Unset = true;
        // The row may show the same as before, and there is still a line to take out of the file.
        if (row.Held)
            Changed?.Invoke();
    }

    private static void Put(Row row, string raw)
    {
        switch (row.Input)
        {
            case CheckBox box:
                box.IsChecked = SimulatorKey.ParseToggle(raw);
                break;
            case Slider slider:
                slider.Value = Math.Clamp(row.Key.ParseNumber(raw), row.Key.Minimum, row.Key.Maximum);
                break;
            case TextBox text:
                text.Text = raw.Trim();
                break;
            case ComboBox list:
                int at = row.Key.ChoiceIndex(raw);
                list.SelectedIndex = at >= 0 ? at : row.Key.ChoiceIndex(row.Key.Default);
                break;
        }
    }

    private static string Current(Row row) => row.Input switch
    {
        CheckBox box => SimulatorKey.FormatToggle(box.IsChecked == true),
        Slider slider => row.Key.FormatNumber(slider.Value),
        TextBox text => (text.Text ?? string.Empty).Trim(),
        ComboBox { SelectedItem: ComboBoxItem { Tag: string word } } => word,
        _ => string.Empty
    };

    private static void UpdateValueText(Row row)
    {
        if (row.Input is not Slider slider)
            return;

        double value = slider.Value;
        row.Setting.ValueText = value == 0 && row.Key.ZeroIsOff
            ? App.Loc["RangeDisabled"]
            : value.ToString(NumberFormat(row.Key.Step), CultureInfo.CurrentCulture) + row.Key.Unit;
    }

    private static string NumberFormat(double step) =>
        step >= 1 ? "0" : step >= 0.1 ? "0.0" : step >= 0.01 ? "0.00" : step >= 0.001 ? "0.000" : "0.0000";
}
