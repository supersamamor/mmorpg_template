using Game.Server.World.Effects;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.GroundZones;

/// <summary>
/// Ground zones (T-1008, ARCHITECTURE §6.3): the timed areas the effect <c>zone</c> leaves on a map. This system keeps them, and only decides:
/// when one arms, who enters it, when it ticks and when it ends. It asks combat to run the effects with <see cref="ZoneTriggered"/>, the way
/// the trigger system asks for a trigger's (hard rule 7: it hears <see cref="ZoneRequested"/> on the bus and calls nobody). It owns no intents
/// and changes no entity. A ground zone is not an entity either; the AOI hears <see cref="ZonePlaced"/> and <see cref="ZoneEnded"/> and shows the zones that
/// are not hidden to the observers in view (T-1081).
/// </summary>
/// <remarks>
/// <para><b>Life of a zone.</b> Placed on the tick after its skill resolved (<see cref="ZonePlaced"/>); armed <c>arm_delay_ms</c> later
/// (<see cref="ZoneArmed"/>; with no delay, on the tick it is placed); it then lasts its duration and ends with <see cref="ZoneEnded"/>:
/// <c>expired</c> when its time is up (its <c>on_expire</c> is asked for first), <c>spent</c> when <c>on_enter</c> fired <c>max_triggers</c>
/// times, <c>replaced</c> under a cap, <c>caster_gone</c> when its caster is no longer on the map instance. A caster that died is still
/// there: its zones go on, and combat runs them with the dead caster's numbers.</para>
/// <para><b>Who is inside.</b> A living player or monster of the zone's side (relative to its caster's side when it was placed) within the
/// radius (Chebyshev) of its cell and in line of sight of that cell, never a player standing in a safe zone for a zone that acts on enemies:
/// the rules of an <c>area</c>. With <c>only_moving</c> / <c>only_casting</c> an entity inside counts for <c>on_enter</c> and <c>on_tick</c>
/// only while it has a walk under way or a cast with a cast time running, which this system learns from the movement and cast events.</para>
/// <para><b>Per tick</b>, for each zone in the order they were placed: arm it if due; <c>on_enter</c> for each entity inside that has not
/// fired during its stay, by entity id (an entity that leaves and comes back fires again); <c>on_tick</c> for each entity inside, by entity
/// id, when the interval is due (the first one interval after arming, the last at the end time, at most once per server tick); then the end
/// of its time. No random number is drawn.</para>
/// <para><b>Caps</b> (<c>balance.yaml</c> <c>zones</c>): placing a zone when its caster has <c>max_per_caster</c> ends that caster's oldest,
/// and when the instance has <c>max_per_instance</c> the instance's oldest (<c>replaced</c>). A duration is clamped to
/// <c>max_duration_ms</c>.</para>
/// <para><b>Cost.</b> With no zone and no request a tick is two comparisons. A zone with <c>on_enter</c> looks at every entity of the
/// instance once per tick, one with only <c>on_tick</c> once per interval, one with only <c>on_expire</c> never (combat collects its area
/// when it runs). Nothing is allocated while zones lie there: the lists are reused and zones are pooled; only what a zone does allocates
/// (its events). Who walks and who casts is tracked only when the content has a zone that asks
/// (<see cref="EffectLibrary.HasZoneFilters"/>).</para>
/// </remarks>
public sealed class GroundZoneSystem : ITickSystem, Reload.IContentReloadable
{
    private EffectLibrary _effects;
    private ZoneBalanceDef _balance;
    private readonly List<ZoneRequested> _requests = new();
    private readonly List<GroundZone> _zones = new();        // in the order they were placed: by zone id
    private readonly Stack<GroundZone> _pool = new();
    private readonly List<long> _inside = new();
    private readonly HashSet<long> _moving = new();
    private readonly HashSet<long> _casting = new();
    private MapInstance? _instance;
    private bool[] _safe = [];
    private bool _filters;
    private long _nextId = 1;
    private long _nowMs;

