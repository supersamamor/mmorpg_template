using Game.Server.World.Combat;
using Game.Shared.Autopilot;
using Game.Shared.Progression;
using Game.Shared.Skills;
using Game.Shared.World;

namespace Game.Server.World.Autopilot;

// Party-aware auto-battle (T-817, ARCHITECTURE §6.4.3): the auto-battle runs of one party's members who stand near each other fight together. Each run still decides and queues only
// its own intents; it reads its partners (the party roster, their entities, their runs' targets and who last hit them) and nothing else.
public sealed partial class AutopilotSystem
{
    private readonly List<Entity> _partners = new();
    private AutopilotRun? _partnersOf;   // whose partners _partners holds, in this tick
    private readonly Dictionary<long, (EntityId Attacker, long UntilMs)> _hits = new();   // party members of this instance: what hit them last, and until when that counts

    /// <summary>Party members looked at so far, to find partners (T-817): at most <c>party.max_members</c> - 1 a thought, whatever the number of runs.</summary>
    public long PartnerReads { get; private set; }

    /// <summary>
    /// Fills <c>_partners</c> with the run's partners, in party order: the other members of its party who are alive, on this instance and within <c>auto_battle.party_range_cells</c>.
    /// None for a quest run, with <c>auto_battle.party_enabled</c> off, or outside a party. A support run's (T-1097) are every other member alive on this instance within sight. Costs one roster read and one entity read per other member: no other run is scanned.
    /// </summary>
    private void Partners(AutopilotRun run)
    {
        _partners.Clear();
        _partnersOf = run;
        var battle = _content.Battle;
        if (_parties is not { Any: true } parties || parties.Of(run.Player.Id) is not { } party) return;
        if (run.Support is null && (!battle.PartyEnabled || run.Battle is null)) return;
        var range = run.Support is null ? battle.PartyRangeCells : _content.Sight;   // T-1097: a support run looks after every member it sees
        var members = party.Members;
        for (var i = 0; i < members.Count; i++)
        {
            var id = members[i];
            if (id == run.Player.Id) continue;
            PartnerReads++;
            if (!_instance!.TryGetEntity(id, out var member) || member.Kind != EntityKind.Player || member.Dead) continue;
            if (GridDistance.Chebyshev(run.Player.Cell, member.Cell) > range) continue;
            _partners.Add(member);
        }
    }

    /// <summary>
    /// The shared target: of the monsters the partners' auto-battle runs are fighting, the one most of them are on, then the nearest to this character, then the lowest entity id. Only one
    /// this run could have picked itself: in its own area (no retaliation margin), seen, outside safe zones, not avoided, allowed by its filter and walkable to. Null when there is none.
    /// </summary>
    /// <remarks>
    /// "Most partners on it" makes a party converge on one monster at a time (the first to think picks the nearest; the next ones join it) and keeps it there while the fight goes on, so
    /// they kill faster; it needs nothing but the partners' own runs. No search: what the run checks is what <see cref="BattleCandidates"/> checks before one.
    /// </remarks>
    private Entity? PartyTarget(AutopilotRun run, ProgressionState state)
    {
        if (!ReferenceEquals(_partnersOf, run) || _partners.Count == 0) return null;
        Entity? best = null;
        int bestOn = 0, bestDistance = 0;
        for (var i = 0; i < _partners.Count; i++)
        {
            if (TargetOf(_partners[i]) is not { } id || (best is not null && best.Id == id)) continue;
            if (!TryTarget(id, out var monster) || IsAvoided(run, id) || _content.IsSafe(_instance!.Grid, monster.Cell) || !InArea(run.Battle!, monster.Cell, 0)) continue;
            var distance = GridDistance.Chebyshev(run.Player.Cell, monster.Cell);
            if (distance > _content.Sight || !MayFight(run, state, monster, false) || !InReach(run.Player, monster)) continue;
            var on = 0;
            for (var j = 0; j < _partners.Count; j++)
                if (TargetOf(_partners[j]) == id) on++;
            if (best is not null && (on < bestOn || (on == bestOn && (distance > bestDistance || (distance == bestDistance && id.Value > best.Id.Value))))) continue;
            best = monster;
            bestOn = on;
            bestDistance = distance;
        }
        return best;
    }

