using System;
using System.Collections.Generic;
using System.Linq;

namespace StarterNG.Domain.Settings;

/// <summary>
/// A level of detail set in one go, as games offer them: what weighs on the graphics card, from Minimal for the
/// graphics of a processor and Low for a weak or old card to Very high for a strong one. High is about the simulator's own values, the start of a player with no
/// settings of their own; Very high is the most worth having, not everything at its top - ray tracing, MSAA x8 and
/// the largest shadow maps cost far more than they show, and stay for the developer tab. The screen (resolution,
/// render scale, field of view), the frame pacing and the effects that are a matter of taste - motion blur,
/// chromatic aberration - are no level's.
/// </summary>
/// <param name="NameKey">Its name's translation key.</param>
/// <param name="ReflectionsRate">gfx.reflections.framerate, in updates a second.</param>
/// <param name="DrawRangeFactor">gfx.drawrange.factor.max: how far the regulator may stretch the draw range.</param>
/// <param name="Keys">The <see cref="SimulatorKeys"/> it sets, in the file's words.</param>
public sealed record GraphicsPreset(
    string NameKey,
    int TextureSize,
    int CabTextureSize,
    double Anisotropy,
    bool ExtraEffects,
    AntiAliasingMode AntiAliasing,
    int ShadowMap,
    int ShadowRange,
    int ShadowRank,
    bool EnvMap,
    int ReflectionsFidelity,
    double ReflectionsRate,
    int SplineFidelity,
    double DrawRangeFactor,
    int SmokeFidelity,
    IReadOnlyDictionary<string, string> Keys)
{
    /// <summary>The simulator's own rate of the reflections: once in five minutes, or a kilometre on.</summary>
    public const double ReflectionsSeldom = 1 / 300.0;

    /// <summary>The eu07.ini keys a level sets.</summary>
    public static IReadOnlyList<string> AllKeys =>
        GraphicsGroup.All.SelectMany(group => group.Keys).Concat(GraphicsGroup.AntiAliasingKeys).ToList();

    private static Dictionary<string, string> Values(params (string Key, string Value)[] values) =>
        values.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// For the weakest cards, the graphics of a laptop's processor above all: the light of the surfaces worked out the
    /// short way, no clouds, no reflections of the surroundings and no effects.
    /// </summary>
    public static readonly GraphicsPreset Minimal = new(
        "PresetMinimal", TextureSize: 1024, CabTextureSize: 1024, Anisotropy: 2, ExtraEffects: false,
        AntiAliasing: AntiAliasingMode.Off, ShadowMap: 1024, ShadowRange: 75, ShadowRank: 1,
        EnvMap: false, ReflectionsFidelity: 0, ReflectionsRate: ReflectionsSeldom, SplineFidelity: 1,
        DrawRangeFactor: 0.5, SmokeFidelity: 1,
        Values(("gfx.shading", "simple"), ("gfx.format.color", "r11f_g11f_b10f"), ("gfx.shadow.smallcasters", "4"),
               ("gfx.lights.shadows", "no"), ("gfx.contactshadows", "no"), ("gfx.ssr", "no"), ("gfx.cabprobe", "no"),
               ("gfx.envmap.ggx", "no"), ("gfx.postfx.ao", "no"), ("gfx.postfx.ao.quality", "1 2"),
               ("gfx.postfx.ao.lighting", "no"), ("gfx.skyvisibility", "low"), ("gfx.fog", "analytic"),
               ("gfx.fog.quality", "low"), ("gfx.clouds", "no"),
               ("gfx.grass", "yes"), ("gfx.grass.distance", "20"), ("gfx.grass.fadedistance", "30"),
               ("gfx.grass.density", "0.25"), ("gfx.precipitation.particles", "8192")));

    /// <summary>For a weak or old card, or a laptop on its own graphics: the shadows short, no screen-space effects.</summary>
    public static readonly GraphicsPreset Low = new(
        "PresetLow", TextureSize: 1024, CabTextureSize: 1024, Anisotropy: 4, ExtraEffects: false,
        AntiAliasing: AntiAliasingMode.Off, ShadowMap: 1024, ShadowRange: 100, ShadowRank: 1,
        EnvMap: true, ReflectionsFidelity: 0, ReflectionsRate: ReflectionsSeldom, SplineFidelity: 1,
        DrawRangeFactor: 0.5, SmokeFidelity: 1,
        Values(("gfx.shading", "full"), ("gfx.format.color", "r11f_g11f_b10f"), ("gfx.shadow.smallcasters", "2"),
               ("gfx.lights.shadows", "no"), ("gfx.contactshadows", "no"), ("gfx.ssr", "no"), ("gfx.cabprobe", "no"),
               ("gfx.envmap.ggx", "no"), ("gfx.postfx.ao", "no"), ("gfx.postfx.ao.quality", "1 2"),
               ("gfx.postfx.ao.lighting", "no"), ("gfx.skyvisibility", "low"), ("gfx.fog", "analytic"),
               ("gfx.fog.quality", "low"), ("gfx.clouds", "low"),
               ("gfx.grass", "yes"), ("gfx.grass.distance", "40"), ("gfx.grass.fadedistance", "50"),
               ("gfx.grass.density", "0.5"), ("gfx.precipitation.particles", "16384")));

    public static readonly GraphicsPreset Medium = new(
        "PresetMedium", TextureSize: 2048, CabTextureSize: 2048, Anisotropy: 8, ExtraEffects: true,
        AntiAliasing: AntiAliasingMode.Msaa2, ShadowMap: 2048, ShadowRange: 150, ShadowRank: 2,
        EnvMap: true, ReflectionsFidelity: 1, ReflectionsRate: ReflectionsSeldom, SplineFidelity: 2,
        DrawRangeFactor: 2, SmokeFidelity: 1,
        Values(("gfx.shading", "full"), ("gfx.format.color", "rgb16f"), ("gfx.shadow.smallcasters", "1"),
               ("gfx.lights.shadows", "low"), ("gfx.contactshadows", "no"), ("gfx.ssr", "no"), ("gfx.cabprobe", "low"),
               ("gfx.envmap.ggx", "yes"), ("gfx.postfx.ao", "gtao"), ("gfx.postfx.ao.quality", "1 2"),
               ("gfx.postfx.ao.lighting", "no"), ("gfx.skyvisibility", "low"), ("gfx.fog", "volumetric"),
               ("gfx.fog.quality", "low"), ("gfx.clouds", "low"),
               ("gfx.grass", "yes"), ("gfx.grass.distance", "60"), ("gfx.grass.fadedistance", "70"),
               ("gfx.grass.density", "1"), ("gfx.precipitation.particles", "32768")));

    /// <summary>Where a player with no settings of their own starts: about the simulator's own values.</summary>
    public static readonly GraphicsPreset High = new(
        "PresetHigh", TextureSize: 4096, CabTextureSize: 4096, Anisotropy: 8, ExtraEffects: true,
        AntiAliasing: AntiAliasingMode.Msaa4, ShadowMap: 2048, ShadowRange: 250, ShadowRank: 3,
        EnvMap: true, ReflectionsFidelity: 2, ReflectionsRate: ReflectionsSeldom, SplineFidelity: 2, DrawRangeFactor: 3,
        SmokeFidelity: 2,
        Values(("gfx.shading", "full"), ("gfx.format.color", "rgb16f"), ("gfx.shadow.smallcasters", "0"),
               ("gfx.envmap.ggx", "yes"), ("gfx.postfx.ao.quality", "3 4"), ("gfx.postfx.ao.lighting", "yes"),
               ("gfx.skyvisibility", "medium"), ("gfx.fog", "volumetric"),
               ("gfx.lights.shadows", "medium"), ("gfx.contactshadows", "no"), ("gfx.ssr", "medium"),
               ("gfx.cabprobe", "medium"), ("gfx.postfx.ao", "gtao"), ("gfx.fog.quality", "medium"),
               ("gfx.clouds", "medium"), ("gfx.grass", "yes"), ("gfx.grass.distance", "60"),
               ("gfx.grass.fadedistance", "70"), ("gfx.grass.density", "1"), ("gfx.precipitation.particles", "65536")));

    /// <summary>
    /// For a strong card. A map of 4096 doubles the cascades, so the range here reaches 600 m; the textures of the
    /// cab stay at 4096, the most the starter gives them.
    /// </summary>
    public static readonly GraphicsPreset VeryHigh = new(
        "PresetVeryHigh", TextureSize: 8192, CabTextureSize: 4096, Anisotropy: 16, ExtraEffects: true,
        AntiAliasing: AntiAliasingMode.Msaa4, ShadowMap: 4096, ShadowRange: 300, ShadowRank: 3,
        EnvMap: true, ReflectionsFidelity: 2, ReflectionsRate: 1, SplineFidelity: 3, DrawRangeFactor: 3,
        SmokeFidelity: 3,
        Values(("gfx.shading", "full"), ("gfx.format.color", "rgb16f"), ("gfx.shadow.smallcasters", "0"),
               ("gfx.envmap.ggx", "yes"), ("gfx.postfx.ao.quality", "3 4"), ("gfx.postfx.ao.lighting", "yes"),
               ("gfx.skyvisibility", "medium"), ("gfx.fog", "volumetric"),
               ("gfx.lights.shadows", "high"), ("gfx.contactshadows", "low"), ("gfx.ssr", "high"),
               ("gfx.cabprobe", "high"), ("gfx.postfx.ao", "gtao"), ("gfx.fog.quality", "high"),
               ("gfx.clouds", "high"), ("gfx.grass", "yes"), ("gfx.grass.distance", "100"),
               ("gfx.grass.fadedistance", "120"), ("gfx.grass.density", "1.25"), ("gfx.precipitation.particles", "65536")));

    public static readonly IReadOnlyList<GraphicsPreset> All = new[] { Minimal, Low, Medium, High, VeryHigh };

    public void ApplyTo(SimulatorSettings s)
    {
        s.MaxTextureSize = TextureSize;
        s.MaxCabTextureSize = CabTextureSize;
        s.TextureFiltering = Anisotropy;
        s.ExtraEffects = ExtraEffects;
        s.AntiAliasing = AntiAliasing;
        s.RenderShadows = true;
        s.ShadowMapResolution = ShadowMap;
        s.ShadowProjectionRange = ShadowRange;
        s.ShadowRankCutoff = ShadowRank;
        s.EnvMap = EnvMap;
        s.ReflectionsFidelity = ReflectionsFidelity;
        s.ReflectionsFramerate = ReflectionsRate;
        s.SplineFidelity = SplineFidelity;
        s.DrawRangeFactor = DrawRangeFactor;
        s.SmokeFidelity = SmokeFidelity;
        foreach (var (key, value) in Keys)
            s.Extra[key] = value;
    }

    /// <summary>Whether <paramref name="s"/> is at this level throughout.</summary>
    public bool Matches(SimulatorSettings s) =>
        s.MaxTextureSize == TextureSize && s.MaxCabTextureSize == CabTextureSize &&
        Near(s.TextureFiltering, Anisotropy) && s.ExtraEffects == ExtraEffects && s.AntiAliasing == AntiAliasing &&
        s.RenderShadows && s.ShadowMapResolution == ShadowMap &&
        s.ShadowProjectionRange == ShadowRange && s.ShadowRankCutoff == ShadowRank &&
        s.EnvMap == EnvMap && s.ReflectionsFidelity == ReflectionsFidelity &&
        Near(s.ReflectionsFramerate, ReflectionsRate) &&
        s.SplineFidelity == SplineFidelity && Near(s.DrawRangeFactor, DrawRangeFactor) &&
        s.SmokeFidelity == SmokeFidelity &&
        Keys.All(pair => SameValue(SimulatorKeys.Named(pair.Key), pair.Value, s));

    /// <summary>The level <paramref name="s"/> is at throughout, if any.</summary>
    public static GraphicsPreset? Matching(SimulatorSettings s) => All.FirstOrDefault(preset => preset.Matches(s));

    /// <summary>Whether <paramref name="s"/> gives the key the value <paramref name="value"/> means, written its own way.</summary>
    private static bool SameValue(SimulatorKey key, string value, SimulatorSettings s)
    {
        string raw = key.RawIn(s);
        return key.Kind switch
        {
            SimulatorKeyKind.Toggle => SimulatorKey.ParseToggle(raw) == SimulatorKey.ParseToggle(value),
            SimulatorKeyKind.Number => Near(key.ParseNumber(raw), key.ParseNumber(value)),
            SimulatorKeyKind.Choice => key.ChoiceIndex(raw) == key.ChoiceIndex(value),
            _ => string.Equals(raw.Trim(), value, StringComparison.OrdinalIgnoreCase)
        };
    }

    // As the file rounds it.
    private static bool Near(double value, double target) =>
        Math.Abs(value - target) <= Math.Abs(target) * 2e-4 + 1e-9;
}

