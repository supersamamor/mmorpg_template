using Game.Server.World.Triggers;
using Game.Shared.Effects;
using Game.Shared.World;

namespace Game.Server.World.Combat;

// Triggers (T-1006): combat runs the effects of the triggers the trigger system fired, because their damage must take the same HP, death and
// EXP-share path as everything else. It decides nothing about whether a trigger fires (hard rule 7: it hears TriggerFired on the bus).
public sealed partial class CombatSystem
{
    private List<TriggerFired> _triggersFired = new();
    private List<TriggerFired> _triggersRunning = new();

    /// <summary>Fired triggers whose effects ran so far.</summary>
    public long TriggersRun { get; private set; }

    /// <summary>
    /// The triggers fired last tick, in the order the trigger system fired them: each one's effects through the runner with its owner as caster,
    /// once per target, between <see cref="TriggerRunStarted"/> and <see cref="TriggerRunEnded"/> (what is raised in between fires no trigger).
    /// An owner that died or left in the tick between runs nothing, and neither does a trigger the content no longer has (a hot reload).
    /// </summary>
    private void ResolveTriggers(TickContext context)
    {
        if (_triggersFired.Count == 0) return;
        (_triggersFired, _triggersRunning) = (_triggersRunning, _triggersFired);
        try
        {
            for (var i = 0; i < _triggersRunning.Count; i++)
            {
                var fired = _triggersRunning[i];
                if (!_combatants.TryGetValue(fired.Owner.Value, out var owner) || owner.Entity.Dead || TriggerOf(fired) is not { } trigger) continue;
                context.Publish(new TriggerRunStarted(fired.Owner, fired.SourceId, fired.Index));
                try
                {
                    RunTrigger(owner, trigger, fired);
                }
                finally
                {
                    context.Publish(new TriggerRunEnded(fired.Owner, fired.SourceId, fired.Index));   // also when an effect threw: the run is over
                }
                TriggersRun++;
            }
        }
        finally
        {
            _triggersRunning.Clear();   // a trigger is never run twice, whatever happened
        }
    }

    private CompiledTrigger? TriggerOf(TriggerFired fired)
    {
        IReadOnlyList<CompiledTrigger>? triggers = null;
        if (fired.FromStatus)
        {
            if (_content.Effects.TryGetStatus(fired.SourceId, out var status)) triggers = status.Triggers;
        }
        else if (_content.Effects.TryGetSkill(fired.SourceId, out var skill))
        {
            triggers = skill.Triggers;
        }
        return triggers is not null && fired.Index >= 0 && fired.Index < triggers.Count ? triggers[fired.Index] : null;
    }

    /// <summary>
    /// The targets of a fired trigger. <c>self</c>: the owner. <c>other</c>: the event's other party if it is still on this map (dead or alive:
    /// an <c>area</c> takes its cell; entity effects skip the dead), never a player of the other side standing in a safe zone. <c>party</c>:
    /// the owner, then the members of its party (read from the <see cref="Party.PartyRoster"/>, as kill sharing reads it) in party order who are
    /// alive, on this instance and within <c>triggers.party_range</c> cells of the owner; an owner in no party (a monster, a lone player) is its
    /// whole party.
    /// </summary>
    private void RunTrigger(Combatant owner, CompiledTrigger trigger, TriggerFired fired)
    {
        var runner = _runner!;
        var self = owner.Entity;
        switch (trigger.Target)
        {
            case TriggerTarget.Self:
                runner.RunTrigger(trigger, ActorOf(owner), self.Id.Value, fired.Level, fired.EventAmount, fired.EventSpCost);
                break;
            case TriggerTarget.Other:
                if (fired.Other is not { } id || !_combatants.TryGetValue(id.Value, out var other)) break;
                if (other.Entity.Kind == EntityKind.Player && other.Entity.Side != self.Side && InSafeZone(other.Entity.Cell)) break;
                runner.RunTrigger(trigger, ActorOf(owner), id.Value, fired.Level, fired.EventAmount, fired.EventSpCost);
                break;
            case TriggerTarget.Party:
                runner.RunTrigger(trigger, ActorOf(owner), self.Id.Value, fired.Level, fired.EventAmount, fired.EventSpCost);
                if (self.Kind != EntityKind.Player || _parties?.Of(self.Id) is not { } party) break;
                var range = _content.Balance.Triggers.PartyRange;
                var members = party.Members;
                for (var m = 0; m < members.Count && !self.Dead; m++)
                {
                    if (members[m] == self.Id || !_combatants.TryGetValue(members[m].Value, out var member)) continue;
                    if (member.Entity.Dead || member.Entity.Kind != EntityKind.Player || member.Entity.Side != self.Side) continue;   // T-1026: a party's trigger does not cross teams
                    if (GridDistance.Chebyshev(self.Cell, member.Entity.Cell) > range) continue;
                    runner.RunTrigger(trigger, ActorOf(owner), members[m].Value, fired.Level, fired.EventAmount, fired.EventSpCost);
                }
                break;
        }
    }
}
