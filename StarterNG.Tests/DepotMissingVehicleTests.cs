using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Avalonia.Input;
using Avalonia.LogicalTree;
using StarterNG.Application;
using StarterNG.Classes;
using StarterNG.Domain;
using StarterNG.Domain.Vehicles;
using StarterNG.Tests.Fakes;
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
    public void The_stand_in_of_a_vehicle_not_in_the_list_says_so()
    {
        var visual = MiniTextures.MissingVisual(null, 30, listed: false);

        Assert.Equal(App.Loc["MissingVehicle"], ToolTip.GetTip(visual));
        Assert.Equal(App.Loc["MissingVehicle"], AutomationProperties.GetName(visual));
    }

    [Fact]
    public void A_vehicle_not_in_the_list_reads_the_same_in_the_list_of_consists()
    {
        var installation = new TestInstallation();
        if (AppServices.CurrentOrNull is null)
            AppServices.Initialize(installation.Paths, installation.Files, installation.Clock, installation.Environment);
        var trainset = new Trainset("trainset a tor 0 0\n" +
                                    "node -1 0 v1 dynamic pkp\\b111 by_hand-99 b111 0 nobody 3 0 enddynamic\n" +
                                    "endtrainset\n");

        var row = TrainsetRow.Build(trainset);

        string expected = $"{App.Loc["MissingVehicle"]}\nby_hand-99";
        Assert.Contains(row.GetLogicalDescendants().OfType<Control>(), c => Equals(ToolTip.GetTip(c), expected));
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

    [Fact]
    public void A_card_of_an_installed_vehicle_with_no_thumbnail_shows_the_stand_in()
    {
        var installation = new TestInstallation(new InMemoryFileSystem()
            .WithFile(TestInstallation.At("dynamic", "pkp", "b111", "textures.txt"),
                      "!=b\nb111-01.mat=b111,B111"));
        if (AppServices.CurrentOrNull is null)
            AppServices.Initialize(installation.Paths, installation.Files, installation.Clock, installation.Environment);
        installation.Vehicles.Load(installation.Library.Vehicles);
        var catalog = installation.Library.Vehicles;
        var info = new VehicleInfo(catalog, installation.Physics);
        var consist = new Consist(catalog, info);
        var item = new ConsistItem
        {
            Cars = new List<Dynamic> { consist.MakeDynamic(catalog.TextureForSkin("b111-01")!, null) }
        };
        consist.Insert(0, item);
        var cards = new VehicleCards(new StackPanel(), catalog, consist, new Cargo(info, new Random(1)),
                                     new MiniTextures(), new Cursor(StandardCursorType.Hand),
                                     () => { }, () => { }, _ => { }, (_, _) => { });

        var card = cards.BuildCard(item, 0);

        string expected = $"{App.Loc["MissingMini"]}\nb111-01";
        Assert.Contains(card.GetLogicalDescendants().OfType<Control>(),
                        c => Equals(ToolTip.GetTip(c), expected));
    }
}
