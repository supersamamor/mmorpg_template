using Game.Server.World.Combat;
using Game.Shared.Autopilot;
using Game.Shared.Progression;
using Game.Shared.Skills;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Autopilot;

// Support mode (T-1097, ARCHITECTURE §6.4.4): the autopilot's third mode. No quest and no anchor: it follows a chosen party member (the leader) on its map instance, heals the most hurt
// member in reach, keeps its buffs on the party, looks after itself, and (only when asked) fights the leader's target while nobody needs a heal. Same skills, intents, searches and
// daily usage as the other modes; the skills, movement and combat systems decide the rest, as for any player.
public sealed partial class AutopilotSystem
{
    private const int MaxFollowFails = 3;   // walks to the leader refused in a row before it gives up (leader_lost)

    private readonly Dictionary<long, EntityId> _engaged = new();   // players of this instance: the monster each one is fighting now (assist reads its leader's)
    private bool _anySupport;                                        // a support run is on here: only then are the players' fights remembered

    /// <summary>Which skills one cast may come from (T-1097): every kind (quest runs and auto-battle), a support run's heal and buff passes, or its assist's hostile ones.</summary>
    private enum CastFor
    {
        Any,
        Heal,
        /// <summary>A heal on the follower itself only (its low-HP self-care).</summary>
        SelfHeal,
        Buff,
        Attack,
    }

    /// <summary>
    /// One tick of a support run, after the daily limit and the count-downs: the ends that need no thought (the leader gone, out of the party or dead; no walk to them; low HP with no
    /// heal), the anti-leech guard, then a thought when due.
    /// </summary>
    private void StepSupport(AutopilotRun run, ProgressionState state)
    {
        if (!run.Running) return;   // it never pauses
        var support = run.Support!;
        if (!_instance!.TryGetEntity(support.Leader, out var leader) || leader.Kind != EntityKind.Player)
        {
            Stop(run, AutopilotStops.LeaderLeftMap);
            return;
        }
        if (!SameParty(run.Player.Id, support.Leader))
        {
            Stop(run, AutopilotStops.LeftParty);
            return;
        }
        if (leader.Dead)
        {
            Stop(run, AutopilotStops.LeaderDied);
            return;
        }
        if (support.FollowFails >= MaxFollowFails)
        {
            Stop(run, AutopilotStops.LeaderLost);
            return;
        }
        UpdateShare(run);
        if (SupportLowHp(run))
        {
            // A heal on itself gets its chance first; when none can be cast, the player takes over (as auto-battle does).
            if (run.Casting) return;
            Partners(run);
            if (TryCast(run, state, null, CastFor.SelfHeal)) return;
            Stop(run, AutopilotStops.LowHp);
            return;
        }
        if (!run.Wake && run.ThinkMs > 0) return;
        run.Wake = false;
        run.ThinkMs = _content.Support.DecideIntervalMs;
        Support(run, state, leader);
    }

    /// <summary>
    /// One thought of support mode, the first of these that applies: wait for a cast; heal the most hurt member in reach (itself included); cast a buff that is missing or about to end;
    /// walk after the leader when farther than <c>support.follow_distance_cells</c> (or onto the same-map warp it took); with assist on and nobody below the heal share, fight the leader's
    /// target; else stand by the leader.
    /// </summary>
    private void Support(AutopilotRun run, ProgressionState state, Entity leader)
    {
        if (run.Casting) return;
        var support = run.Support!;
        Partners(run);
        if (TryCast(run, state, null, CastFor.Heal))
        {
            Doing(run, AutopilotActivities.Healing);
            return;
        }
        if (TryCast(run, state, null, CastFor.Buff))
        {
            Doing(run, AutopilotActivities.Buffing);
            return;
        }

        var distance = GridDistance.Chebyshev(run.Player.Cell, leader.Cell);
        if (distance <= _content.Support.FollowDistanceCells) support.Warp = null;   // there already, whichever way
        if (support.Warp is not null || distance > _content.Support.FollowDistanceCells)
        {
            if (run.Target is { } fighting) LetGo(run, TryTarget(fighting, out _));
            Follow(run, leader);
            return;
        }
        if (!Stand(run)) return;   // close enough: the walk after the leader ends here

        if (support.Assist && !AnyoneHurt(run) && AssistTarget(run, leader) is { } target)
        {
            if (run.Target != target.Id) Engage(run, state, target);
            else Fight(run, state, target);
            return;
        }
        if (run.Target is { } current) LetGo(run, TryTarget(current, out _));
        Doing(run, AutopilotActivities.Following);
    }

