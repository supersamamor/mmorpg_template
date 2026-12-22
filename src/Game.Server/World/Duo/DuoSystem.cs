using Game.Server.World.Auras;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.Quests;
using Game.Shared.Duo;
using Game.Shared.Protocol;
using Game.Shared.Time;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Duo;

/// <summary>
/// The duo bond's part of each map instance's tick (T-1019, ARCHITECTURE §6.16). Bonds are made and broken off the tick, by the duo service; this system reads
/// who is bonded from the shared <see cref="DuoRoster"/> and does what needs the map:
/// <list type="bullet">
/// <item><b>Affinity from kills</b>: on <see cref="MonsterKilled"/>, a bond of a credited player earns <c>duo.affinity.per_kill</c> points when both of the two are
/// alive on this instance and within <c>duo.range</c> of the death cell: once per kill, whoever of the two was credited. The points go to the roster with the game
/// day and the live events' <c>affinity</c> bonus of this tick; the service counts them under the daily cap.</item>
/// <item><b>The check-in</b> (<see cref="DuoCheckIn"/>): both alive on this instance and within <c>duo.range</c> of each other: <see cref="DuoCheckedIn"/> (the quests'
/// <c>duo_check_in</c> objective) and the day's check-in points.</item>
/// <item><b>A cleared duo map</b> (T-1021): <see cref="Instances.DungeonCleared"/> on a map with <c>instance: duo</c> is the check-in of the two inside.</item>
/// <item><b>The teleport</b> (<see cref="DuoTeleport"/>): refused <c>locked</c>, <c>on_cooldown</c>, <c>dead</c>, <c>in_combat</c>, <c>partner_away</c>,
/// <c>unreached_map</c> (the partner's map is not one the caster has been on) and <c>already_there</c>; else a warp to the partner's cell, and the cooldown starts.</item>
/// <item><b>The revive</b> (<see cref="DuoRevive"/>): refused <c>locked</c>, <c>on_cooldown</c>, <c>dead</c>, <c>too_far</c> (another map), <c>not_dead</c> and
/// <c>too_far</c> (beyond the revive skill's range); else combat is asked to run the skill's effects on the partner (<see cref="DuoSkillRequested"/>), and the cooldown starts.</item>
/// <item><b>The shared-EXP status</b>: every <c>statusIntervalTicks</c>, each bonded player whose bond has unlocked it and whose partner is alive and within
/// <c>duo.range</c> on this instance is asked to hold <c>duo.exp_status.status_id</c> (<see cref="AuraCovered"/>, the aura's own road: combat holds it with the
/// partner as its applier); one that no longer is has it ended (<see cref="AuraUncovered"/>).</item>
/// <item><b>Where they are</b>: at the same pace each bonded player's map, cell and dead flag go to the roster (for the partner's panel and the teleport), and the map
/// joins the maps the player has reached.</item>
/// </list>
/// It calls no other system (hard rule 7). A tick without an intent costs one comparison; every <c>statusIntervalTicks</c> it looks once at each player.
/// </summary>
public sealed class DuoSystem : ITickSystem, Reload.IContentReloadable
{
    private static readonly IReadOnlyCollection<Type> Owned = [typeof(DuoCheckIn), typeof(DuoTeleport), typeof(DuoRevive)];

    private readonly DuoRoster _roster;
    private readonly IPlayerProgressionStore _progressions;
    private readonly IClock _clock;
    private readonly int _statusIntervalTicks;
    private readonly HashSet<long> _covered = new();      // players this system asked combat to hold the status on
    private readonly List<long> _counted = new();         // the bonds one kill has paid already
    private readonly List<long> _gone = new();
    private DuoContent _content;
    private MapInstance? _instance;

    /// <summary>Creates the system over the shared <paramref name="roster"/>; <paramref name="clock"/> times the cooldowns (the server's monotonic clock, as for items).</summary>
    public DuoSystem(DuoRoster roster, DuoContent content, IPlayerProgressionStore progressions, IClock clock, int statusIntervalTicks)
    {
        _roster = roster ?? throw new ArgumentNullException(nameof(roster));
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _progressions = progressions ?? throw new ArgumentNullException(nameof(progressions));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _statusIntervalTicks = Math.Max(1, statusIntervalTicks);
    }

