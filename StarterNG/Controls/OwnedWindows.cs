using System;
using Avalonia.Controls;

namespace StarterNG.Controls;

/// <summary>
/// Windows opened over another, once they have their owner. Avalonia says a window opened
/// (<see cref="Window.WindowOpenedEvent"/>) before it gives it its owner, so a window that
/// asked there whose it was always heard it had none and was taken for the main one; the
/// window's own <see cref="Window.Opened"/> comes once it has one.
/// </summary>
public static class OwnedWindows
{
    /// <summary>
    /// Calls <paramref name="opened"/> for every window over another as it opens, the main
    /// window and the splash, which have no owner, left out. A window may be named twice.
    /// </summary>
    public static void WhenOpened(Action<Window> opened) =>
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
        {
            if (window.Owner is not null)
            {
                opened(window);
                return;
            }

            void Once(object? sender, EventArgs e)
            {
                window.Opened -= Once;
                if (window.Owner is not null)
                    opened(window);
            }

            window.Opened += Once;
        });
}
