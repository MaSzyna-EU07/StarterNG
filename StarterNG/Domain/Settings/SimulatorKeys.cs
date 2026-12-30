using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace StarterNG.Domain.Settings;

public enum SimulatorKeyKind { Toggle, Number, Text, Choice }

/// <summary>
/// An eu07.ini key the simulator reads that needs no logic of the starter's own:
/// a switch, a number, a word or one of a few words, shown as one row of the settings.
/// The default is the simulator's own, from Globals.h, used while the file does not
/// carry the key - but for a key the starter <see cref="Writes"/>, where it is the
/// starter's own: the faster choice the simulator does not make by itself.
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
    bool Writes = false,
    IReadOnlyList<string>? Choices = null,
    string? FallbackLabel = null)
{
    /// <summary>The label's translation key; the explanation's adds "Desc".</summary>
    public string LabelKey => "Ini." + Key;

    public string DescriptionKey => LabelKey + ".Desc";

    /// <summary>
    /// A key the simulator describes itself (<see cref="WeatherSchema"/>). The starter has no value of its own for
    /// it: put back to the default, it leaves eu07.ini, so the simulator goes by its own.
    /// </summary>
    public bool IsDescribed => FallbackLabel is not null;

    public static bool ParseToggle(string raw) =>
        FirstToken(raw).ToLowerInvariant() is "yes" or "true" or "1" or "tak";

    public static string FormatToggle(bool value) => value ? "yes" : "no";

    /// <summary>The words of a level the simulator takes for 0 to 3 as well.</summary>
    public static readonly IReadOnlyList<string> Levels = new[] { "no", "low", "medium", "high" };

    /// <summary>
    /// Where <paramref name="raw"/> stands among the <see cref="Choices"/>: its word, or the number the simulator
    /// takes for a level (gfx.ssr 2 is medium); -1 for one it is not.
    /// </summary>
    public int ChoiceIndex(string raw)
    {
        if (Choices is null)
            return -1;
        string word = FirstToken(raw);
        for (int i = 0; i < Choices.Count; i++)
            if (string.Equals(Choices[i], word, StringComparison.OrdinalIgnoreCase))
                return i;
        // The other words the simulator takes for one of them (couplerphysics true, physics.derailment no).
        string? alias = word.ToLowerInvariant() switch
        {
            "true" or "1" => "yes",
            "no" => "off",
            _ => null
        };
        if (alias is not null)
            for (int i = 0; i < Choices.Count; i++)
                if (string.Equals(Choices[i], alias, StringComparison.Ordinal))
                    return i;
        if (ReferenceEquals(Choices, Levels) &&
            int.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out int level) &&
            level >= 0 && level < Choices.Count)
            return level;
        return -1;
    }

    /// <summary>The label's translation key of the word <paramref name="choice"/>.</summary>
    public static string ChoiceLabelKey(string choice) => "Choice." + choice;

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
    /// The keys a player sees in the standard mode. The rest are the developer tab's, which only the advanced
    /// mode shows: a player in the standard mode has them at their defaults, the fast choice.
    /// </summary>
    public static readonly IReadOnlySet<string> Standard = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "treegenx.translucency",
        "treegenx.classic",
        "treegenx.lodfade",
        "gfx.wind.gusts",
        "treegenx.detail",
        "gfx.retina",
        "ui.scale",
        "treegenx.wind",
        "gfx.grass.classic",
        "gfx.grass.ground",
        "gfx.grass.far",
        "gfx.grass.light",
        "couplerphysics", "physics.derailment", "physics.collisions", "physics.trackbuckling", "deer",
        // the main switch of the weather, described by the simulator; its parameters are the developer tab's
        WeatherSchema.KeyRoot
    };

    public const string General = "general";
    public const string Graphics = "graphics";
    public const string Sound = "sound";
    public const string Physics = "physics";
    public const string Advanced = "advanced";

    public const string RendererSection = "IniSectionRenderer";
    public const string QualitySection = "IniSectionQuality";
    public const string PerformanceSection = "IniSectionPerformance";
    public const string LogsSection = "IniSectionLogs";

    private static SimulatorKey Toggle(string key, bool value, string category, string section, bool writes = false) =>
        new(key, SimulatorKeyKind.Toggle, SimulatorKey.FormatToggle(value), category, section, Writes: writes);

    private static SimulatorKey Number(string key, double value, string category, string section,
                                       double min, double max, double step, string unit = "",
                                       bool zeroIsOff = false, int repeat = 1) =>
        new(key, SimulatorKeyKind.Number, value.ToString(CultureInfo.InvariantCulture), category, section,
            min, max, step, unit, zeroIsOff, repeat);

    private static SimulatorKey Text(string key, string category, string section, string value = "") =>
        new(key, SimulatorKeyKind.Text, value, category, section);

    private static SimulatorKey Choice(string key, string value, string section, IReadOnlyList<string>? choices = null,
                                       string category = Advanced) =>
        new(key, SimulatorKeyKind.Choice, value, category, section, Choices: choices ?? SimulatorKey.Levels);

    public const string RealismSection = "RealismSection";

    public static SimulatorKey Named(string key) => All.First(k => k.Key == key);

    private static readonly SimulatorKey[] BuiltIn =
    {
        Number("ui.scale", 1, General, "IniSectionInterface", 0.5, 3, 0.05, "×"),
        Number("ui.fontsize", 13, Advanced, "IniSectionInterface", 8, 32, 1, " px"),
        Number("ui.bg.opacity", 0.94, Advanced, "IniSectionInterface", 0.1, 1, 0.05),
        Toggle("gui.defaultwindows", true, Advanced, "IniSectionInterface"),
        Toggle("gui.trainingdefault", false, Advanced, "IniSectionInterface"),
        Toggle("gui.showtranscripts", true, Advanced, "IniSectionInterface"),
        Toggle("captureonstart", true, Advanced, "IniSectionInterface"),
        Toggle("mousecontrol", true, Advanced, "IniSectionInterface"),
        Text("screenshotsdir", Advanced, "IniSectionInterface"),

        // The renderer: what only Vulkan reads, and the shaders of either.
        Text("gfx.vulkan.device", Advanced, RendererSection),
        Toggle("gfx.vulkan.renderthread", true, Advanced, RendererSection),
        Number("gfx.threads", 0, Advanced, RendererSection, 0, 64, 1, zeroIsOff: true),
        Toggle("gfx.vulkan.asyncresources", true, Advanced, RendererSection),
        Toggle("gfx.vulkan.parallelpasses", true, Advanced, RendererSection),
        Toggle("gfx.vulkan.parallelmodels", true, Advanced, RendererSection),
        Toggle("gfx.vulkan.asynccompute", false, Advanced, RendererSection),
        Number("gfx.vulkan.framesinflight", 2, Advanced, RendererSection, 2, 3, 1),
        Toggle("gfx.shaders.binaries", true, Advanced, RendererSection),

        // The parts of the picture of the OpenGL 4.6 and Vulkan renderers the levels set, one by one.
        Choice("gfx.shading", "full", QualitySection, new[] { "simple", "full" }),
        // OpenGL only.
        Choice("gfx.format.color", "rgb16f", QualitySection, new[] { "rgb8", "r11f_g11f_b10f", "rgb16f", "rgb32f" }),
        Number("gfx.shadow.smallcasters", 0, Advanced, QualitySection, 0, 16, 1, " px", zeroIsOff: true),
        Choice("gfx.lights.shadows", "medium", QualitySection),
        Choice("gfx.contactshadows", "no", QualitySection),
        Toggle("treegenx.wind", true, Graphics, QualitySection),
        Toggle("gfx.shadow.sdsm", false, Advanced, QualitySection),
        Choice("gfx.ssr", "medium", QualitySection),
        Toggle("gfx.raytracing", false, Advanced, QualitySection),
        Number("gfx.raytracing.range", 500, Advanced, QualitySection, 10, 5000, 10, " m"),
        Choice("gfx.cabprobe", "medium", QualitySection),
        Toggle("gfx.envmap.ggx", true, Advanced, QualitySection),
        Toggle("gfx.water.realistic", false, Advanced, QualitySection),
        Toggle("treegenx.classic", false, Graphics, QualitySection),
        Toggle("treegenx.shadowlod", false, Advanced, QualitySection),
        Toggle("treegenx.lodfade", false, Graphics, QualitySection),
        Toggle("gfx.wind.gusts", false, Graphics, QualitySection),
        Toggle("treegenx.detail", false, Graphics, QualitySection),
        Toggle("gfx.retina", true, Graphics, QualitySection),
        Choice("gfx.postfx.ao", "gtao", QualitySection, new[] { "no", "ssao", "gtao" }),
        // Directions and steps in each.
        Text("gfx.postfx.ao.quality", Advanced, QualitySection, "3 4"),
        Toggle("gfx.postfx.ao.lighting", true, Advanced, QualitySection),
        Choice("gfx.skyvisibility", "medium", QualitySection),
        Choice("gfx.fog", "volumetric", QualitySection, new[] { "analytic", "volumetric" }),
        Choice("gfx.fog.quality", "medium", QualitySection, new[] { "low", "medium", "high", "ultra" }),
        Choice("gfx.clouds", "medium", QualitySection, new[] { "no", "low", "medium", "high", "ultra" }),
        Toggle("gfx.postfx.bloom", true, Advanced, QualitySection),
        Toggle("treegenx.translucency", false, Graphics, QualitySection),
        Toggle("gfx.grass", true, Advanced, QualitySection),
        Number("gfx.grass.distance", 60, Advanced, QualitySection, 5, 500, 5, " m"),
        Number("gfx.grass.fadedistance", 70, Advanced, QualitySection, 5, 600, 5, " m"),
        Number("gfx.grass.density", 1, Advanced, QualitySection, 0, 4, 0.25, "×"),
        Toggle("gfx.grass.classic", false, Graphics, QualitySection),
        Toggle("gfx.grass.ground", false, Graphics, QualitySection),
        Toggle("gfx.grass.far", false, Graphics, QualitySection),
        Toggle("gfx.grass.light", false, Graphics, QualitySection),
        Number("gfx.precipitation.particles", 65536, Advanced, QualitySection, 0, 262144, 4096),
        Choice("gfx.dlss.preset", "default", QualitySection, new[] { "default", "j", "k", "l", "m" }),
        Choice("gfx.framegeneration", "off", QualitySection, new[] { "off", "x2", "x3", "x4" }),
        Choice("gfx.reflex", "off", QualitySection, new[] { "off", "on", "boost" }),

        Number("basedrawrange", 2500, Advanced, "IniSectionRanges", 500, 10000, 250, " m"),
        Number("heightbase", 1, Advanced, "IniSectionRanges", 0.5, 3, 0.05, "×"),
        Number("targetfps", 0, Advanced, "IniSectionRanges", 0, 240, 5, " FPS", zeroIsOff: true),
        Number("sleeperdistance", 250, Advanced, "IniSectionRanges", 0, 1000, 50, " m", zeroIsOff: true),
        Number("gfx.reflections.range_instances", 750, Advanced, "IniSectionRanges", 0, 3000, 50, " m"),
        Number("gfx.reflections.range_vehicles", 250, Advanced, "IniSectionRanges", 0, 2000, 50, " m"),
        Toggle("rendercab", true, Advanced, "IniSectionRanges"),
        Number("gfx.postfx.motionblur.shutter", 0.01, Advanced, "IniSectionRanges", 0.001, 0.1, 0.001, " s"),
        Number("python.fpslimit", 100, Advanced, "IniSectionRanges", 5, 200, 5, " FPS"),
        Toggle("python.vsync", true, Advanced, "IniSectionRanges"),
        Toggle("python.displaywindows", false, Advanced, "IniSectionRanges"),
        Toggle("newaircouplers", true, Advanced, "IniSectionRanges"),

        // What makes the simulator faster at no cost to the picture. Where the simulator's own default is the
        // slower one, the starter writes its own: the standard mode keeps them all on.
        Toggle("gfx.gpucull", true, Advanced, PerformanceSection, writes: true),
        Toggle("gfx.gpucull.occlusion", true, Advanced, PerformanceSection),
        Toggle("gfx.depthprepass", true, Advanced, PerformanceSection),
        Toggle("gfx.depthprepass.scene", true, Advanced, PerformanceSection, writes: true),
        Toggle("gfx.textures.streaming", true, Advanced, PerformanceSection, writes: true),
        Number("gfx.textures.releasedistance", 0, Advanced, PerformanceSection, 0, 10, 0.5, "×", zeroIsOff: true),
        Toggle("sound.asyncload", true, Advanced, PerformanceSection, writes: true),
        Toggle("models.asyncload", true, Advanced, PerformanceSection, writes: true),
        Toggle("physics.sleepheld", true, Advanced, PerformanceSection, writes: true),
        Toggle("physics.roadlod", true, Advanced, PerformanceSection, writes: true),
        Toggle("performance.multithreading", true, Advanced, PerformanceSection),
        Toggle("file.binary.terrain", true, Advanced, PerformanceSection),
        Toggle("gfx.smoke.gpu", true, Advanced, PerformanceSection),
        Toggle("gfx.weather.occlusion", true, Advanced, PerformanceSection),
        Toggle("gfx.clouds.interleave", true, Advanced, PerformanceSection),
        Toggle("screens.gpupost", true, Advanced, PerformanceSection),
        Number("screens.cabframes", 4, Advanced, PerformanceSection, 1, 60, 1),
        Number("screens.externalframes", 30, Advanced, PerformanceSection, 1, 120, 1),

        Number("sound.maxsources", 30, Advanced, "IniSectionAudio", 8, 256, 8),

        // How true to life the driving is: the physics/ models of utilities/Globals.cpp, from the legacy ones on.
        Choice("couplerphysics", "no", RealismSection, new[] { "no", "yes", "all" }, Physics),
        Choice("physics.derailment", "monitor", RealismSection, new[] { "off", "monitor", "new", "old" }, Physics),
        Choice("physics.collisions", "new", RealismSection, new[] { "old", "new", "monitor" }, Physics),
        Choice("physics.trackbuckling", "scenery", RealismSection, new[] { "off", "scenery", "auto" }, Physics),
        Toggle("deer", false, Physics, RealismSection),
        Toggle("physics.derailment.trustlimits", true, Advanced, "IniSectionPhysics"),
        Toggle("controlcoupling.enginecheck", true, Advanced, "IniSectionPhysics"),
        Toggle("ai.brakesetting.cw1", true, Advanced, "IniSectionPhysics"),
        Toggle("loadtraction", true, Advanced, "IniSectionPhysics"),
        Toggle("rollfix", true, Advanced, "IniSectionPhysics"),
        Number("shakefactor", 1, Advanced, "IniSectionPhysics", 0, 3, 0.1, "×", repeat: 3),
        Toggle("map.manualswitchcontrol", false, Advanced, "IniSectionPhysics"),
        Number("map.highlightdistance", 3000, Advanced, "IniSectionPhysics", 0, 10000, 250, " m", zeroIsOff: true),

        Toggle("loadinglog", false, Advanced, LogsSection),
        Toggle("showsystemconsole", false, Advanced, LogsSection),
        Number("debug.perflog", 0, Advanced, LogsSection, 0, 60, 1, " s", zeroIsOff: true),
        Toggle("crashdump.full", false, Advanced, LogsSection),
        Toggle("physics.trackcheck", false, Advanced, LogsSection),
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
