using System.Runtime.InteropServices;
using StarterNG.Domain.Settings;
using StarterNG.Infrastructure;

namespace StarterNG.Tests;

/// <summary>What the starter reads out of the simulator's OpenAL library, asked of one made up here.</summary>
public class OpenAlProbeTests
{
    /// <summary>A library of plain functions, so nothing of the machine's sound is asked.</summary>
    private sealed class FakeLibrary : IDisposable
    {
        private readonly Dictionary<string, Delegate> _functions = new();
        private readonly List<IntPtr> _texts = new();

        public bool AllDevices = true;
        public bool DeviceOpens = true;
        public bool ContextOpens = true;
        public List<string> Calls { get; } = new();

        public FakeLibrary()
        {
            IntPtr devices = Text("Speakers\0Słuchawki\0"), oldList = Text("Generic Software\0");
            IntPtr[] profiles = [Text("Built-In HRTF"), Text("Default HRTF")];
            IntPtr[] resamplers = [Text("Nearest"), Text("Cubic")];
            _functions["alcIsExtensionPresent"] = new OpenAlLibrary.IsExtensionPresent((_, name) =>
                (byte)(AllDevices && Marshal.PtrToStringUTF8(name) == "ALC_ENUMERATE_ALL_EXT" ? 1 : 0));
            _functions["alcGetString"] = new OpenAlLibrary.GetString((_, name) =>
                name == OpenAlLibrary.AlcAllDevicesSpecifier ? devices : oldList);
            _functions["alcOpenDevice"] = new OpenAlLibrary.OpenDevice(_ => DeviceOpens ? 1 : 0);
            _functions["alcCloseDevice"] = new OpenAlLibrary.CloseDevice(_ => Called("close", 1));
            _functions["alcCreateContext"] = new OpenAlLibrary.CreateContext((_, _) => ContextOpens ? 2 : 0);
            _functions["alcMakeContextCurrent"] = new OpenAlLibrary.MakeContextCurrent(context => Called($"current {context}", 1));
            _functions["alcDestroyContext"] = new OpenAlLibrary.DestroyContext(_ => Called("destroy", 0));
            _functions["alcGetIntegerv"] = new OpenAlLibrary.GetDeviceInteger(
                (IntPtr _, int name, int _, out int value) => value = name == OpenAlLibrary.AlcNumHrtfSpecifiers ? profiles.Length : 0);
            _functions["alGetInteger"] = new OpenAlLibrary.GetInteger(_ => resamplers.Length);
            _functions["alcGetStringiSOFT"] = new OpenAlLibrary.GetDeviceStringAt((_, _, index) => profiles[index]);
            _functions["alGetStringiSOFT"] = new OpenAlLibrary.GetStringAt((_, index) => resamplers[index]);
        }

        public FakeLibrary Without(string function)
        {
            _functions.Remove(function);
            return this;
        }

        public AudioChoices Read() => OpenAlProbe.Read(name =>
            _functions.TryGetValue(name, out var function) ? Marshal.GetFunctionPointerForDelegate(function) : IntPtr.Zero);

        public void Dispose() => _texts.ForEach(Marshal.FreeCoTaskMem);

        private IntPtr Text(string text)
        {
            _texts.Add(Marshal.StringToCoTaskMemUTF8(text));
            return _texts[^1];
        }

        private byte Called(string call, byte result)
        {
            Calls.Add(call);
            return result;
        }
    }

    [Fact]
    public void The_devices_data_sets_and_resamplers_of_the_library_are_listed()
    {
        using var library = new FakeLibrary();

        var choices = library.Read();

        Assert.Equal(["Speakers", "Słuchawki"], choices.Devices);
        Assert.Equal(["Built-In HRTF", "Default HRTF"], choices.HrtfProfiles);
        Assert.Equal(["Nearest", "Cubic"], choices.Resamplers);
        Assert.Equal(["current 2", "current 0", "destroy", "close"], library.Calls);
    }

    [Fact]
    public void An_older_library_gives_what_it_can()
    {
        using var library = new FakeLibrary { AllDevices = false };

        var choices = library.Without("alcGetStringiSOFT").Without("alGetStringiSOFT").Read();

        Assert.Equal(["Generic Software"], choices.Devices);
        Assert.Empty(choices.HrtfProfiles);
        Assert.Empty(choices.Resamplers);
    }

    [Fact]
    public void Without_a_device_only_the_names_of_the_devices_are_known()
    {
        using var library = new FakeLibrary { DeviceOpens = false };

        var choices = library.Read();

        Assert.Equal(2, choices.Devices.Count);
        Assert.Empty(choices.HrtfProfiles);
        Assert.Empty(library.Calls);
    }

    [Fact]
    public void Without_a_context_the_resamplers_stay_unknown_and_the_device_is_closed()
    {
        using var library = new FakeLibrary { ContextOpens = false };

        var choices = library.Read();

        Assert.Equal(2, choices.HrtfProfiles.Count);
        Assert.Empty(choices.Resamplers);
        Assert.Equal(["close"], library.Calls);
    }

    [Fact]
    public void A_library_that_is_not_openal_gives_nothing()
    {
        using var library = new FakeLibrary();

        Assert.Same(AudioChoices.None, library.Without("alcOpenDevice").Read());
    }

    [Fact]
    public void No_list_and_an_empty_list_hold_no_names()
    {
        IntPtr empty = Marshal.StringToCoTaskMemUTF8("");
        try
        {
            Assert.Empty(OpenAlLibrary.NameList(IntPtr.Zero));
            Assert.Empty(OpenAlLibrary.NameList(empty));
        }
        finally
        {
            Marshal.FreeCoTaskMem(empty);
        }
    }

    // The simulator's own folder first; the system's library only on Linux, where the simulator uses it.
    [Theory]
    [InlineData(true, true, 5)]
    [InlineData(true, false, 5)]
    [InlineData(false, true, 7)]
    [InlineData(false, false, 0)]
    public void The_library_is_the_one_the_simulator_plays_through(bool inFolder, bool systemToo, int expected)
    {
        string own = Path.Combine("game", OpenAlProbe.LibraryFile);
        bool Load(string path, out IntPtr library)
        {
            library = path == own ? (inFolder ? 5 : 0) : 7;
            return library != IntPtr.Zero;
        }

        Assert.Equal(expected, OpenAlProbe.Load("game", systemToo, Load));
    }

    [Theory]
    [InlineData("Speakers (Realtek(R) Audio)", true, true)]
    [InlineData("Głośniki", true, false)]
    [InlineData("Динамики", false, false)]
    [InlineData("The \"big\" ones", false, false)]
    [InlineData("back\\slash", false, false)]
    public void Only_names_the_file_can_hold_are_offered(string name, bool device, bool plain)
    {
        Assert.Equal(device, AudioNames.FitsTheFile(name));
        Assert.Equal(plain, AudioNames.FitsAsPlainAscii(name));
    }

    [Theory]
    [InlineData("Cubic", "Cubic")]
    [InlineData("Built-In HRTF", "\"Built-In HRTF\"")]
    [InlineData("a;b", "\"a;b\"")]
    [InlineData("a\tb", "\"a\tb\"")]
    [InlineData("a//b", "\"a//b\"")]
    public void A_name_the_simulator_would_cut_goes_in_quotes(string name, string written) =>
        Assert.Equal(written, AudioNames.InTheFile(name));
}
