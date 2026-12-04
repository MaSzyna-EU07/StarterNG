using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;

namespace StarterNG.Infrastructure;

/// <summary>
/// On Windows the processor draws the starter's windows, and each frame is copied into its window
/// by GDI. Every way of the graphics card's failed on some machine: Avalonia's WinUI composition
/// visual left windows black on Windows 11 25H2, the Steam overlay drew its frame counter over a
/// window's own swap chain, and with DirectComposition the starter vanished a few seconds after its
/// window came up on a Windows 10 machine with a GTX 1650, without a word in its log. A frame copied
/// by GDI has no swap chain for an overlay to hook, and lists, text and pictures are no work for the
/// processor.
/// On X11 the graphics card draws, unless <see cref="Switch"/> asks the processor, for a machine on
/// which the window comes up empty. Each platform reads only its own options.
/// </summary>
public static class SoftwareRender
{
    public const string Switch = "--software-render";

    public static bool AskedIn(IEnumerable<string> args) =>
        args.Any(a => string.Equals(a, Switch, StringComparison.OrdinalIgnoreCase));

    public static Win32PlatformOptions Win32Options => new()
    {
        RenderingMode = new[] { Win32RenderingMode.Software },
        CompositionMode = new[] { Win32CompositionMode.RedirectionSurface }
    };

    public static X11PlatformOptions X11Options => new()
    {
        RenderingMode = new[] { X11RenderingMode.Software }
    };

    public static AppBuilder ApplyTo(AppBuilder builder, IEnumerable<string> args)
    {
        builder.With(Win32Options);
        return AskedIn(args) ? builder.With(X11Options) : builder;
    }
}
