using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace StarterNG.Controls;

/// <summary>
/// An overcast option above 1, where the simulator rains or, at 1 °C and below, snows:
/// named for what falls, light or not, in the starter's language.
/// </summary>
public class PrecipitationItem : ComboBoxItem
{
    public static readonly StyledProperty<bool> HeavyProperty =
        AvaloniaProperty.Register<PrecipitationItem, bool>(nameof(Heavy));

    public static readonly StyledProperty<bool> SnowProperty =
        AvaloniaProperty.Register<PrecipitationItem, bool>(nameof(Snow));

    public PrecipitationItem() => UpdateText();

    /// <summary>Rain or snow rather than light rain or light snow.</summary>
    public bool Heavy
    {
        get => GetValue(HeavyProperty);
        set => SetValue(HeavyProperty, value);
    }

    public bool Snow
    {
        get => GetValue(SnowProperty);
        set => SetValue(SnowProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(ComboBoxItem);

    /// <summary>The key of the text the option is named by.</summary>
    public string Key => (Snow ? "OvercastSnow" : "OvercastRain") + (Heavy ? "" : "Light");

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == HeavyProperty || change.Property == SnowProperty)
            UpdateText();
    }

    protected override void OnAttachedToLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        base.OnAttachedToLogicalTree(e);
        AppLanguage.Changed += UpdateText;
        UpdateText();
    }

    protected override void OnDetachedFromLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        AppLanguage.Changed -= UpdateText;
        base.OnDetachedFromLogicalTree(e);
    }

    private void UpdateText() => Content = AppLanguage.Text(Key);
}