    /// <inheritdoc />
    public string Name => "duo";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => Owned;

    /// <summary>T-801: the new duo rules (the duo service outside the tick keeps its own until a restart, as the party service does).</summary>
    public void Reload(Reload.ServerContent next) => _content = next.Duo;

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        if (!ReferenceEquals(_instance, context.Instance))
        {
            _instance = context.Instance;
            _instance.Events.Subscribe<MonsterKilled>(e => OnKilled(context, e));
            _instance.Events.Subscribe<Instances.DungeonCleared>(e => OnCleared(context, e));
        }
        var intents = context.Intents;
        for (var i = 0; i < intents.Count; i++)
        {
            if (!_instance.TryGetEntity(intents[i].Entity, out var player) || player.Kind != EntityKind.Player) continue;
            switch (intents[i])
            {
                case DuoCheckIn: CheckIn(context, player); break;
                case DuoTeleport: Teleport(context, player); break;
                case DuoRevive: Revive(context, player); break;
            }
        }
        if (context.TickNumber % _statusIntervalTicks == 0) Refresh(context);
    }

    // ---- affinity from kills ---------------------------------------------------------------------------------------------------------------

    private void OnKilled(TickContext context, MonsterKilled e)
    {
        var points = _content.Balance.Affinity.PerKill;
        if (points <= 0 || !_roster.Any || e.Credited.Count == 0) return;
        _counted.Clear();
        for (var i = 0; i < e.Credited.Count; i++)
        {
            if (_roster.Of(e.Credited[i]) is not { Partner: { } partnerId } view || _counted.Contains(view.Bond)) continue;
            if (!Near(e.Credited[i], e.Cell) || !Near(partnerId, e.Cell)) continue;
            _counted.Add(view.Bond);
            _roster.Earn(new DuoEarned(view.Bond, GameDay(context), points, context.Bonuses.Percent(BonusKinds.Affinity), false, e.Credited[i]));
        }
    }

    /// <summary>
    /// T-1021: a duo's map (<c>instance: duo</c>) was cleared: that is the two's check-in for the day, wherever they stand in it and dead or alive, as if one of
    /// them had pressed Check in: <see cref="DuoCheckedIn"/> for the quests and the day's check-in points for the bond. The button works as before.
    /// </summary>
    private void OnCleared(TickContext context, Instances.DungeonCleared e)
    {
        if (e.Mode != MapInstanceModes.Duo) return;
        _counted.Clear();
        for (var i = 0; i < e.Players.Count; i++)
        {
            if (_roster.Of(e.Players[i]) is not { Partner: { } partnerId } view || _counted.Contains(view.Bond)) continue;
            if (!e.Players.Contains(partnerId)) continue;   // the partner left before the end: no check-in together
            _counted.Add(view.Bond);
            context.Publish(new DuoCheckedIn(e.Players[i], partnerId));
            _roster.Earn(new DuoEarned(view.Bond, GameDay(context), 0, context.Bonuses.Percent(BonusKinds.Affinity), true, e.Players[i]));
        }
    }

    /// <summary>True when the player <paramref name="id"/> is alive on this instance and within <c>duo.range</c> of <paramref name="cell"/>.</summary>
    private bool Near(EntityId id, GridCell cell) =>
        _instance!.TryGetEntity(id, out var entity) && entity.Kind == EntityKind.Player && !entity.Dead &&
        GridDistance.Chebyshev(entity.Cell, cell) <= _content.Balance.Range;

    private static long GameDay(TickContext context) => context.Calendar.Known ? context.Calendar.GameDay : 0;

    // ---- intents ---------------------------------------------------------------------------------------------------------------------------

    private void CheckIn(TickContext context, Entity player)
    {
        const string intent = MessageTypes.DuoCheckIn;
        if (_roster.Of(player.Id) is not { } view)
        {
            Refuse(context, player, intent, DuoReasons.NotBonded);
            return;
        }
        if (view.Partner is not { } partnerId)
        {
            Refuse(context, player, intent, DuoReasons.PartnerAway);
            return;
        }
        if (!_instance!.TryGetEntity(partnerId, out var partner) || GridDistance.Chebyshev(player.Cell, partner.Cell) > _content.Balance.Range)
        {
            Refuse(context, player, intent, DuoReasons.TooFar);
            return;
        }
        if (player.Dead || partner.Dead)
        {
            Refuse(context, player, intent, DuoReasons.Dead);
            return;
        }
        context.Publish(new DuoCheckedIn(player.Id, partnerId));
        _roster.Earn(new DuoEarned(view.Bond, GameDay(context), 0, context.Bonuses.Percent(BonusKinds.Affinity), true, player.Id));
    }

    private void Teleport(TickContext context, Entity player)
    {
        const string intent = MessageTypes.DuoTeleport;
        if (Ready(context, player, intent, DuoUnlocks.Teleport) is not { } view) return;
        if (player.Dead)
        {
            Refuse(context, player, intent, DuoReasons.Dead);
            return;
        }
        if (player.InCombatUntilMs > context.SimTimeMs)
        {
            Refuse(context, player, intent, DuoReasons.InCombat);
            return;
        }
        string map;
        GridCell cell;
        if (view.Partner is { } partnerId && _instance!.TryGetEntity(partnerId, out var partner)) (map, cell) = (_instance.MapId, partner.Cell);
        else if (view.Partner is { } away && _roster.StatusOf(away) is { } status) (map, cell) = (status.MapId, status.Cell);
        else
        {
            Refuse(context, player, intent, DuoReasons.PartnerAway);
            return;
        }
        // T-1020: nobody teleports into a private instance: not into the partner's from outside, and not from one instance of a map into another. Inside the
        // same instance the partner is an entity of this one, and the teleport is the same-map one.
        if (_instance!.World.IsPrivate(map) && !(view.Partner is { } inside && _instance.TryGetEntity(inside, out _)))
        {
            Refuse(context, player, intent, DuoReasons.Instance);
            return;
        }
        var here = string.Equals(map, _instance!.MapId, StringComparison.Ordinal);
        // A map of the world the caster has stood on before.
        if (!here && !(_progressions.TryGet(player.Id, out var state) && state.ReachedMaps.Contains(map)))
        {
            Refuse(context, player, intent, DuoReasons.UnreachedMap);
            return;
        }
        // T-1025: on a channeled map the partner may stand on the same cell of another channel; that is not "already there".
        var sameChannel = here && view.Partner is { } beside && _instance.TryGetEntity(beside, out _);
        if (here && cell.X == player.Cell.X && cell.Y == player.Cell.Y && (sameChannel || !_instance.World.IsChanneled(map)))
        {
            Refuse(context, player, intent, DuoReasons.AlreadyThere);
            return;
        }
        // T-1025: toward the partner, so on a channeled map the teleport lands on the partner's channel while that has room.
        if (view.Partner is { } toward) context.WarpToward(player.Id, map, cell, toward);
        else context.Warp(player.Id, map, cell);
        context.Publish(new Teleported(player.Id, map, cell));
        _roster.StartCooldown(player.Id, view.Self, DuoUnlocks.Teleport, _clock.NowMilliseconds + Math.Max(0, _content.Balance.Teleport!.CooldownMs));
    }

    private void Revive(TickContext context, Entity player)
    {
        const string intent = MessageTypes.DuoRevive;
        if (Ready(context, player, intent, DuoUnlocks.Revive) is not { } view) return;
        if (player.Dead)
        {
            Refuse(context, player, intent, DuoReasons.Dead);
            return;
        }
        if (view.Partner is not { } partnerId)
        {
            Refuse(context, player, intent, DuoReasons.PartnerAway);
            return;
        }
        if (!_instance!.TryGetEntity(partnerId, out var partner))
        {
            Refuse(context, player, intent, DuoReasons.TooFar);
            return;
        }
        if (!partner.Dead)
        {
            Refuse(context, player, intent, DuoReasons.NotDead);
            return;
        }
        if (GridDistance.Chebyshev(player.Cell, partner.Cell) > _content.ReviveRange)
        {
            Refuse(context, player, intent, DuoReasons.TooFar);
            return;
        }
        var revive = _content.Balance.Revive!;
        context.Publish(new DuoSkillRequested(player.Id, partnerId, revive.SkillId));
        _roster.StartCooldown(player.Id, view.Self, DuoUnlocks.Revive, _clock.NowMilliseconds + Math.Max(0, revive.CooldownMs));
    }

    /// <summary>The player's bond when its level has <paramref name="unlock"/> and the player's cooldown of it is over; else null after a refusal.</summary>
    private DuoView? Ready(TickContext context, Entity player, string intent, string unlock)
    {
        if (_roster.Of(player.Id) is not { } view)
        {
            Refuse(context, player, intent, DuoReasons.NotBonded);
            return null;
        }
        if (!DuoRules.Unlocked(_content.Balance, unlock, view.Level))
        {
            Refuse(context, player, intent, DuoReasons.Locked);
            return null;
        }
        var left = _roster.ReadyAt(view.Self, unlock) - _clock.NowMilliseconds;
        if (left > 0)
        {
            context.Publish(new DuoRefused(player.Id, intent, DuoReasons.OnCooldown, left));
            return null;
        }
        return view;
    }

    private static void Refuse(TickContext context, Entity player, string intent, string reason) => context.Publish(new DuoRefused(player.Id, intent, reason));

    // ---- where they are, and the shared-EXP status --------------------------------------------------------------------------------------------

    private void Refresh(TickContext context)
    {
        var any = _roster.Any;
        var instance = _instance!;
        var players = instance.Players;
        var statusId = _content.Balance.ExpStatus?.StatusId;
        for (var i = 0; i < players.Count; i++)
        {
            var player = players[i];
            // The maps a player has reached are kept for everyone, bonded or not: a bond made later may teleport to any of them.
            if (_progressions.TryGet(player.Id, out var state) && !state.ReachedMaps.Contains(instance.MapId)) state.ReachedMaps.Add(instance.MapId);
            var view = any ? _roster.Of(player.Id) : null;
            if (view is not null) _roster.Report(player.Id, new DuoStatus(instance.MapId, player.Cell, player.Dead));
            if (statusId is null) continue;
            var should = view is { Partner: { } partnerId } && DuoRules.Unlocked(_content.Balance, DuoUnlocks.ExpStatus, view.Level) && !player.Dead &&
                instance.TryGetEntity(partnerId, out var partner) && !partner.Dead && GridDistance.Chebyshev(player.Cell, partner.Cell) <= _content.Balance.Range;
            var held = Held(player, statusId);
            if (should)
            {
                if (!held) context.Publish(new AuraCovered(view!.Partner!.Value, player.Id, statusId, 1));
                _covered.Add(player.Id.Value);
            }
            else if (_covered.Remove(player.Id.Value) && held)
            {
                context.Publish(new AuraUncovered(player.Id, statusId));
            }
        }
        if (_covered.Count == 0) return;
        // Those who left the instance took the status along; it ended when they arrived elsewhere (StatusEndReasons.Warped).
        _gone.Clear();
        foreach (var id in _covered)
            if (!instance.TryGetEntity(new EntityId(id), out _)) _gone.Add(id);
        for (var i = 0; i < _gone.Count; i++) _covered.Remove(_gone[i]);
    }

    private static bool Held(Entity entity, string statusId) =>
        entity.Statuses is { IsEmpty: false } set && string.Equals(set.MapId, entity.MapId, StringComparison.Ordinal) && set.Find(statusId) is { Held: true };
}
