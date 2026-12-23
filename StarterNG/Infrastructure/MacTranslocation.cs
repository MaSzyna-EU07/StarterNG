using System;
using System.Runtime.InteropServices;
using System.Text;

namespace StarterNG.Infrastructure;

/// <summary>
/// A downloaded Starter.app opened where it was unpacked runs from a copy the system makes elsewhere (app
/// translocation); the original, in the game folder, is asked of the system as the simulator's MaSzyna.app does.
/// </summary>
public static class MacTranslocation
{
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";

    /// <summary>Where the bundle at <paramref name="bundle"/> really is; the path itself unless it is a translocated copy.</summary>
    public static string Original(string bundle)
    {
        if (!OperatingSystem.IsMacOS() || !bundle.Contains("/AppTranslocation/", StringComparison.Ordinal))
            return bundle;

        try
        {
            byte[] path = Encoding.UTF8.GetBytes(bundle);
            IntPtr translocated = CFURLCreateFromFileSystemRepresentation(IntPtr.Zero, path, path.Length, 1);
            if (translocated == IntPtr.Zero)
                return bundle;

            IntPtr original = SecTranslocateCreateOriginalPathForURL(translocated, IntPtr.Zero);
            CFRelease(translocated);
            if (original == IntPtr.Zero)
                return bundle;

            byte[] buffer = new byte[4096];
            bool found = CFURLGetFileSystemRepresentation(original, 1, buffer, buffer.Length) != 0;
            CFRelease(original);
            return found ? Encoding.UTF8.GetString(buffer, 0, Array.IndexOf(buffer, (byte)0)) : bundle;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return bundle;
        }
    }

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFURLCreateFromFileSystemRepresentation(IntPtr allocator, byte[] buffer, nint length,
                                                                         byte isDirectory);

    [DllImport(CoreFoundation)]
    private static extern byte CFURLGetFileSystemRepresentation(IntPtr url, byte resolveAgainstBase, byte[] buffer,
                                                                nint length);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr value);

    // Exported by Security, though in no public header.
    [DllImport(Security)]
    private static extern IntPtr SecTranslocateCreateOriginalPathForURL(IntPtr translocated, IntPtr error);
}