    /// <summary>What a partner's auto-battle run on this instance is fighting; null when it has none (a partner playing by hand is not followed).</summary>
    private EntityId? TargetOf(Entity partner) => _runs.TryGetValue(partner.Id.Value, out var other) && other.Battle is not null ? other.Target : null;

    /// <summary>
    /// The monster that hit a partner most lately, within <c>autopilot.retaliate_ms</c>, fought back as for the run itself: held to the same bounds (its own area plus
    /// <c>auto_battle.retaliate_extra_cells</c>, its own sight, safe zones) and to the filter, where a hit on a partner counts as a hit for <c>attackers</c>.
    /// </summary>
    private Entity? PartnerFightBack(AutopilotRun run, ProgressionState state)
    {
        if (!ReferenceEquals(_partnersOf, run) || _partners.Count == 0) return null;
        Entity? best = null;
        long bestUntil = 0;
        for (var i = 0; i < _partners.Count; i++)
        {
            if (!_hits.TryGetValue(_partners[i].Id.Value, out var hit) || hit.UntilMs <= _nowMs || hit.UntilMs <= bestUntil) continue;
            if (!TryTarget(hit.Attacker, out var attacker) || IsAvoided(run, hit.Attacker) || _content.IsSafe(_instance!.Grid, attacker.Cell)) continue;
            if (!InArea(run.Battle!, attacker.Cell, _content.Battle.RetaliateExtraCells) || GridDistance.Chebyshev(run.Player.Cell, attacker.Cell) > _content.Sight) continue;
            if (!MayFight(run, state, attacker, true)) continue;
            best = attacker;
            bestUntil = hit.UntilMs;
        }
        return best;
    }

    /// <summary>
    /// For a friendly skill with a range that has no use for the caster: the partner it helps most, by the caster's own "has a use" rules (<see cref="AutopilotSkill.IsUseful"/>) on the
    /// partner's HP, SP and statuses, within the skill's range already (so the cast walks nowhere): the lowest share of HP, then party order. Null when none needs it.
    /// </summary>
    private Entity? PartnerToHelp(AutopilotRun run, AutopilotSkill skill)
    {
        if (!ReferenceEquals(_partnersOf, run) || _partners.Count == 0 || skill.Def.Target.Range <= 0) return null;
        var range = SkillRules.Range(skill.Def.Target, run.Player.Stats);
        Entity? best = null;
        long bestHp = 0, bestMax = 1;
        for (var i = 0; i < _partners.Count; i++)
        {
            var partner = _partners[i];
            if (partner.Vitals is not { } v || GridDistance.Chebyshev(run.Player.Cell, partner.Cell) > range) continue;
            if (!skill.IsUseful(v.Hp, v.MaxHp, v.Sp, v.MaxSp, partner.Statuses, _balance.SupportBelowPercent)) continue;
            var max = Math.Max(1, v.MaxHp);
            if (best is not null && (long)v.Hp * bestMax >= bestHp * max) continue;
            best = partner;
            bestHp = v.Hp;
            bestMax = max;
        }
        return best;
    }

    /// <summary>Remembers what hit a party member of this instance, while any run is on here: one dictionary write per such hit, nothing outside parties.</summary>
    private void OnPartyHit(DamageDealt e)
    {
        if (_runs.Count == 0 || _parties is not { Any: true } parties || !_content.Battle.PartyEnabled) return;
        if (!_instance!.TryGetEntity(e.Target, out var target) || target.Kind != EntityKind.Player || parties.Of(e.Target) is null) return;
        _hits[e.Target.Value] = (e.Source, _nowMs + _balance.RetaliateMs);
    }
}