    /// <summary>
    /// Walks after the leader: to its cell, or to the same-map warp it took. A walk on its way to where the leader still is goes on; a new one (the leader moved on) takes one of the
    /// instance's <c>autopilot.searches_per_tick</c>, as any other run's search does, since movement plans it with a path search.
    /// </summary>
    private void Follow(AutopilotRun run, Entity leader)
    {
        var support = run.Support!;
        Doing(run, AutopilotActivities.Following);
        if (run.Player.CannotMove) return;
        var goal = support.Warp ?? leader.Cell;
        if (run.Leg is { } leg && (run.Walking || run.LegMs > 0) && GridDistance.Chebyshev(leg, goal) <= 1) return;
        if (!TakeSearch())
        {
            run.Wake = true;   // next tick
            return;
        }
        Walk(run, goal);
    }

    /// <summary>True below <c>support.stop_below_hp_percent</c> of the follower's own maximum HP.</summary>
    private bool SupportLowHp(AutopilotRun run) =>
        run.Player.Vitals is { } vitals && vitals.MaxHp > 0 && (long)vitals.Hp * 100 < (long)_content.Support.StopBelowHpPercent * vitals.MaxHp;

    /// <summary>True when the follower or a partner it sees is below its heal share: then assist waits, whatever the heals' cooldowns.</summary>
    private bool AnyoneHurt(AutopilotRun run)
    {
        var share = run.Support!.HealBelow;
        if (Below(run.Player, share)) return true;
        for (var i = 0; i < _partners.Count; i++)
            if (Below(_partners[i], share)) return true;
        return false;
    }

    private static bool Below(Entity entity, int share) => entity.Vitals is { } v && v.MaxHp > 0 && (long)v.Hp * 100 < (long)share * v.MaxHp;

    /// <summary>The monster the leader fights now, if it is alive, outside a safe zone, seen by the follower and not proven out of reach; null otherwise.</summary>
    private Entity? AssistTarget(AutopilotRun run, Entity leader)
    {
        if (!_engaged.TryGetValue(leader.Id.Value, out var id) || !TryTarget(id, out var monster) || IsAvoided(run, id)) return null;
        if (_content.IsSafe(_instance!.Grid, monster.Cell) || GridDistance.Chebyshev(run.Player.Cell, monster.Cell) > _content.Sight) return null;
        return monster;
    }

    /// <summary>
    /// For a support run's friendly skill: whom it goes on. A heal goes to the most hurt (lowest share of HP) of the follower and its partners within the skill's range, among those it
    /// would do something for at the chosen share; a buff to the follower first, then its partners in party order, when the status is missing or ends within
    /// <c>support.buff_refresh_ms</c>. Null when nobody needs it.
    /// </summary>
    private Entity? SupportTarget(AutopilotRun run, AutopilotSkill skill)
    {
        var player = run.Player;
        var share = run.Support!.HealBelow;
        var refresh = _content.Support.BuffRefreshMs;
        Entity? best = null;
        long bestHp = 0, bestMax = 1;
        if (player.Vitals is { } own && skill.IsUseful(own.Hp, own.MaxHp, own.Sp, own.MaxSp, player.Statuses, share, _nowMs, refresh))
        {
            if (!skill.Heals) return player;
            best = player;
            bestHp = own.Hp;
            bestMax = Math.Max(1, own.MaxHp);
        }
        if (!ReferenceEquals(_partnersOf, run) || _partners.Count == 0 || skill.Def.Target.Range <= 0 || player.Stats is not { } stats) return best;
        var range = SkillRules.Range(skill.Def.Target, stats);
        for (var i = 0; i < _partners.Count; i++)
        {
            var partner = _partners[i];
            if (partner.Vitals is not { } v || GridDistance.Chebyshev(player.Cell, partner.Cell) > range) continue;
            if (!skill.IsUseful(v.Hp, v.MaxHp, v.Sp, v.MaxSp, partner.Statuses, share, _nowMs, refresh)) continue;
            if (!skill.Heals) return partner;
            var max = Math.Max(1, v.MaxHp);
            if (best is not null && (long)v.Hp * bestMax >= bestHp * max) continue;
            best = partner;
            bestHp = v.Hp;
            bestMax = max;
        }
        return best;
    }