    /// <summary>
    /// Creates the system for one instance over the compiled content (<paramref name="effects"/>: whether any zone asks who walks or casts)
    /// and the <c>zones</c> numbers.
    /// </summary>
    public GroundZoneSystem(EffectLibrary effects, ZoneBalanceDef balance)
    {
        _effects = effects ?? throw new ArgumentNullException(nameof(effects));
        _balance = Checked(balance);
        _filters = effects.HasZoneFilters;
    }

    /// <summary>T-801: the new caps. Every zone is dropped without an event: its effects were compiled from the old content, and its caster was just taken off the map.</summary>
    public void Reload(Reload.ServerContent next)
    {
        _effects = next.Combat.Effects;
        _balance = Checked(next.Balance.Zones);
        _filters = _effects.HasZoneFilters;
        _requests.Clear();
        for (var i = 0; i < _zones.Count; i++) Release(_zones[i]);
        _zones.Clear();
        _moving.Clear();
        _casting.Clear();
    }

    /// <inheritdoc />
    public string Name => "zones";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => [];

    /// <summary>Ground zones lying on the instance now.</summary>
    public int Count => _zones.Count;

    /// <summary>Ground zones placed so far (a <see cref="ZonePlaced"/> each).</summary>
    public long Placed { get; private set; }

    /// <summary>Times a zone acted so far (a <see cref="ZoneTriggered"/> each).</summary>
    public long Triggered { get; private set; }

    /// <summary>Ground zones ended so far (a <see cref="ZoneEnded"/> each).</summary>
    public long Ended { get; private set; }

