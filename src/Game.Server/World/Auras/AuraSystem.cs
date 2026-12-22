using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Progression;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Auras;

/// <summary>
/// Auras (T-1007, ARCHITECTURE §6.3): a bearer keeps a status on those of a side who stand near it, for as long as they do. A passive skill's
/// auras are active while a player has the skill learned; a status's while its bearer has the status. This system only works out who is
/// covered, every <c>auras.refresh_ticks</c> ticks, and asks combat to hold or end the statuses (<see cref="AuraCovered"/>,
/// <see cref="AuraUncovered"/>): a status is changed by the effect runner's host alone (hard rule 7: this system calls nobody). It owns no
/// intents and changes no entity but <see cref="Entity.Auras"/>.
/// </summary>
/// <remarks>
/// <para><b>Who is covered.</b> <c>party</c>: the bearer itself, then the members of its party (read from the <see cref="Party.PartyRoster"/>,
/// as a trigger's <c>party</c> target is) who are players, alive, on this instance and within the aura's radius (Chebyshev). A bearer in no
/// party, and a monster, covers only itself; summons are never covered. <c>enemies</c>: the living players and monsters of the other side
/// within the radius, never a player standing in a safe zone, and none at all while the bearer is a player standing in one (as it cannot cast a
/// hostile skill from there); with <c>only_debuffed</c>, only those that have a debuff no aura holds. No line of sight is asked: an aura is a
/// presence, not a shot. A dead bearer covers nobody.</para>
/// <para><b>One status, several bearers.</b> An entity has a status once. When several auras would hold the same status on it the highest
/// level wins; between equal levels the bearer that holds it now keeps it, else the lowest bearer entity id. It stays until the last of
/// them stops covering the entity; when the holder goes and another still covers, the status is taken over without ending.</para>
/// <para><b>When.</b> A refresh compares what is wanted with what the entities have and raises only the differences; combat applies them on
/// its next tick. So entering or leaving an aura is felt at most <c>refresh_ticks</c> + 1 ticks later. A bearer that dies, leaves the
/// instance, learns or resets its skills, or gains or loses a status that carries an aura, sets off a refresh on the next tick.</para>
/// <para><b>Order</b>: bearers by entity id; a bearer's learned auras (skill id, then list order) before its statuses' (application order,
/// then list order); an aura's targets by distance from the bearer, then entity id. <c>AuraCovered</c> is raised by target entity id, then
/// status id; <c>AuraUncovered</c> after them, in the same order. No random number is drawn.</para>
/// <para><b>Caps</b> (<c>balance.yaml</c> <c>auras</c>): a bearer's auras past <c>max_per_bearer</c> are left out (counted in
/// <see cref="Capped"/>), and an aura covers at most <c>max_targets</c> entities, the bearer first, then the nearest.</para>
/// <para><b>Cost.</b> The system keeps a list of the entities that have an aura; with nobody on it a tick is two comparisons. An event about
/// an entity without auras costs a check of that list (or of one flag for status events). A refresh allocates nothing: its lists are
/// reused, and only a change of coverage allocates (its event). An <c>enemies</c> aura looks at every entity of the instance once per
/// refresh, as an <c>area</c> effect does; a <c>party</c> aura only at the party's members.</para>
/// </remarks>
public sealed class AuraSystem : ITickSystem, Reload.IContentReloadable
{
    private EffectLibrary _effects;
    private AuraBalanceDef _balance;
    private readonly IPlayerProgressionStore _progressions;
    private readonly Party.PartyRoster? _parties;
    private readonly List<long> _bearers = new();                       // entity ids that may have an aura, sorted
    private readonly List<Wanted> _wanted = new();
    private List<Kept> _kept = new();                                   // what the last refresh wanted held, by target id, then status id
    private List<Kept> _next = new();
    private readonly List<(int Distance, long Id)> _near = new();
    private readonly List<(string SkillId, int Level)> _learned = new();
    private MapInstance? _instance;
    private bool[] _safe = [];
    private int _untilRefresh;
    private bool _dirty;

