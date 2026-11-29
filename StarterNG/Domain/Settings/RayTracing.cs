using System;
using System.Collections.Generic;

namespace StarterNG.Domain.Settings;

/// <summary>
/// The ray-traced reflections as the standard mode offers them: off, or on at one of four levels, a level being how
/// far the rays reach (gfx.raytracing.range). Only the Vulkan renderer on a card with ray queries draws them. No
/// level of detail turns them on or off: they cost far more than anything a level sets, so they are the player's
/// own choice.
/// </summary>
public static class RayTracing
{
    public const string Key = "gfx.raytracing";

    public const string RangeKey = "gfx.raytracing.range";

    /// <summary>The levels, as the other parts of the picture name theirs, and the reach of each in metres.</summary>
    public static readonly IReadOnlyList<(string NameKey, int Range)> Levels = new[]
    {
        ("PresetLow", 250), ("PresetMedium", 500), ("PresetHigh", 1000), ("PresetVeryHigh", 2000)
    };

    /// <summary>Off.</summary>
    public const int Off = -1;

    /// <summary>
    /// Where <paramref name="s"/> stands: <see cref="Off"/>, the index of its level, or null for a reach none of
    /// them has.
    /// </summary>
    public static int? LevelOf(SimulatorSettings s) => LevelOf(SimulatorKeys.Named(Key).RawIn(s), SimulatorKeys.Named(RangeKey).RawIn(s));

    /// <summary>The level of the two keys as the file writes them.</summary>
    public static int? LevelOf(string enabled, string range)
    {
        if (!SimulatorKey.ParseToggle(enabled))
            return Off;
        double metres = SimulatorKeys.Named(RangeKey).ParseNumber(range);
        for (int i = 0; i < Levels.Count; i++)
            if (Math.Abs(Levels[i].Range - metres) < 0.5)
                return i;
        return null;
    }

    /// <summary>
    /// The two keys at <paramref name="level"/>, in the file's words. Off leaves the reach as it is, for the next
    /// time they are turned on.
    /// </summary>
    public static (string Enabled, string? Range) ValuesOf(int level) =>
        level == Off
            ? (SimulatorKey.FormatToggle(false), null)
            : (SimulatorKey.FormatToggle(true), Levels[level].Range.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public static void Apply(SimulatorSettings s, int level)
    {
        var (enabled, range) = ValuesOf(level);
        s.Extra[Key] = enabled;
        if (range is not null)
            s.Extra[RangeKey] = range;
    }
}