    /// <summary>True when both players are in one party now.</summary>
    private bool SameParty(EntityId a, EntityId b)
    {
        if (_parties?.Of(a) is not { } party) return false;
        var members = party.Members;
        for (var i = 0; i < members.Count; i++)
            if (members[i] == b) return true;
        return false;
    }

    /// <summary>What the server knows of a support start's leader (T-1097).</summary>
    private SupportLeaderFacts LeaderFacts(Entity player, EntityId leader)
    {
        var here = _instance!.TryGetEntity(leader, out var entity) && entity.Kind == EntityKind.Player;
        return new SupportLeaderFacts(leader == player.Id, SameParty(player.Id, leader), here, here && entity.Dead);
    }

    /// <summary>The anti-leech guard: tells combat when the follower starts or stops sharing its party's EXP (<see cref="AutopilotRules.EarnsShare"/>).</summary>
    private void UpdateShare(AutopilotRun run)
    {
        var support = run.Support!;
        var earns = AutopilotRules.EarnsShare(_content.Support, support.LastSupportMs, _nowMs);
        if (earns == support.Earns) return;
        support.Earns = earns;
        _instance!.Events.Publish(new SupportShareChanged(run.Player.Id, earns));
    }

    /// <summary>A support run ended: the follower shares as any member again.</summary>
    private void ShareOver(AutopilotRun run)
    {
        if (run.Support is not { Earns: false } support) return;
        support.Earns = true;
        _instance!.Events.Publish(new SupportShareChanged(run.Player.Id, true));
    }

    /// <summary>Whether any run here is a support run, looked at once a tick: only then are the players' fights remembered for assist.</summary>
    private void CountSupport()
    {
        var any = false;
        for (var i = 0; i < _runs.Count && !any; i++) any = _runs.Values[i].Support is not null;
        _anySupport = any;
        if (!any && _engaged.Count > 0) _engaged.Clear();
    }

    private void Engaged(EntityId attacker, EntityId target)
    {
        if (!_anySupport || !_instance!.TryGetEntity(attacker, out var entity) || entity.Kind != EntityKind.Player) return;
        _engaged[attacker.Value] = target;
    }

    private void Disengaged(EntityId attacker, EntityId target)
    {
        if (_engaged.TryGetValue(attacker.Value, out var current) && current == target) _engaged.Remove(attacker.Value);
    }

    /// <summary>
    /// A support run's heal or buff was taken up: the anti-leech guard counts from now, but only when it is for someone else: cast on another party member, or a friendly area that
    /// reaches one where it lands. A follower that only looks after itself does not earn the party's share.
    /// </summary>
    private void OnSupportCast(EntityId caster, string skillId, EntityId? target, GridCell? cell)
    {
        if (RunOf(caster) is not { Support: { } support } run) return;
        if (!_content.TryGetSkill(skillId, out var skill) || !(skill.Skill.Heals || skill.Skill.Buffs)) return;
        if (target is { } on && on != caster && SameParty(caster, on))
        {
            support.LastSupportMs = _nowMs;
            return;
        }
        var radius = skill.Skill.FriendlyRadius;
        if (radius < 0 || _parties?.Of(caster) is not { } party) return;
        var centre = cell ?? (target is { } t && _instance!.TryGetEntity(t, out var landed) ? landed.Cell : run.Player.Cell);
        var members = party.Members;
        for (var i = 0; i < members.Count; i++)
        {
            if (members[i] == caster || !_instance!.TryGetEntity(members[i], out var member) || member.Dead) continue;
            if (GridDistance.Chebyshev(centre, member.Cell) > radius) continue;
            support.LastSupportMs = _nowMs;
            return;
        }
    }

    /// <summary>The leader of support runs here took a same-map warp from <paramref name="from"/>: they walk onto it after them (a teleport or a knockback is no warp cell: they walk to the leader).</summary>
    private void OnLeaderWarped(EntityId leader, GridCell from)
    {
        var warps = _instance!.Grid.Warps;
        var warp = false;
        for (var i = 0; i < warps.Count && !warp; i++)
            warp = warps[i].Cell.X == from.X && warps[i].Cell.Y == from.Y && string.Equals(warps[i].TargetMapId, _instance.MapId, StringComparison.Ordinal);
        if (!warp) return;
        for (var i = 0; i < _runs.Count; i++)
        {
            if (_runs.Values[i].Support is not { } support || support.Leader != leader) continue;
            support.Warp = from;
            _runs.Values[i].Wake = true;
        }
    }
}
