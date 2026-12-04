using Avalonia;
using StarterNG.Infrastructure;

namespace StarterNG.Tests;

public class WindowSurfacesTests
{
    [Fact]
    public void Windows_draws_into_a_directcomposition_surface_and_never_through_winui_composition()
    {
        var options = WindowSurfaces.Win32Options;

        Assert.Equal(Win32CompositionMode.DirectComposition, options.CompositionMode.First());
        Assert.DoesNotContain(Win32CompositionMode.WinUIComposition, options.CompositionMode);
    }

    [Fact]
    public void The_window_surface_is_only_the_fallback()
    {
        // There ANGLE presents through a swap chain, and the Steam overlay draws over it.
        Assert.Equal(Win32CompositionMode.RedirectionSurface, WindowSurfaces.Win32Options.CompositionMode.Last());
    }

    [Fact]
    public void No_swap_chain_of_its_own_is_asked_for()
    {
        Assert.DoesNotContain(Win32CompositionMode.LowLatencyDxgiSwapChain, WindowSurfaces.Win32Options.CompositionMode);
    }

    [Fact]
    public void The_graphics_card_still_draws()
    {
        Assert.Equal(new Win32PlatformOptions().RenderingMode, WindowSurfaces.Win32Options.RenderingMode);
        Assert.Contains(Win32RenderingMode.AngleEgl, WindowSurfaces.Win32Options.RenderingMode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_options_go_to_the_same_builder_with_or_without_the_processor(bool softwareRender)
    {
        var builder = AppBuilder.Configure<Avalonia.Application>();

        Assert.Same(builder, WindowSurfaces.ApplyTo(builder, softwareRender));
    }
}