    /// <summary>
    /// Creates the system for one instance over the compiled content (<paramref name="effects"/>: the skills' and statuses' auras) and the
    /// <c>auras</c> numbers; <paramref name="progressions"/> is the shared store it reads a player's learned skills from, and
    /// <paramref name="parties"/> the roster the party service writes (null: nobody is ever in a party).
    /// </summary>
    public AuraSystem(EffectLibrary effects, AuraBalanceDef balance, IPlayerProgressionStore progressions, Party.PartyRoster? parties = null)
    {
        _effects = effects ?? throw new ArgumentNullException(nameof(effects));
        _balance = Checked(balance);
        _progressions = progressions ?? throw new ArgumentNullException(nameof(progressions));
        _parties = parties;
    }

    /// <summary>T-801: the new auras and caps. The players come back right after (<c>EntityEnteredMap</c>) and get their lists from the new content.</summary>
    public void Reload(Reload.ServerContent next)
    {
        _effects = next.Combat.Effects;
        _balance = Checked(next.Balance.Auras);
        _bearers.Clear();
        _kept.Clear();
        _untilRefresh = 0;
        _dirty = false;
    }

    /// <inheritdoc />
    public string Name => "auras";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => [];

    /// <summary>Refreshes run so far.</summary>
    public long Refreshes { get; private set; }

    /// <summary>Requests to hold a status raised so far (an <see cref="AuraCovered"/> each).</summary>
    public long Covered { get; private set; }

    /// <summary>Requests to end a status raised so far (an <see cref="AuraUncovered"/> each).</summary>
    public long Uncovered { get; private set; }

    /// <summary>Auras left out of a refresh so far because their bearer was over <c>max_per_bearer</c> (once per refresh each).</summary>
    public long Capped { get; private set; }

    /// <summary>Entities the system looks at on a refresh: those that have, or lately had, an aura.</summary>
    public int Bearers => _bearers.Count;

