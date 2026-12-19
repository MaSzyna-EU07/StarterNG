using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using StarterNG.Application;
using StarterNG.Views;

namespace StarterNG.Tests;

/// <summary>The stand-in of a vehicle with no thumbnail, and the list of classes of the depot.</summary>
[Collection(AvaloniaControls.Name)]
public class DepotMissingVehicleTests
{
    [Fact]
    public void The_stand_in_says_the_vehicle_has_no_thumbnail_then_names_its_texture()
    {
        var visual = MiniTextures.MissingVisual("ep07/ep07-001", 30);

        string expected = $"{App.Loc["MissingMini"]}\nep07/ep07-001";
        Assert.Equal(expected, ToolTip.GetTip(visual));
        Assert.Equal(expected, AutomationProperties.GetName(visual));
    }

    [Fact]
    public void The_stand_in_of_a_vehicle_not_installed_says_so()
    {
        var visual = MiniTextures.MissingVisual(null, 30, installed: false);

        Assert.Equal(App.Loc["MissingVehicle"], ToolTip.GetTip(visual));
        Assert.Equal(App.Loc["MissingVehicle"], AutomationProperties.GetName(visual));
    }

    [Fact]
    public void The_open_list_of_classes_is_no_wider_than_its_box()
    {
        var wide = new Border { Width = 900, Height = 30 };
        var combo = new ComboBox { Width = 200, Items = { new ComboBoxItem { Content = wide } } };
        var window = Controls.Show(combo, themed: true);
        combo.IsDropDownOpen = true;
        window.UpdateLayout();

        VehicleBrowser.KeepDropDownToBoxWidth(combo);

        var list = combo.GetVisualDescendants().OfType<Popup>().First().Child;
        Assert.NotNull(list);
        Assert.Equal(combo.Bounds.Width, list.MaxWidth);
        window.Close();
    }
}