    /// <summary>Ground zones of <paramref name="caster"/> lying on the instance now.</summary>
    public int CountOf(EntityId caster)
    {
        var count = 0;
        for (var i = 0; i < _zones.Count; i++)
            if (_zones[i].Caster == caster) count++;
        return count;
    }

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        if (!ReferenceEquals(_instance, context.Instance)) Setup(context.Instance);
        if (_requests.Count == 0 && _zones.Count == 0) return;   // no zone anywhere: nothing to do
        _nowMs = context.SimTimeMs;
        if (_requests.Count > 0) Place(context);
        for (var i = 0; i < _zones.Count; i++)
        {
            if (Step(context, _zones[i])) continue;
            Release(_zones[i]);
            _zones.RemoveAt(i--);
        }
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
        events.Subscribe<ZoneRequested>(e => _requests.Add(e));
        // Who walks and who casts, for only_moving / only_casting: nothing is kept when no zone of the content asks.
        events.Subscribe<MovementStarted>(e =>
        {
            if (_filters) _moving.Add(e.Entity.Value);
        });
        events.Subscribe<MovementStopped>(e =>
        {
            if (_filters) _moving.Remove(e.Entity.Value);
        });
        events.Subscribe<SkillCastStarted>(e =>
        {
            if (_filters && e.CastMs > 0) _casting.Add(e.Caster.Value);   // a cast without a cast time is over at once and has no end event
        });
        events.Subscribe<SkillCastEnded>(e =>
        {
            if (_filters) _casting.Remove(e.Caster.Value);
        });
        events.Subscribe<EntityLeftMap>(e =>
        {
            if (!_filters || instance.TryGetEntity(e.Entity, out _)) return;   // a same-map warp: movement says that its walk stopped
            _moving.Remove(e.Entity.Value);
            _casting.Remove(e.Entity.Value);
        });
    }

    // ---- placing ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The zones asked for last tick, in the order they were asked: each is placed unless its caster left meanwhile. Under a cap the oldest
    /// zone goes first: the caster's own, then the instance's.
    /// </summary>
    private void Place(TickContext context)
    {
        var instance = context.Instance;
        for (var r = 0; r < _requests.Count; r++)
        {
            var request = _requests[r];
            if (!instance.TryGetEntity(request.Caster, out var caster)) continue;
            while (CountOf(request.Caster) >= _balance.MaxPerCaster) EndAt(context, OldestOf(request.Caster), GroundZoneEndReasons.Replaced);
            while (_zones.Count >= _balance.MaxPerInstance) EndAt(context, 0, GroundZoneEndReasons.Replaced);

            var def = request.Zone;
            var zone = _pool.Count > 0 ? _pool.Pop() : new GroundZone();
            zone.Id = _nextId++;
            zone.Caster = request.Caster;
            zone.CasterOnPlayerSide = caster.OnPlayerSide;
            zone.CasterSide = caster.Side;
            zone.Def = def;
            zone.Center = request.Center;
            zone.Level = request.Level;
            zone.ArmsAtMs = _nowMs + Math.Clamp(def.Zone.ArmDelayMs, 0, _balance.MaxDurationMs);
            zone.EndsAtMs = zone.ArmsAtMs + Math.Clamp(request.DurationMs, 1, _balance.MaxDurationMs);
            zone.NextTickMs = zone.ArmsAtMs + Math.Max(1, def.Zone.TickIntervalMs);
            _zones.Add(zone);
            Placed++;
            context.Publish(new ZonePlaced(zone.Id, zone.Caster, zone.CasterOnPlayerSide, zone.Center, def.Radius, def.Zone.Side, def.Zone.Hidden, zone.ArmsAtMs,
                zone.EndsAtMs, def.Zone.VfxAssetKey) { CasterSide = zone.CasterSide });
        }
        _requests.Clear();
    }

    private int OldestOf(EntityId caster)
    {
        for (var i = 0; i < _zones.Count; i++)
            if (_zones[i].Caster == caster) return i;
        return 0;
    }

    private void EndAt(TickContext context, int index, string reason)
    {
        End(context, _zones[index], reason);
        Release(_zones[index]);
        _zones.RemoveAt(index);
    }

    // ---- one zone, one tick ----------------------------------------------------------------------------------------------------------

    /// <summary>One zone's tick (class remarks: "Per tick"). False when it ended: the caller takes it off the list.</summary>
    private bool Step(TickContext context, GroundZone zone)
    {
        if (!context.Instance.TryGetEntity(zone.Caster, out _)) return End(context, zone, GroundZoneEndReasons.CasterGone);
        if (!zone.Armed)
        {
            if (_nowMs < zone.ArmsAtMs) return true;
            zone.Armed = true;
            context.Publish(new ZoneArmed(zone.Id));
        }

        var def = zone.Def;
        var scanned = false;
        if (def.OnEnter.Count > 0)
        {
            Scan(context.Instance, zone);
            scanned = true;
            if (!Enter(context, zone)) return End(context, zone, GroundZoneEndReasons.Spent);
        }
        if (def.OnTick.Count > 0 && _nowMs >= zone.NextTickMs && zone.NextTickMs <= zone.EndsAtMs)
        {
            if (!scanned) Scan(context.Instance, zone);
            for (var i = 0; i < _inside.Count; i++)
                if (Passes(def, _inside[i])) Trigger(context, zone, GroundZonePhases.Tick, new EntityId(_inside[i]));
            zone.NextTickMs += Math.Max(1, def.Zone.TickIntervalMs);
            if (zone.NextTickMs <= _nowMs) zone.NextTickMs = _nowMs + Math.Max(1, def.Zone.TickIntervalMs);   // an interval shorter than a server tick: once per tick
        }
        if (_nowMs < zone.EndsAtMs) return true;
        if (def.OnExpire.Count > 0) Trigger(context, zone, GroundZonePhases.Expire, null);
        return End(context, zone, GroundZoneEndReasons.Expired);
    }

    /// <summary>
    /// <c>on_enter</c> for whoever is inside and has not fired during this stay; who left is forgotten, so coming back fires again. False when
    /// <c>max_triggers</c> was reached: the zone is spent, and whoever would have been next gets nothing.
    /// </summary>
    private bool Enter(TickContext context, GroundZone zone)
    {
        var def = zone.Def;
        var stays = zone.Scratch;
        stays.Clear();
        for (var i = 0; i < _inside.Count; i++)
        {
            var id = _inside[i];
            if (zone.Fired.BinarySearch(id) >= 0)
            {
                stays.Add(id);
                continue;
            }
            if (!Passes(def, id)) continue;   // inside, but it neither walks nor casts yet: it may still fire later in this stay
            stays.Add(id);
            zone.Triggers++;
            Trigger(context, zone, GroundZonePhases.Enter, new EntityId(id));
            if (def.Zone.MaxTriggers is { } max && zone.Triggers >= max) return false;
        }
        (zone.Fired, zone.Scratch) = (stays, zone.Fired);
        return true;
    }

    /// <summary>Fills <see cref="_inside"/> with the entities inside <paramref name="zone"/> now (class remarks: "Who is inside"), by entity id.</summary>
    private void Scan(MapInstance instance, GroundZone zone)
    {
        var inside = _inside;
        inside.Clear();
        var def = zone.Def;
        var grid = instance.Grid;
        var entities = instance.Entities;
        for (var i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (e.Kind is not (EntityKind.Player or EntityKind.Monster) || e.Dead || e.Stats is null) continue;
            if ((e.Side == zone.CasterSide) != def.Friendly) continue;   // T-1026: by side, as the caster's was when it placed the zone
            var distance = e.ReachFrom(zone.Center);   // T-1043: a body is inside when its edge is
            if (distance > def.Radius || !string.Equals(e.MapId, instance.MapId, StringComparison.Ordinal)) continue;
            if (!def.Friendly && e.Kind == EntityKind.Player && InSafeZone(grid, e.Cell)) continue;
            if ((zone.Center.X != e.Cell.X || zone.Center.Y != e.Cell.Y) && !LineOfSight.HasLineOfSight(grid, zone.Center, e.Cell)) continue;
            inside.Add(e.Id.Value);
        }
        if (inside.Count > 1) inside.Sort();   // the instance lists entities in the order they arrived
    }

    /// <summary>Whether <c>on_enter</c> and <c>on_tick</c> take the entity: always without a filter, else while it walks (<c>only_moving</c>) or casts (<c>only_casting</c>).</summary>
    private bool Passes(CompiledZone def, long id)
    {
        if (!def.Filtered) return true;
        return (def.Zone.OnlyMoving && _moving.Contains(id)) || (def.Zone.OnlyCasting && _casting.Contains(id));
    }

    private void Trigger(TickContext context, GroundZone zone, string phase, EntityId? target)
    {
        Triggered++;
        context.Publish(new ZoneTriggered(zone.Id, phase, zone.Caster, target, zone.Def, zone.Center, zone.Level));
    }

    /// <summary>Announces the end; always returns false (for <see cref="Step"/>).</summary>
    private bool End(TickContext context, GroundZone zone, string reason)
    {
        Ended++;
        context.Publish(new ZoneEnded(zone.Id, reason));
        return false;
    }

    private void Release(GroundZone zone)
    {
        zone.Def = null!;
        zone.Armed = false;
        zone.Triggers = 0;
        zone.Fired.Clear();
        zone.Scratch.Clear();
        _pool.Push(zone);
    }

    private bool InSafeZone(MapGrid grid, GridCell cell) => grid.InBounds(cell.X, cell.Y) && _safe[cell.Y * grid.Width + cell.X];

    private static ZoneBalanceDef Checked(ZoneBalanceDef balance)
    {
        ArgumentNullException.ThrowIfNull(balance);
        if (balance.MaxPerCaster < 1) throw new ArgumentOutOfRangeException(nameof(balance), "zones.max_per_caster must be at least 1.");
        if (balance.MaxPerInstance < 1) throw new ArgumentOutOfRangeException(nameof(balance), "zones.max_per_instance must be at least 1.");
        if (balance.MaxRadius < 0) throw new ArgumentOutOfRangeException(nameof(balance), "zones.max_radius must not be negative.");
        if (balance.MaxDurationMs < 1) throw new ArgumentOutOfRangeException(nameof(balance), "zones.max_duration_ms must be at least 1.");
        return balance;
    }

    /// <summary>One ground zone lying on the instance. Pooled: a zone that ended is reused by a later one.</summary>
    private sealed class GroundZone
    {
        public long Id;
        public EntityId Caster;
        public bool CasterOnPlayerSide;
        public int CasterSide;
        public CompiledZone Def = null!;
        public GridCell Center;
        public int Level;
        public long ArmsAtMs;
        public long EndsAtMs;
        public long NextTickMs;
        public bool Armed;
        public int Triggers;                      // times on_enter fired
        public List<long> Fired = new();          // who fired on_enter during its current stay, by entity id
        public List<long> Scratch = new();
    }
}