    /// <summary>Statuses the last refresh wanted held (one per entity and status).</summary>
    public int Held => _kept.Count;

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        if (!ReferenceEquals(_instance, context.Instance)) Setup(context.Instance);
        if (_bearers.Count == 0 && _kept.Count == 0)
        {
            _untilRefresh = 0;   // nobody has an aura: nothing to do, and the first one is seen on the next tick
            _dirty = false;
            return;
        }
        if (!_dirty && --_untilRefresh > 0) return;
        _dirty = false;
        _untilRefresh = _balance.RefreshTicks;
        Refresh(context);
    }

    private void Setup(MapInstance instance)
    {
        _instance = instance;
        var grid = instance.Grid;
        _safe = new bool[grid.Width * grid.Height];
        foreach (var zone in grid.Zones)
        {
            if (zone.Kind != ZoneKinds.Safe) continue;
            for (var y = Math.Max(0, zone.Area.Y); y < Math.Min(grid.Height, zone.Area.Y + zone.Area.H); y++)
            for (var x = Math.Max(0, zone.Area.X); x < Math.Min(grid.Width, zone.Area.X + zone.Area.W); x++)
                _safe[y * grid.Width + x] = true;
        }

        var events = instance.Events;
        events.Subscribe<EntityEnteredMap>(e =>
        {
            if (e.Kind == EntityKind.Player && instance.TryGetEntity(e.Entity, out var player)) Learned(player);
        });
        events.Subscribe<EntityLeftMap>(e =>
        {
            if (_bearers.Count > 0 && IsBearer(e.Entity.Value)) _dirty = true;
        });
        events.Subscribe<EntityDied>(e =>
        {
            if (_bearers.Count > 0 && IsBearer(e.Entity.Value)) _dirty = true;
        });
        events.Subscribe<PlayerProgressed>(e =>
        {
            if (e.Change is SkillLearned && instance.TryGetEntity(e.Player, out var player)) Learned(player);
        });
        events.Subscribe<SkillsReset>(e =>
        {
            if (instance.TryGetEntity(e.Player, out var player)) Learned(player);
        });
        events.Subscribe<StatusApplied>(e =>
        {
            if (!CarriesAura(e.StatusId)) return;
            AddBearer(e.Target.Value);
            _dirty = true;
        });
        events.Subscribe<StatusRemoved>(e =>
        {
            if (CarriesAura(e.StatusId)) _dirty = true;
        });
        events.Subscribe<StatusExpired>(e =>
        {
            if (CarriesAura(e.StatusId)) _dirty = true;
        });

        // Whoever was here before this system first ran.
        foreach (var player in instance.Players) Learned(player);
        foreach (var entity in instance.Entities)
            if (HasStatusAuras(entity)) AddBearer(entity.Id.Value);
    }

    // ---- who has which auras -------------------------------------------------------------------------------------------------------

    /// <summary>True for a status that carries an aura; one flag says no when the content has none.</summary>
    private bool CarriesAura(string statusId) => _effects.HasStatusAuras && _effects.TryGetStatus(statusId, out var status) && status.Auras.Count > 0;

    private static bool HasStatusAuras(Entity entity) =>
        entity.Statuses is { HasAuras: true } set && string.Equals(set.MapId, entity.MapId, StringComparison.Ordinal);

    private bool IsBearer(long id) => _bearers.BinarySearch(id) >= 0;

    private void AddBearer(long id)
    {
        var index = _bearers.BinarySearch(id);
        if (index < 0) _bearers.Insert(~index, id);
    }

    /// <summary>
    /// Brings <see cref="Entity.Auras"/> in line with the passive skills the player has learned now: null when none of them has an aura. Runs
    /// when a player arrives, learns a skill or resets its skills, never per tick.
    /// </summary>
    private void Learned(Entity player)
    {
        if (player.Kind != EntityKind.Player) return;
        _learned.Clear();
        var count = 0;
        if (_progressions.TryGet(player.Id, out var state))
        {
            foreach (var pair in state.Skills)
            {
                if (pair.Value < 1 || !_effects.TryGetSkill(pair.Key, out var skill) || !skill.Def.Passive || skill.Auras.Count == 0) continue;
                _learned.Add((pair.Key, pair.Value));
                count += skill.Auras.Count;
            }
        }
        if (count == 0)
        {
            if (player.Auras is not null) _dirty = true;   // it had some: what they held goes at the next refresh
            player.Auras = null;
            return;
        }
        _learned.Sort(static (a, b) => string.CompareOrdinal(a.SkillId, b.SkillId));
        var auras = new CompiledAura[count];
        var levels = new int[count];
        var at = 0;
        foreach (var (skillId, level) in _learned)
        {
            _effects.TryGetSkill(skillId, out var skill);
            foreach (var aura in skill.Auras)
            {
                auras[at] = aura;
                levels[at++] = level;
            }
        }
        player.Auras = new EntityAuras(auras, levels);
        AddBearer(player.Id.Value);
        _dirty = true;
    }

    // ---- the refresh ---------------------------------------------------------------------------------------------------------------

    /// <summary>What every aura wants held, compared with what the entities have: the differences are raised for combat.</summary>
    private void Refresh(TickContext context)
    {
        var instance = context.Instance;
        Refreshes++;
        _wanted.Clear();
        for (var b = 0; b < _bearers.Count; b++)
        {
            if (!instance.TryGetEntity(new EntityId(_bearers[b]), out var bearer) || (bearer.Auras is null && !HasStatusAuras(bearer)))
            {
                _bearers.RemoveAt(b--);   // gone, or without an aura now: it comes back on the list when it gets one
                continue;
            }
            if (bearer.Dead || bearer.Stats is null) continue;
            var count = 0;
            if (bearer.Auras is { } learned)
            {
                var auras = learned.Auras;
                for (var i = 0; i < auras.Count; i++)
                {
                    if (count++ < _balance.MaxPerBearer) Cover(instance, bearer, auras[i], learned.Levels[i]);
                    else Capped++;
                }
            }
            if (!HasStatusAuras(bearer)) continue;
            var active = bearer.Statuses!.Active;
            for (var a = 0; a < active.Count; a++)
            {
                var auras = active[a].Status.Auras;
                for (var i = 0; i < auras.Count; i++)
                {
                    if (count++ < _balance.MaxPerBearer) Cover(instance, bearer, auras[i], active[a].Level);
                    else Capped++;
                }
            }
        }

        _wanted.Sort(WantedOrder);
        _next.Clear();
        for (var i = 0; i < _wanted.Count;)
        {
            // One group: everything that wants this status on this entity, the highest level first, then the lowest bearer id.
            var first = _wanted[i];
            var held = instance.TryGetEntity(new EntityId(first.Target), out var target) ? HeldOn(target, first.Status.Id) : null;
            var holder = held is not null && held.Level == first.Level ? held.Source.Id : 0;   // 0: nobody holds it at the winning level
            var keeps = false;
            var j = i;
            for (; j < _wanted.Count && _wanted[j].Target == first.Target && ReferenceEquals(_wanted[j].Status, first.Status); j++)
                keeps |= holder != 0 && _wanted[j].Level == first.Level && _wanted[j].Bearer == holder;
            if (!keeps)
            {
                Covered++;
                context.Publish(new AuraCovered(new EntityId(first.Bearer), new EntityId(first.Target), first.Status.Id, first.Level));
            }
            _next.Add(new Kept(first.Target, first.Status.Id));
            i = j;
        }

        // What the last refresh wanted and this one does not: let go, if an aura still holds it there.
        var n = 0;
        for (var k = 0; k < _kept.Count; k++)
        {
            var kept = _kept[k];
            var order = -1;
            while (n < _next.Count && (order = Compare(_next[n], kept)) < 0) n++;
            if (n < _next.Count && order == 0) continue;
            if (!instance.TryGetEntity(new EntityId(kept.Target), out var target) || HeldOn(target, kept.StatusId) is null) continue;   // it ended some other way (death, a warp)
            Uncovered++;
            context.Publish(new AuraUncovered(new EntityId(kept.Target), kept.StatusId));
        }
        (_kept, _next) = (_next, _kept);
        _next.Clear();
        _wanted.Clear();
    }

    /// <summary>The status <paramref name="statusId"/> on <paramref name="entity"/> if an aura holds it, else null.</summary>
    private static ActiveStatus? HeldOn(Entity entity, string statusId)
    {
        if (entity.Statuses is not { IsEmpty: false } set || !string.Equals(set.MapId, entity.MapId, StringComparison.Ordinal)) return null;
        return set.Find(statusId) is { Held: true } active ? active : null;
    }

    /// <summary>Notes whom one aura of <paramref name="bearer"/> covers now (class remarks: "Who is covered").</summary>
    private void Cover(MapInstance instance, Entity bearer, CompiledAura aura, int level)
    {
        if (!_effects.TryGetStatus(aura.StatusId, out var status)) return;   // validated content has every status
        var room = _balance.MaxTargets;
        var near = _near;
        near.Clear();
        if (aura.Side == AuraSide.Party)
        {
            _wanted.Add(new Wanted(bearer.Id.Value, status, bearer.Id.Value, level));   // the bearer itself, always first
            room--;
            if (room <= 0 || bearer.Kind != EntityKind.Player || _parties?.Of(bearer.Id) is not { } party) return;
            var members = party.Members;
            for (var m = 0; m < members.Count; m++)
            {
                if (members[m] == bearer.Id || !instance.TryGetEntity(members[m], out var member)) continue;
                if (member.Kind != EntityKind.Player || member.Side != bearer.Side || !Here(instance, member)) continue;   // T-1026: a party's aura does not cross teams
                var distance = GridDistance.Chebyshev(bearer.Cell, member.Cell);
                if (distance <= aura.Radius) near.Add((distance, member.Id.Value));
            }
        }
        else
        {
            if (bearer.Kind == EntityKind.Player && InSafeZone(instance, bearer.Cell)) return;
            var entities = instance.Entities;
            for (var e = 0; e < entities.Count; e++)
            {
                var other = entities[e];
                if (other.Kind is not (EntityKind.Player or EntityKind.Monster) || other.Side == bearer.Side || !Here(instance, other)) continue;   // T-1026: by side
                var distance = bearer.ReachTo(other);   // T-1043: body edge to body edge
                if (distance > aura.Radius) continue;
                if (other.Kind == EntityKind.Player && InSafeZone(instance, other.Cell)) continue;
                if (aura.OnlyDebuffed && !Debuffed(other)) continue;
                near.Add((distance, other.Id.Value));
            }
        }
        if (near.Count > 1) near.Sort(NearOrder);
        for (var i = 0; i < near.Count && i < room; i++) _wanted.Add(new Wanted(near[i].Id, status, bearer.Id.Value, level));
        near.Clear();
    }

    /// <summary>Alive, with stats (so combat tracks it) and on this instance (not on its way out).</summary>
    private static bool Here(MapInstance instance, Entity entity) =>
        !entity.Dead && entity.Stats is not null && string.Equals(entity.MapId, instance.MapId, StringComparison.Ordinal);

    /// <summary>A debuff from another source: any debuff no aura holds (so two auras cannot keep each other's condition true).</summary>
    private static bool Debuffed(Entity entity)
    {
        if (entity.Statuses is not { IsEmpty: false } set || !string.Equals(set.MapId, entity.MapId, StringComparison.Ordinal)) return false;
        var active = set.Active;
        for (var i = 0; i < active.Count; i++)
            if (active[i].Status.Def.Debuff && !active[i].Held) return true;
        return false;
    }

    private bool InSafeZone(MapInstance instance, GridCell cell)
    {
        var grid = instance.Grid;
        return grid.InBounds(cell.X, cell.Y) && _safe[cell.Y * grid.Width + cell.X];
    }

    private static AuraBalanceDef Checked(AuraBalanceDef balance)
    {
        ArgumentNullException.ThrowIfNull(balance);
        if (balance.RefreshTicks < 1) throw new ArgumentOutOfRangeException(nameof(balance), "auras.refresh_ticks must be at least 1.");
        if (balance.MaxPerBearer < 1) throw new ArgumentOutOfRangeException(nameof(balance), "auras.max_per_bearer must be at least 1.");
        if (balance.MaxTargets < 1) throw new ArgumentOutOfRangeException(nameof(balance), "auras.max_targets must be at least 1.");
        return balance;
    }

    private static int Compare(Kept x, Kept y) => x.Target != y.Target ? x.Target.CompareTo(y.Target) : string.CompareOrdinal(x.StatusId, y.StatusId);

    // Cached delegates: sorting with them allocates nothing.
    private static readonly Comparison<(int Distance, long Id)> NearOrder =
        static (a, b) => a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.Id.CompareTo(b.Id);

    /// <summary>By target id, then status id; within one status on one target the highest level first, then the lowest bearer id.</summary>
    private static readonly Comparison<Wanted> WantedOrder = static (x, y) =>
    {
        if (x.Target != y.Target) return x.Target.CompareTo(y.Target);
        var status = string.CompareOrdinal(x.Status.Id, y.Status.Id);
        if (status != 0) return status;
        if (x.Level != y.Level) return y.Level.CompareTo(x.Level);
        return x.Bearer.CompareTo(y.Bearer);
    };

    /// <summary>One aura wants <c>Status</c> on <c>Target</c>, for <c>Bearer</c> at <c>Level</c>.</summary>
    private readonly record struct Wanted(long Target, CompiledStatus Status, long Bearer, int Level);

    /// <summary>A status the last refresh wanted held on an entity.</summary>
    private readonly record struct Kept(long Target, string StatusId);
}
