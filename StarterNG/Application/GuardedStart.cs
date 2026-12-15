using System;

namespace StarterNG.Application;

/// <summary>
/// A start after the question of the safe mode, in the order that counts only a start that happened.
/// The marker of the start that failed is set aside right before the start, so the marker the new run
/// writes is never taken for it. When the simulator was started, the failure is counted and the plan
/// of the safe mode dropped; when it wasn't (the export, the executable or the launch failed), the
/// marker goes back and nothing is counted, so the next start offers the safe mode again.
/// </summary>
public sealed class GuardedStart
{
    private readonly LaunchGuard _guard;
    private readonly StartSimulation _simulation;

    public GuardedStart(LaunchGuard guard, StartSimulation simulation)
    {
        _guard = guard;
        _simulation = simulation;
    }

    /// <summary>What the start before left: the offer of the safe mode, or null.</summary>
    public SafeModeOffer? Offer() => _guard.Offer();

    /// <param name="offer">The offer the player answered, null when there was none.</param>
    /// <param name="plan">The safe mode the player chose for this start, null for the player's own settings.</param>
    /// <param name="start">The start itself (<see cref="StartSimulation.Execute"/>, the editor).</param>
    public SimulationStartResult Run(SafeModeOffer? offer, SafeModePlan? plan, Func<StartSimulation, SimulationStartResult> start)
    {
        // what the player answered now, never a plan left from an earlier start
        _simulation.SafeModeForNextStart = offer is null ? null : plan;
        bool setAside = offer is not null && _guard.SetAside();

        var result = start(_simulation);

        if (result.Outcome == SimulationStartOutcome.Started)
        {
            if (setAside)
                _guard.Count(offer!);
            _simulation.SafeModeForNextStart = null;
        }
        else if (setAside)
        {
            _guard.PutBack();
        }
        return result;
    }
}
