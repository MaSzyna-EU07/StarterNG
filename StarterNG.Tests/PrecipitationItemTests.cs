using Avalonia.Controls;
using StarterNG.Controls;

namespace StarterNG.Tests;

[Collection(AvaloniaControls.Name)]
public class PrecipitationItemTests
{
    // Shown in whatever language the tests run in: the key alone, or English once a test built the application.
    private static void ShowsText(string key, PrecipitationItem item)
    {
        Assert.Equal(key, item.Key);
        Assert.Equal(AppLanguage.Text(key), item.Content);
    }

    [Fact]
    public void Light_precipitation_is_light_rain_until_told_it_snows()
    {
        var item = new PrecipitationItem();

        ShowsText("OvercastRainLight", item);

        item.Snow = true;

        ShowsText("OvercastSnowLight", item);
    }

    [Fact]
    public void Heavy_precipitation_is_rain_or_snow()
    {
        var item = new PrecipitationItem { Heavy = true };

        ShowsText("OvercastRain", item);

        item.Snow = true;

        ShowsText("OvercastSnow", item);
    }

    [Fact]
    public void The_option_keeps_its_name_in_a_dropdown_and_out_of_it()
    {
        var item = new PrecipitationItem { Heavy = true, Snow = true };
        var combo = new ComboBox { Items = { item } };

        ShowsText("OvercastSnow", item);

        combo.Items.Remove(item);
        item.Snow = false;

        ShowsText("OvercastRain", item);
    }

    [Fact]
    public void In_a_window_the_option_looks_like_any_other_and_still_follows_the_temperature()
    {
        var item = new PrecipitationItem { Heavy = true };
        var combo = new ComboBox { Items = { new ComboBoxItem { Content = "Bezchmurnie" }, item } };
        var window = Controls.Show(combo, themed: true);

        combo.IsDropDownOpen = true;
        window.UpdateLayout();

        Assert.NotNull(item.Template);
        item.Snow = true;
        ShowsText("OvercastSnow", item);

        window.Close();
        item.Snow = false;
        ShowsText("OvercastRain", item);
    }
}
