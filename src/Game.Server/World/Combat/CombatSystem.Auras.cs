namespace Game.Server.World.Combat;

// Auras (T-1007): combat holds and ends the statuses the aura system asks for, because a status is changed only through the one effect runner
// and announced as any status (StatusApplied, StatusRemoved, the status look). It decides nothing about who is covered (hard rule 7: it hears
// AuraCovered and AuraUncovered on the bus).
public sealed partial class CombatSystem
{
    private List<AuraChange> _auraChanges = new();
    private List<AuraChange> _auraChanging = new();

    /// <summary>Aura statuses held (started or taken over) so far.</summary>
    public long AurasHeld { get; private set; }

    /// <summary>Aura statuses ended so far because no aura covered their bearer any more.</summary>
    public long AurasReleased { get; private set; }

    /// <summary>
    /// What the aura system asked for last tick, in the order it asked. To end: the status goes if an aura still holds it (<c>aura_ended</c>).
    /// To hold: the bearer and the target alive here, the status known to the content (a hot reload may have dropped it), and never a player of
    /// the other side standing in a safe zone (it may have walked in during the tick between); then the runner holds it with the bearer as its
    /// applier. What cannot be done is dropped: the aura system looks at the entities again at its next refresh.
    /// </summary>
    private void ResolveAuras()
    {
        if (_auraChanges.Count == 0) return;
        (_auraChanges, _auraChanging) = (_auraChanging, _auraChanges);
        try
        {
            for (var i = 0; i < _auraChanging.Count; i++)
            {
                var change = _auraChanging[i];
                if (!_combatants.TryGetValue(change.Target, out var target)) continue;
                if (change.Bearer == 0)
                {
                    if (_runner!.Release(change.Target, change.StatusId)) AurasReleased++;
                    continue;
                }
                if (target.Entity.Dead || !_combatants.TryGetValue(change.Bearer, out var bearer) || bearer.Entity.Dead) continue;
                if (!_content.Effects.TryGetStatus(change.StatusId, out var status)) continue;
                if (target.Entity.Kind == EntityKind.Player && target.Entity.Side != bearer.Entity.Side && InSafeZone(target.Entity.Cell)) continue;
                // T-1026: between two players of different teams only a debuff is held: a party's aura and a duo bond's status do not cross teams.
                if (!status.Def.Debuff && bearer.Entity.OnPlayerSide && target.Entity.OnPlayerSide && target.Entity.Side != bearer.Entity.Side) continue;
                if (_runner!.Hold(status, ActorOf(bearer), change.Target, change.Level, change.Stacks)) AurasHeld++;
            }
        }
        finally
        {
            _auraChanging.Clear();   // a request is never run twice, whatever happened
        }
    }

    /// <summary>One request of the aura system: hold <c>StatusId</c> on <c>Target</c> for <c>Bearer</c> at <c>Level</c>, or with no bearer (0) end it.</summary>
    /// <remarks>T-1023: with <c>Stacks</c> above 0 the status is held at that many stacks (a <see cref="Effects.StatusHoldRequested"/>).</remarks>
    private readonly record struct AuraChange(long Bearer, long Target, string StatusId, int Level, int Stacks = 0);
}
