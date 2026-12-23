using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace StarterNG.Infrastructure;

/// <summary>What the simulator's OpenAL library offers for its sound settings.</summary>
public sealed record AudioChoices(IReadOnlyList<string> Devices, IReadOnlyList<string> HrtfProfiles, IReadOnlyList<string> Resamplers)
{
    public static AudioChoices None { get; } = new(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
}

/// <summary>
/// Asks the OpenAL library beside the simulator, the one it plays through, for the output devices,
/// the HRTF data sets and the resamplers. The data sets and the resamplers are known only with a
/// device open, so the default one is opened for a moment. An older library (OpenAL Soft before
/// 1.19 lists no resamplers), or none at all, gives what it can and empty lists for the rest.
/// </summary>
public static class OpenAlProbe
{
    /// <summary>The file of the library in the simulator's folder.</summary>
    public static string LibraryFile => OperatingSystem.IsWindows() ? "OpenAL32.dll" : "libopenal.so.1";

    public static AudioChoices Read(string gameFolder)
    {
        // The library stays loaded: OpenAL Soft keeps threads of its own, unloading it under them is not safe.
        IntPtr library = Load(gameFolder, OperatingSystem.IsLinux(), NativeLibrary.TryLoad);
        return library == IntPtr.Zero
            ? AudioChoices.None
            : Read(name => NativeLibrary.TryGetExport(library, name, out IntPtr address) ? address : IntPtr.Zero);
    }

    internal delegate bool Loader(string path, out IntPtr library);

    // The simulator on Linux plays through the system's library where its folder holds none.
    internal static IntPtr Load(string gameFolder, bool systemToo, Loader load)
    {
        if (load(Path.Combine(gameFolder, LibraryFile), out IntPtr library))
            return library;
        return systemToo && load(LibraryFile, out library) ? library : IntPtr.Zero;
    }

    /// <summary>Asks a library given by the addresses of its functions, zero for one it lacks.</summary>
    internal static AudioChoices Read(Func<string, IntPtr> export)
    {
        try
        {
            return new OpenAlLibrary(export).Choices();
        }
        catch (EntryPointNotFoundException)
        {
            return AudioChoices.None;
        }
    }
}

/// <summary>The functions of one OpenAL library; the extension ones are null where it lacks them.</summary>
internal sealed class OpenAlLibrary
{
    internal const int AlcDeviceSpecifier = 0x1005;
    internal const int AlcAllDevicesSpecifier = 0x1013;
    internal const int AlcNumHrtfSpecifiers = 0x1994;
    internal const int AlcHrtfSpecifier = 0x1995;
    internal const int AlNumResamplers = 0x1210;
    internal const int AlResamplerName = 0x1213;

    // Only plain numbers and addresses cross over, so NativeAOT compiles the calls ahead.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate byte IsExtensionPresent(IntPtr device, IntPtr name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate IntPtr GetString(IntPtr device, int name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate IntPtr OpenDevice(IntPtr name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate byte CloseDevice(IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate IntPtr CreateContext(IntPtr device, IntPtr attributes);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate byte MakeContextCurrent(IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void DestroyContext(IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void GetDeviceInteger(IntPtr device, int name, int size, out int value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int GetInteger(int name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate IntPtr GetDeviceStringAt(IntPtr device, int name, int index);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate IntPtr GetStringAt(int name, int index);

    private readonly IsExtensionPresent _isExtensionPresent;
    private readonly GetString _getString;
    private readonly OpenDevice _openDevice;
    private readonly CloseDevice _closeDevice;
    private readonly CreateContext _createContext;
    private readonly MakeContextCurrent _makeContextCurrent;
    private readonly DestroyContext _destroyContext;
    private readonly GetDeviceInteger _getDeviceInteger;
    private readonly GetInteger _getInteger;
    private readonly GetDeviceStringAt? _getDeviceStringAt;
    private readonly GetStringAt? _getStringAt;

    public OpenAlLibrary(Func<string, IntPtr> export)
    {
        _isExtensionPresent = Required<IsExtensionPresent>(export, "alcIsExtensionPresent");
        _getString = Required<GetString>(export, "alcGetString");
        _openDevice = Required<OpenDevice>(export, "alcOpenDevice");
        _closeDevice = Required<CloseDevice>(export, "alcCloseDevice");
        _createContext = Required<CreateContext>(export, "alcCreateContext");
        _makeContextCurrent = Required<MakeContextCurrent>(export, "alcMakeContextCurrent");
        _destroyContext = Required<DestroyContext>(export, "alcDestroyContext");
        _getDeviceInteger = Required<GetDeviceInteger>(export, "alcGetIntegerv");
        _getInteger = Required<GetInteger>(export, "alGetInteger");
        // OpenAL Soft exports its extension functions too.
        _getDeviceStringAt = Optional<GetDeviceStringAt>(export, "alcGetStringiSOFT");
        _getStringAt = Optional<GetStringAt>(export, "alGetStringiSOFT");
    }

    public AudioChoices Choices()
    {
        int deviceList = HasExtension("ALC_ENUMERATE_ALL_EXT") ? AlcAllDevicesSpecifier : AlcDeviceSpecifier;
        List<string> devices = NameList(_getString(IntPtr.Zero, deviceList));

        IntPtr device = _openDevice(IntPtr.Zero);
        if (device == IntPtr.Zero)
            return new AudioChoices(devices, Array.Empty<string>(), Array.Empty<string>());
        try
        {
            return new AudioChoices(devices, HrtfProfiles(device), Resamplers(device));
        }
        finally
        {
            _closeDevice(device);
        }
    }

    private static T? Optional<T>(Func<string, IntPtr> export, string name) where T : Delegate
    {
        IntPtr address = export(name);
        return address == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    private static T Required<T>(Func<string, IntPtr> export, string name) where T : Delegate =>
        Optional<T>(export, name) ?? throw new EntryPointNotFoundException(name);

    private bool HasExtension(string name)
    {
        IntPtr text = Marshal.StringToCoTaskMemUTF8(name);
        try
        {
            return _isExtensionPresent(IntPtr.Zero, text) != 0;
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }

    private List<string> HrtfProfiles(IntPtr device)
    {
        var names = new List<string>();
        if (_getDeviceStringAt == null)
            return names;
        _getDeviceInteger(device, AlcNumHrtfSpecifiers, 1, out int count);
        for (int index = 0; index < count; index++)
            names.Add(Utf8(_getDeviceStringAt(device, AlcHrtfSpecifier, index)));
        return names;
    }

    private List<string> Resamplers(IntPtr device)
    {
        var names = new List<string>();
        if (_getStringAt == null)
            return names;
        IntPtr context = _createContext(device, IntPtr.Zero);
        if (context == IntPtr.Zero)
            return names;
        try
        {
            _makeContextCurrent(context);
            int count = _getInteger(AlNumResamplers);
            for (int index = 0; index < count; index++)
                names.Add(Utf8(_getStringAt(AlResamplerName, index)));
        }
        finally
        {
            _makeContextCurrent(IntPtr.Zero);
            _destroyContext(context);
        }
        return names;
    }

    private static string Utf8(IntPtr text) => Marshal.PtrToStringUTF8(text) ?? "";

    /// <summary>A list of null-terminated names ending with an empty one, as OpenAL gives the devices.</summary>
    internal static List<string> NameList(IntPtr list)
    {
        var names = new List<string>();
        if (list == IntPtr.Zero)
            return names;
        while (Marshal.ReadByte(list) != 0)
        {
            names.Add(Utf8(list));
            while (Marshal.ReadByte(list) != 0)
                list += 1;
            list += 1;
        }
        return names;
    }
}
