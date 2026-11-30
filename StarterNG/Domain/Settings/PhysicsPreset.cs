using System;
using System.Collections.Generic;
using System.Linq;

namespace StarterNG.Domain.Settings;

/// <summary>
/// How true to life the driving is, set in one go. Arcade forgives: no derailment, the legacy couplings and
/// collisions, no damage, no broken pantograph, power without the wires, every consist ready to drive. Realistic
/// takes the physical models of the simulator: the couplings of the player's train with their play and their
/// breaking, the derailment by its criteria (a track's own speed limit still derails nothing, as
/// physics.derailment.trustlimits keeps it), the crush of the ends in a collision, the track buckling in the heat,
/// and the consists as the scenario has them. The simulator's own values stand between the two.
/// </summary>
/// <param name="NameKey">Its name's translation key.</param>
/// <param name="Keys">The <see cref="SimulatorKeys"/> it sets, in the file's words.</param>
public sealed record PhysicsPreset(
    string NameKey,
    bool CrashDamage,
    bool PantographsBreak,
    bool PowerFromWiresOnly,
    ConsistReadyOverride ReadyOverride,
    IReadOnlyDictionary<string, string> Keys)
{
    /// <summary>The eu07.ini keys a level sets.</summary>
    public static readonly IReadOnlyList<string> AllKeys = new[]
    {
        "crashdamage", "enabletraction", "livetraction", "starter.batterydefault",
        "couplerphysics", "physics.derailment", "physics.collisions", "physics.trackbuckling"
    };

    private static Dictionary<string, string> Values(params (string Key, string Value)[] values) =>
        values.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);

    public static readonly PhysicsPreset Arcade = new(
        "PhysicsArcade", CrashDamage: false, PantographsBreak: false, PowerFromWiresOnly: false,
        ReadyOverride: ConsistReadyOverride.AlwaysReady,
        Values(("couplerphysics", "no"), ("physics.derailment", "off"), ("physics.collisions", "old"),
               ("physics.trackbuckling", "off")));

    public static readonly PhysicsPreset Realistic = new(
        "PhysicsRealistic", CrashDamage: true, PantographsBreak: true, PowerFromWiresOnly: true,
        ReadyOverride: ConsistReadyOverride.Scenery,
        Values(("couplerphysics", "yes"), ("physics.derailment", "new"), ("physics.collisions", "new"),
               ("physics.trackbuckling", "auto")));

    public static readonly IReadOnlyList<PhysicsPreset> All = new[] { Arcade, Realistic };

    public void ApplyTo(SimulatorSettings s)
    {
        s.CrashDamage = CrashDamage;
        s.EnableTraction = PantographsBreak;
        s.LiveTraction = PowerFromWiresOnly;
        s.ReadyOverride = ReadyOverride;
        foreach (var (key, value) in Keys)
            s.Extra[key] = value;
    }

    /// <summary>Whether <paramref name="s"/> is at this level throughout.</summary>
    public bool Matches(SimulatorSettings s) =>
        s.CrashDamage == CrashDamage && s.EnableTraction == PantographsBreak && s.LiveTraction == PowerFromWiresOnly &&
        s.ReadyOverride == ReadyOverride &&
        Keys.All(pair => SimulatorKeys.Named(pair.Key) is var key &&
                         key.ChoiceIndex(key.RawIn(s)) == key.ChoiceIndex(pair.Value));

    /// <summary>The level <paramref name="s"/> is at throughout, if any.</summary>
    public static PhysicsPreset? Matching(SimulatorSettings s) => All.FirstOrDefault(preset => preset.Matches(s));
}
