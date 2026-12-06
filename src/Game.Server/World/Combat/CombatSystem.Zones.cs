using Game.Server.World.GroundZones;
using Game.Shared.Vocabulary;

namespace Game.Server.World.Combat;

// Ground zones (T-1008): combat runs the effect lists of the zones the ground zone system says act, because their damage must take the same
// HP, death and EXP-share path as everything else. It decides nothing about when a zone acts or on whom (hard rule 7: it hears ZoneTriggered
// on the bus, and asks for a zone with ZoneRequested).
public sealed partial class CombatSystem
{
    private List<ZoneTriggered> _zoneRuns = new();
    private List<ZoneTriggered> _zoneRunning = new();

    /// <summary>Ground zone lists run so far (one per <see cref="ZoneTriggered"/> that could be carried out).</summary>
    public long ZoneRuns { get; private set; }

    /// <summary>
    /// What the ground zone system decided last tick, in the order it decided. The zone's caster must still be on this instance, dead or
    /// alive: its numbers are read now. <c>enter</c> and <c>tick</c>: the list on the one entity, if it is still alive here, on the zone's
    /// side, and not a player of the other side who stepped into a safe zone meanwhile. <c>expire</c>: the list on everybody inside now, as
    /// an area of the zone's radius. What cannot be done is dropped.
    /// </summary>
    private void ResolveZones()
    {
        if (_zoneRuns.Count == 0) return;
        (_zoneRuns, _zoneRunning) = (_zoneRunning, _zoneRuns);
        try
        {
            for (var i = 0; i < _zoneRunning.Count; i++)
            {
                var run = _zoneRunning[i];
                if (!_combatants.TryGetValue(run.Caster.Value, out var caster)) continue;
                var zone = run.Zone;
                if (string.Equals(run.Phase, GroundZonePhases.Expire, StringComparison.Ordinal))
                {
                    _runner!.RunZoneArea(zone, zone.OnExpire, ActorOf(caster), run.Center, run.Level);
                    ZoneRuns++;
                    continue;
                }
                if (run.Target is not { } id || !_combatants.TryGetValue(id.Value, out var target) || target.Entity.Dead) continue;
                if ((target.Entity.OnPlayerSide == caster.Entity.OnPlayerSide) != zone.Friendly) continue;
                if (!zone.Friendly && target.Entity.Kind == EntityKind.Player && InSafeZone(target.Entity.Cell)) continue;
                var effects = string.Equals(run.Phase, GroundZonePhases.Enter, StringComparison.Ordinal) ? zone.OnEnter : zone.OnTick;
                _runner!.RunZone(effects, ActorOf(caster), id.Value, run.Center, run.Level);
                ZoneRuns++;
            }
        }
        finally
        {
            _zoneRunning.Clear();   // a decision is never run twice, whatever happened
        }
    }
}
