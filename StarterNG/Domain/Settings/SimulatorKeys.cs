using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace StarterNG.Domain.Settings;

public enum SimulatorKeyKind { Toggle, Number, Text }

/// <summary>
/// An eu07.ini key the simulator reads that needs no logic of the starter's own:
/// a switch, a number or a word, shown as one row of the settings. The default
/// is the simulator's own, from Globals.h, used while the file does not carry
/// the key.
/// </summary>
/// <param name="FallbackLabel">
/// The label to show where the language has none of its own: set for the keys the
/// simulator describes itself (<see cref="WeatherSchema"/>), whose texts the starter
/// may not have yet. The keys the starter knows by name go by the translations alone.
/// </param>
public sealed record SimulatorKey(
    string Key,
    SimulatorKeyKind Kind,
    string Default,
    string Category,
    string Section,
    double Minimum = 0,
    double Maximum = 0,
    double Step = 1,
    string Unit = "",
    bool ZeroIsOff = false,
    int Repeat = 1,
    string? FallbackLabel = null)
{
    /// <summary>The label's translation key; the explanation's adds "Desc".</summary>
    public string LabelKey => "Ini." + Key;

    public string DescriptionKey => LabelKey + ".Desc";

    public static bool ParseToggle(string raw) =>
        FirstToken(raw).ToLowerInvariant() is "yes" or "true" or "1" or "tak";

    public static string FormatToggle(bool value) => value ? "yes" : "no";

    /// <summary>The key's value in <paramref name="s"/>, in the file's words: what is set, or else the default.</summary>
    public string RawIn(SimulatorSettings s) => s.Extra.TryGetValue(Key, out string? raw) ? raw : Default;

    public double ParseNumber(string raw) =>
        double.TryParse(FirstToken(raw), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            ? value
            : double.Parse(Default, CultureInfo.InvariantCulture);

    /// <summary>
    /// Shake has a factor per axis; the row moves them together, so a number is
    /// written as many times as the key takes it.
    /// </summary>
    public string FormatNumber(double value)
    {
        string one = value.ToString("0.####", CultureInfo.InvariantCulture);
        return Repeat <= 1 ? one : string.Join(' ', Enumerable.Repeat(one, Repeat));
    }

    private static string FirstToken(string raw)
    {
        var tokens = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return tokens.Length > 0 ? tokens[0] : string.Empty;
    }
}

public static class SimulatorKeys
{
    /// <summary>
    /// The keys a player sees in the standard mode, which has what the old starter had. It had
    /// none of these: they are all for the advanced mode.
    /// </summary>
    public static readonly IReadOnlySet<string> Standard = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public const string General = "general";
    public const string Graphics = "graphics";
    public const string Sound = "sound";
    public const string Physics = "physics";
    public const string Advanced = "advanced";

    private static SimulatorKey Toggle(string key, bool value, string category, string section) =>
        new(key, SimulatorKeyKind.Toggle, SimulatorKey.FormatToggle(value), category, section);

    private static SimulatorKey Number(string key, double value, string category, string section,
                                       double min, double max, double step, string unit = "",
                                       bool zeroIsOff = false, int repeat = 1) =>
        new(key, SimulatorKeyKind.Number, value.ToString(CultureInfo.InvariantCulture), category, section,
            min, max, step, unit, zeroIsOff, repeat);

    private static SimulatorKey Text(string key, string category, string section) =>
        new(key, SimulatorKeyKind.Text, string.Empty, category, section);

    public static SimulatorKey Named(string key) => All.First(k => k.Key == key);

    private static readonly SimulatorKey[] BuiltIn =
    {
        Number("ui.scale", 1, General, "IniSectionInterface", 0.5, 3, 0.05, "×"),
        Number("ui.fontsize", 13, General, "IniSectionInterface", 8, 32, 1, " px"),
        Number("ui.bg.opacity", 0.94, General, "IniSectionInterface", 0.1, 1, 0.05),
        Toggle("gui.defaultwindows", true, General, "IniSectionInterface"),
        Toggle("gui.trainingdefault", false, General, "IniSectionInterface"),
        Toggle("gui.showtranscripts", true, General, "IniSectionInterface"),
        Toggle("loadinglog", false, General, "IniSectionInterface"),
        Toggle("captureonstart", true, General, "IniSectionInterface"),
        Toggle("mousecontrol", true, General, "IniSectionInterface"),
        Text("screenshotsdir", General, "IniSectionInterface"),

        Number("basedrawrange", 2500, Graphics, "IniSectionRanges", 500, 10000, 250, " m"),
        Number("heightbase", 1, Graphics, "IniSectionRanges", 0.5, 3, 0.05, "×"),
        Number("targetfps", 0, Graphics, "IniSectionRanges", 0, 240, 5, " FPS", zeroIsOff: true),
        Number("sleeperdistance", 250, Graphics, "IniSectionRanges", 0, 1000, 50, " m", zeroIsOff: true),
        Number("gfx.reflections.range_instances", 750, Graphics, "IniSectionRanges", 0, 3000, 50, " m"),
        Number("gfx.reflections.range_vehicles", 250, Graphics, "IniSectionRanges", 0, 2000, 50, " m"),
        Toggle("gfx.textures.streaming", false, Graphics, "IniSectionRanges"),
        Number("gfx.textures.releasedistance", 0, Graphics, "IniSectionRanges", 0, 10, 0.5, "×", zeroIsOff: true),
        Toggle("skyenabled", true, Graphics, "IniSectionRanges"),
        Toggle("rendercab", true, Graphics, "IniSectionRanges"),
        Number("gfx.postfx.motionblur.shutter", 0.01, Graphics, "IniSectionRanges", 0.001, 0.1, 0.001, " s"),
        Number("python.fpslimit", 100, Graphics, "IniSectionRanges", 5, 200, 5, " FPS"),
        Toggle("python.vsync", true, Graphics, "IniSectionRanges"),
        Toggle("python.displaywindows", false, Graphics, "IniSectionRanges"),
        Toggle("newaircouplers", true, Graphics, "IniSectionRanges"),
        Toggle("smoothtraction", true, Graphics, "IniSectionRanges"),

        Number("sound.maxsources", 30, Sound, "IniSectionAudio", 8, 256, 8),
        Toggle("sound.asyncload", false, Sound, "IniSectionAudio"),

        Toggle("loadtraction", true, Physics, "IniSectionPhysics"),
        Toggle("rollfix", true, Physics, "IniSectionPhysics"),
        Number("shakefactor", 1, Physics, "IniSectionPhysics", 0, 3, 0.1, "×", repeat: 3),
        Toggle("map.manualswitchcontrol", false, Physics, "IniSectionPhysics"),
        Number("map.highlightdistance", 3000, Physics, "IniSectionPhysics", 0, 10000, 250, " m", zeroIsOff: true),

        Toggle("showsystemconsole", false, Advanced, "IniSectionConsole"),
    };

    private static IReadOnlyList<SimulatorKey> _all = BuiltIn;

    /// <summary>
    /// Every key with a row of its own: those above, then the ones the simulator describes
    /// (<see cref="Register"/>). Everything that reads, writes or shows the keys goes through this list.
    /// </summary>
    public static IReadOnlyList<SimulatorKey> All => _all;

    /// <summary>
    /// Sets the keys a simulator describes itself, after the built-in ones, replacing those set before: the
    /// description is read once, as the starter starts. A key that is built in, or listed twice, is kept once.
    /// </summary>
    public static void Register(IEnumerable<SimulatorKey> described)
    {
        var known = new HashSet<string>(BuiltIn.Select(key => key.Key), StringComparer.OrdinalIgnoreCase);
        var all = new List<SimulatorKey>(BuiltIn);
        foreach (var key in described)
            if (known.Add(key.Key))
                all.Add(key);
        _all = all;
    }
}