/// <summary>
/// A part of the picture with a level of its own: one row of the standard mode, which the levels set in one go and
/// the player can take further up or down. The anti-aliasing has a row of its own.
/// </summary>
/// <param name="NameKey">Its row's translation key.</param>
/// <param name="Keys">The eu07.ini keys it sets.</param>
public sealed record GraphicsGroup(string NameKey, IReadOnlyList<string> Keys)
{
    /// <summary>The keys of the anti-aliasing, which a level sets too.</summary>
    public static readonly IReadOnlyList<string> AntiAliasingKeys = new[] { "gfx.antialiasing", "multisampling" };

    public static readonly GraphicsGroup Textures = new("GroupTextures", new[]
    {
        "maxtexturesize", "maxcabtexturesize", "anisotropicfiltering", "gfx.extraeffects"
    });

    public static readonly GraphicsGroup Shadows = new("GroupShadows", new[]
    {
        "gfx.shadowmap.enabled", "shadowtune", "gfx.shadow.rank.cutoff", "gfx.shadow.smallcasters", "gfx.lights.shadows",
        "gfx.contactshadows"
    });

    public static readonly GraphicsGroup Reflections = new("GroupReflections", new[]
    {
        "gfx.envmap.enabled", "gfx.envmap.ggx", "gfx.reflections.fidelity", "gfx.reflections.framerate", "gfx.ssr",
        "gfx.cabprobe"
    });

    public static readonly GraphicsGroup Lighting = new("GroupLighting", new[]
    {
        "gfx.shading", "gfx.format.color", "gfx.postfx.ao", "gfx.postfx.ao.quality", "gfx.postfx.ao.lighting",
        "gfx.skyvisibility", "gfx.fog", "gfx.fog.quality", "gfx.clouds"
    });

    public static readonly GraphicsGroup DrawRange = new("GroupDrawRange", new[]
    {
        "splinefidelity", "gfx.drawrange.factor.max", "gfx.grass", "gfx.grass.distance", "gfx.grass.fadedistance",
        "gfx.grass.density"
    });

    public static readonly GraphicsGroup Particles = new("GroupParticles", new[]
    {
        "gfx.smoke.fidelity", "gfx.precipitation.particles"
    });

    public static readonly IReadOnlyList<GraphicsGroup> All = new[]
    {
        Textures, Shadows, Reflections, Lighting, DrawRange, Particles
    };
}
