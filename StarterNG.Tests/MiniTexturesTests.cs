using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using StarterNG.Application;
using StarterNG.Infrastructure.Adapters;
using StarterNG.Tests.Fakes;
using StarterNG.Views;

namespace StarterNG.Tests;

/// <summary>The thumbnails as the pages show them: hand-drawn small ones and larger ones from the simulator.</summary>
[Collection(AvaloniaControls.Name)]
public class MiniTexturesTests
{
    private static WriteableBitmap Thumbnail(int height)
    {
        HeadlessDrawing.Ensure();
        return new WriteableBitmap(new PixelSize(80, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
    }

    [Theory]
    [InlineData(30, BitmapInterpolationMode.None)]
    [InlineData(45, BitmapInterpolationMode.None)]
    [InlineData(120, BitmapInterpolationMode.HighQuality)]
    public void Only_a_thumbnail_larger_than_the_hand_drawn_ones_is_smoothed(int height, BitmapInterpolationMode expected)
    {
        using var bitmap = Thumbnail(height);

        var image = MiniTextures.Sharp(new Image { Source = bitmap });

        Assert.Equal(expected, RenderOptions.GetBitmapInterpolationMode(image));
    }

    [Fact]
    public void An_image_given_another_thumbnail_follows_its_size()
    {
        using var small = Thumbnail(30);
        using var large = Thumbnail(120);
        var image = MiniTextures.Sharp(new Image { Source = small });

        image.Source = large;
        Assert.Equal(BitmapInterpolationMode.HighQuality, RenderOptions.GetBitmapInterpolationMode(image));

        image.Source = small;
        Assert.Equal(BitmapInterpolationMode.None, RenderOptions.GetBitmapInterpolationMode(image));
    }

    [Fact]
    public void A_thumbnail_drawn_since_shows_after_a_refresh()
    {
        HeadlessDrawing.Ensure();
        // The list of thumbnails comes from the fake disk, the images are read from the real one.
        string root = Directory.CreateTempSubdirectory("starterng-minis-").FullName;
        try
        {
            var files = new InMemoryFileSystem();
            var installation = new TestInstallation(files);
            var paths = new GamePaths(root);
            var index = AppServices.Initialize(paths, files, installation.Clock, installation.Environment).MiniTextures;
            var minis = new MiniTextures();
            Assert.Null(minis.Get("ep07", 32));

            string path = Path.Combine(paths.MiniTextures, "ep07.bmp");
            Directory.CreateDirectory(paths.MiniTextures);
            File.WriteAllText(path, "bitmap");
            files.WithFile(path, "bitmap");
            Assert.Null(minis.Get("ep07", 32));

            index.Refresh();

            var shown = minis.Get("ep07", 32);
            Assert.NotNull(shown);
            Assert.Same(shown, minis.Get("ep07", 32));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}