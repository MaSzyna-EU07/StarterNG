using System;
using System.Globalization;

namespace StarterNG.Domain.Settings;

/// <summary>The part of a cab screen's picture a window shows, as fractions of it from its top left corner.</summary>
public readonly record struct ScreenPart(double Left, double Top, double Width, double Height)
{
    /// <summary>The smallest side of a part: the simulator divides by it.</summary>
    public const double Smallest = 0.01;

    public static readonly ScreenPart Whole = new(0, 0, 1, 1);

    /// <summary>The same part inside the picture, no smaller than <see cref="Smallest"/>.</summary>
    public ScreenPart Inside()
    {
        double width = Math.Clamp(Width, Smallest, 1), height = Math.Clamp(Height, Smallest, 1);
        return new ScreenPart(Math.Clamp(Left, 0, 1 - width), Math.Clamp(Top, 0, 1 - height), width, height);
    }

    /// <summary>The same part, as near as the numbers of eu07.ini tell them apart.</summary>
    public bool IsNear(ScreenPart other) =>
        Math.Abs(Left - other.Left) < 0.002 && Math.Abs(Top - other.Top) < 0.002 &&
        Math.Abs(Width - other.Width) < 0.002 && Math.Abs(Height - other.Height) < 0.002;
}

/// <summary>
/// A window the simulator shows a cab screen in: a python.viewport line of eu07.ini. The simulator opens it in a vehicle
/// with that screen and passes over it in any other, so the lines of all vehicles stand in the file together.
/// </summary>
/// <param name="Surface">The screen's script with its folder, as the simulator puts them together ("dynamic/pkp/ep09_v1/x").</param>
/// <param name="Monitor">The monitor the window fills, as <see cref="Infrastructure.DisplayMonitor.Id"/>, or <see cref="FreeWindow"/>.</param>
public sealed record ScreenWindow(string Surface, string Monitor, int Width, int Height, ScreenPart Part)
{
    public const string Key = "python.viewport";

    /// <summary>In place of a monitor: a window on the desktop, to be moved and resized.</summary>
    public const string FreeWindow = "window";

    public bool IsFree => Monitor == FreeWindow;

    /// <summary>The value of a line of the key; null for one the simulator would not read as a window.</summary>
    public static ScreenWindow? Parse(string value)
    {
        var words = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length != 8)
            return null;

        var numbers = new double[6];
        for (int i = 0; i < numbers.Length; i++)
            if (!double.TryParse(words[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]) ||
                !double.IsFinite(numbers[i]))
                return null;

        var (offsetX, offsetY, scaleX, scaleY) = (numbers[2], numbers[3], numbers[4], numbers[5]);
        if (numbers[0] is < 1 or > 32767 || numbers[1] is < 1 or > 32767 || scaleX <= 0 || scaleY <= 0)
            return null;

        // The simulator shows from offset / scale on, 1 / scale of the picture, and counts its height from the bottom
        // (python_screen_viewer, texturewindow.vert).
        double width = 1 / scaleX, height = 1 / scaleY;
        return new ScreenWindow(words[0], words[1], (int)numbers[0], (int)numbers[1],
                                new ScreenPart(offsetX * width, 1 - (offsetY + 1) * height, width, height));
    }

    public string ToValue()
    {
        var part = Part.Inside();
        return string.Join(' ', Surface, Monitor, Width.ToString(CultureInfo.InvariantCulture),
                           Height.ToString(CultureInfo.InvariantCulture),
                           Number(part.Left / part.Width), Number((1 - part.Top - part.Height) / part.Height),
                           Number(1 / part.Width), Number(1 / part.Height));
    }

    // Below the last digit written, the difference of two sides that meet is no offset.
    private static string Number(double value) =>
        Math.Max(0, Math.Round(value, 5)).ToString("0.#####", CultureInfo.InvariantCulture);
}
