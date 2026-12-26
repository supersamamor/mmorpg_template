using Game.Server.Events;
using Game.Server.World.Effects;
using Game.Server.World.Combat;
using Game.Server.World.GroundZones;
using Game.Server.World.Monsters;
using Game.Shared.Definitions;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Aoi;

/// <summary>
/// A system that also runs in tick phase 5 (outbound), after structural changes and event dispatch, when the instance's state for the
/// tick is final. <see cref="MapInstance"/> calls <see cref="Outbound"/> on every system that implements this, in registration order.
/// </summary>
public interface IOutboundPhase
{
    /// <summary>Runs phase 5 for one tick. Entities are as phases 1–4 left them; publishing events here queues them for the next tick.</summary>
    void Outbound(TickContext context);
}

/// <summary>Asks for a full snapshot of what the observer sees (map entry, resume after a disconnect). Handled on the tick, sent in phase 5.</summary>
public sealed record RequestSnapshot(EntityId Entity) : IIntent;

/// <summary>
/// Sets (or, with a null sink, clears) the entity's <see cref="Entity.View"/> on the tick, from any thread. Setting a new sink sends it a
/// snapshot in the same tick's phase 5.
/// </summary>
public sealed record AttachView(EntityId Entity, IViewSink? Sink) : IIntent;

/// <summary>
/// Area of interest (ARCHITECTURE §3): tells every observer (an entity with a <see cref="Entity.View"/>) what it can see, as a snapshot
/// on demand and as a delta after every tick in which something in its view changed. Owns <see cref="RequestSnapshot"/> and
/// <see cref="AttachView"/>; its work is in phase 5 (<see cref="Outbound"/>).
/// </summary>
/// <remarks>
/// <para>Bucket upkeep is a direct hook in phase 5 rather than event-driven: one pass over the instance's entities compares each with
/// what observers were last told (cell, facing, next cell, speed, display key) and moves it between <see cref="AoiGrid"/> buckets when its cell
/// crosses a boundary. That catches every change, including a system that turns an entity without an event, costs O(entities) per tick,
/// and needs no knowledge of which system moved what. Events are used only for what the entity does not carry: whether it is walking
/// and at what speed (<c>MovementStarted</c>, <c>CellReached</c>, <c>MovementStopped</c>), same-map warps (<c>EntityEnteredMap</c>),
/// which give the warper a fresh snapshot, a monster's phase (<c>BossPhaseChanged</c> sets it, <c>MonsterReturned</c> with <c>ai.heal_on_return</c>
/// clears it, as the AI starts the fight over then; T-1046), and the tick's attacks (<c>DamageDealt</c>), which go into the <c>hits</c> of every observer that
/// sees the attacker or the target, with the skill that dealt them (T-1092), and the tick's skills used (<c>SkillUsed</c>) whose caster dealt no hit with them, which
/// go into the <c>uses</c> of every observer that sees the caster or the target (T-1092), except a use that placed a hidden ground zone, which goes to nobody and takes the skill off its hits (T-1105). HP is read from <see cref="Entity.Vitals"/> as a percentage (a change only when the percentage moves),
/// so others never learn exact HP; the observer's own exact vitals ride along when they change.</para>
/// <para>Per observer, the window's buckets are checked for a change this tick; only then is the window gathered, cut to the crowd cap
/// (<see cref="VisibleCap"/>), sorted by id and merged with the last visible set, so the cost is a few reads for a quiet view and
/// O(window + visible log visible) for a busy one, never O(entities × observers). Who attacks whom (for the cap) comes from events too:
/// <c>AttackStarted</c> and any <c>DamageDealt</c> set a link, <c>AttackStopped</c> and <c>AggroLost</c> clear it; <c>AggroGained</c> sets
/// who is chasing whom, and <c>AggroLost</c> clears that too. Allocation after
/// warm-up: none per tick (entries are created when an entity joins, observer state when an observer starts; the messages and lists are
/// reused).</para>
/// <para><b>Ground zones</b> (T-1081, ARCHITECTURE §6.3): the AOI keeps the ground zones of its instance that may be shown, from <c>ZonePlaced</c> (never
/// one that is <c>Hidden</c>) to <c>ZoneEnded</c>, and an observer sees a zone while the bucket of its centre cell is in the observer's window: the
/// entities' enter and leave rule, without the crowd cap (an instance has at most <c>zones.max_per_instance</c>). A zone is told once, in full, when it
/// comes into view (a snapshot's or delta's <c>zones</c>: centre, radius, friend or foe by the observer's side, time left, time to arm, vfx key), and by id
/// when it ends or leaves view (<c>zones_gone</c>); it never changes in between. A placed or ended zone touches its bucket, so quiet windows stay on the
/// fast path. Zones are pooled; a hot reload drops them all (the zone system drops its zones without an event then, and every observer gets a new snapshot).</para>
/// </remarks>
public sealed class AoiSystem : ITickSystem, IOutboundPhase, Reload.IContentReloadable
{
    private static readonly int MoveSpeedStat = StatIndex.IndexOf(DerivedStats.MoveSpeed);
    private static readonly IReadOnlyCollection<Type> Owned = [typeof(RequestSnapshot), typeof(AttachView)];

    private readonly int _bucketSize;
    private readonly int _viewRadius;
    private readonly bool _healOnReturn;
    private readonly Dictionary<long, AoiEntry> _byId = new();
    private readonly List<AoiEntry> _entries = new();       // sorted by entity id
    private readonly List<EntityId> _snapshotIds = new();
    private readonly ViewSnapshot _snapshot = new();
    private readonly ViewDelta _delta = new();
    private readonly List<CastView> _castStarts = new();         // this tick's SkillCastStarted
    private readonly List<CastView> _castEnds = new();           // this tick's SkillCastEnded
    private readonly List<HitView> _hits = new();           // this tick's DamageDealt, in raise order
    private readonly List<UseView> _uses = new();           // T-1092: this tick's SkillUsed, in raise order (those that hit nothing are told)
    private readonly List<long> _relinked = new();          // entities whose attack link changed this tick
    private readonly VisibleCap _cap;
    private readonly List<AoiZone> _zones = new();          // T-1081: ground zones that may be shown, by zone id
    private readonly List<GridCell> _zoneTouches = new();   // centres of zones placed or ended since the last phase 5
    private readonly Stack<AoiZone> _zonePool = new();
    private readonly List<AoiZone> _zoneWindow = new();     // the zones of the observer being sent, by zone id
    private AoiGrid? _grid;
    private EventBus? _subscribed;

    /// <summary>
    /// Creates the AOI with a bucket side and view radius (both above 0) and a crowd cap: at most <paramref name="maxVisible"/> entities
    /// per observer, with entities that are already shown kept for <paramref name="capHysteresis"/> ranks past the cutoff, and slots
    /// shared out by <paramref name="reservations"/> (see <see cref="VisibleCap"/>). Without a cap an observer sees its whole window.
    /// </summary>
    /// <param name="healOnReturn"><c>ai.heal_on_return</c>: a monster back home starts its fight over, so its shown phase goes back to 0 (T-1046).</param>
    public AoiSystem(int bucketSize, int viewRadius, int maxVisible = int.MaxValue, int capHysteresis = 0, CapReservations reservations = default, bool healOnReturn = true)
    {
        _healOnReturn = healOnReturn;
        if (bucketSize < 1) throw new ArgumentOutOfRangeException(nameof(bucketSize), "Bucket size must be at least 1.");
        if (viewRadius < 1) throw new ArgumentOutOfRangeException(nameof(viewRadius), "View radius must be at least 1.");
        if (maxVisible < 1) throw new ArgumentOutOfRangeException(nameof(maxVisible), "The cap must be at least 1.");
        if (capHysteresis < 0 || capHysteresis >= maxVisible) throw new ArgumentOutOfRangeException(nameof(capHysteresis), "Hysteresis must be 0 or more and below the cap.");
        if (reservations.Monsters < 0 || reservations.Npcs < 0 || reservations.Items < 0 || reservations.Margin < 0 || reservations.Chasers < 0)
            throw new ArgumentOutOfRangeException(nameof(reservations), "Reservations, their margin and the chaser limit must be 0 or more.");
        if (reservations.Monsters + reservations.Npcs + reservations.Items > maxVisible - capHysteresis - 1)
            throw new ArgumentOutOfRangeException(nameof(reservations), "The reservations must leave the observer's own slot below the cutoff.");
        if (reservations.Chasers + reservations.Margin > maxVisible - 1)
            throw new ArgumentOutOfRangeException(nameof(reservations), "The chaser limit and the margin must stay below the cap.");
        _bucketSize = bucketSize;
        _viewRadius = viewRadius;
        _cap = new VisibleCap(maxVisible, capHysteresis, reservations);
    }

    /// <summary>Creates the AOI with the numbers of <c>balance.yaml</c> <c>aoi</c>.</summary>
    public static AoiSystem Create(BalanceDef balance) =>
        new(balance.Aoi.BucketSize, balance.Aoi.ViewRadius, balance.Aoi.MaxVisible, balance.Aoi.CapHysteresis, CapReservations.From(balance.Aoi), balance.Ai.HealOnReturn);

    /// <inheritdoc />
    public string Name => "aoi";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => Owned;

    /// <summary>Entities with a sink, as of the last phase 5.</summary>
    public int ObserverCount { get; private set; }

    /// <summary>Snapshots handed to sinks.</summary>
    public long SnapshotsSent { get; private set; }

    /// <summary>Deltas handed to sinks.</summary>
    public long DeltasSent { get; private set; }

    /// <summary>Sinks that threw and were detached.</summary>
    public long SinksDetached { get; private set; }

    /// <summary>Times an observer's window was gathered, that is, it did not take the fast path.</summary>
    public long WindowsGathered { get; private set; }

    /// <summary>Ground zones the AOI may show on the instance now (T-1081; hidden ones are never counted).</summary>
    public int ZoneCount => _zones.Count;

    /// <summary>T-801: the zone system drops every zone on a reload without an event, so the AOI drops them too; the observers come back with a snapshot.</summary>
    public void Reload(Reload.ServerContent next)
    {
        foreach (var zone in _zones) _zonePool.Push(zone);
        _zones.Clear();
        _zoneTouches.Clear();
    }

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        Subscribe(context.Instance);
        var intents = context.Intents;
        for (var i = 0; i < intents.Count; i++)
        {
            var intent = intents[i];
            if (intent is RequestSnapshot) _snapshotIds.Add(intent.Entity);
            else if (intent is AttachView attach && context.Instance.TryGetEntity(attach.Entity, out var entity)) entity.View = attach.Sink;
        }
    }

    /// <inheritdoc />
    public void Outbound(TickContext context)
    {
        var instance = context.Instance;
        var tick = context.TickNumber;
        Subscribe(instance);
        if (_grid is null || !ReferenceEquals(_grid.Grid, instance.Grid))
        {
            _grid = new AoiGrid(instance.Grid, _bucketSize, _viewRadius);
            foreach (var zone in _zones) zone.Bucket = _grid.BucketOf(zone.Center);
        }

        Sweep(instance, tick, context.SimTimeMs);
        // T-1081: a zone placed or ended is news for whoever sees its centre.
        foreach (var cell in _zoneTouches) _grid.Touch(_grid.BucketOf(cell), tick);
        _zoneTouches.Clear();
        // A hit is news for whoever sees either side, even when it changed nothing visible (a miss, a scratch within the same percent).
        foreach (var hit in _hits)
        {
            if (_byId.TryGetValue(hit.Attacker.Value, out var attacker)) _grid.Touch(attacker.Bucket, tick);
            if (_byId.TryGetValue(hit.Target.Value, out var target)) _grid.Touch(target.Bucket, tick);
        }
        DropUsesThatHit();
        foreach (var use in _uses)
        {
            if (_byId.TryGetValue(use.Caster.Value, out var user)) _grid.Touch(user.Bucket, tick);
            if (use.Target is { } on && _byId.TryGetValue(on.Value, out var onEntry)) _grid.Touch(onEntry.Bucket, tick);
        }
        foreach (var cast in _castStarts)
            if (_byId.TryGetValue(cast.Caster.Value, out var caster)) _grid.Touch(caster.Bucket, tick);
        foreach (var cast in _castEnds)
            if (_byId.TryGetValue(cast.Caster.Value, out var caster)) _grid.Touch(caster.Bucket, tick);
        // So does a new or ended attack: it can change who the crowd cap keeps, even when nothing moved.
        foreach (var id in _relinked)
            if (_byId.TryGetValue(id, out var linked)) _grid.Touch(linked.Bucket, tick);
        _relinked.Clear();

        foreach (var id in _snapshotIds)
            if (_byId.TryGetValue(id.Value, out var entry) && entry.Observer is { } observer) observer.SnapshotPending = true;
        _snapshotIds.Clear();

        var observers = 0;
        foreach (var entry in _entries)
        {
            if (entry.Observer is null) continue;
            observers++;
            Send(context, entry, tick);
        }
        ObserverCount = observers;
        _hits.Clear();
        _uses.Clear();
        _castStarts.Clear();
        _castEnds.Clear();
    }

    private void Subscribe(MapInstance instance)
    {
        if (ReferenceEquals(_subscribed, instance.Events)) return;
        _subscribed = instance.Events;
        _subscribed.Subscribe<MovementStarted>(OnMovementStarted);
        _subscribed.Subscribe<CellReached>(OnCellReached);
        _subscribed.Subscribe<MovementStopped>(OnMovementStopped);
        _subscribed.Subscribe<EntityEnteredMap>(OnEnteredMap);
        _subscribed.Subscribe<DamageDealt>(OnDamageDealt);
        // T-1017: a monster slain in a safe zone is shown as one hit from the map's guard, when one stands there (no guard: it just dies). Looks only.
        _subscribed.Subscribe<Combat.MonsterSlain>(e =>
        {
            if (e.Guard is { } guard) _hits.Add(new HitView(guard, e.Monster, e.Hp, Game.Shared.Vocabulary.HitResults.Hit));
        });
        _subscribed.Subscribe<SkillCastStarted>(e => _castStarts.Add(new CastView(e.Caster, e.SkillId, e.CastMs, null)));
        _subscribed.Subscribe<Effects.SkillUsed>(OnSkillUsed);   // T-1092
        _subscribed.Subscribe<SkillCastEnded>(e => _castEnds.Add(new CastView(e.Caster, e.SkillId, 0, e.Result)));
        _subscribed.Subscribe<AttackStarted>(e => SetAttacking(e.Attacker, e.Target));
        _subscribed.Subscribe<AttackStopped>(e => ClearAttacking(e.Attacker, e.Target));
        _subscribed.Subscribe<AggroGained>(e => SetChasing(e.Monster, e.Target));
        _subscribed.Subscribe<AggroLost>(OnAggroLost);
        // T-1046: the phase a monster is in is told to whoever sees it. The AI raises the event; the sweep below sends the change.
        _subscribed.Subscribe<BossPhaseChanged>(e =>
        {
            if (_byId.TryGetValue(e.Boss.Value, out var entry)) entry.PhaseNow = e.Phase;
        });
        _subscribed.Subscribe<MonsterReturned>(e =>
        {
            if (_healOnReturn && _byId.TryGetValue(e.Monster.Value, out var entry)) entry.PhaseNow = 0;   // healed at home: the fight starts over
        });
        // T-1081: the ground zones observers may see. A hidden one is never kept, so it can reach no client (hard rule 11).
        _subscribed.Subscribe<ZonePlaced>(OnZonePlaced);
        _subscribed.Subscribe<ZoneEnded>(OnZoneEnded);
    }

    private void OnZonePlaced(ZonePlaced e)
    {
        if (e.Hidden) return;
        var zone = _zonePool.Count > 0 ? _zonePool.Pop() : new AoiZone();
        zone.Id = e.ZoneId;
        zone.Center = e.Center;
        zone.Radius = e.Radius;
        zone.CasterSide = e.CasterSide;
        zone.ArmsAtMs = e.ArmsAtMs;
        zone.EndsAtMs = e.EndsAtMs;
        zone.Vfx = e.VfxAssetKey;
        zone.Bucket = _grid?.BucketOf(e.Center) ?? -1;
        var index = IndexOfZone(e.ZoneId);
        _zones.Insert(index < 0 ? ~index : index, zone);   // ids grow, so this is an append
        _zoneTouches.Add(e.Center);
    }

    private void OnZoneEnded(ZoneEnded e)
    {
        var index = IndexOfZone(e.ZoneId);
        if (index < 0) return;   // a hidden zone, never kept
        var zone = _zones[index];
        _zones.RemoveAt(index);
        _zoneTouches.Add(zone.Center);
        _zonePool.Push(zone);
    }

    private int IndexOfZone(long id)
    {
        int lo = 0, hi = _zones.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >>> 1;
            var at = _zones[mid].Id;
            if (at == id) return mid;
            if (at < id) lo = mid + 1;
            else hi = mid - 1;
        }
        return ~lo;
    }

    /// <summary>T-1081: the zones in the window around <paramref name="bucket"/>, by zone id, into <paramref name="into"/>.</summary>
    private void GatherZones(int bucket, List<AoiZone> into)
    {
        into.Clear();
        var grid = _grid!;
        for (var i = 0; i < _zones.Count; i++)
            if (grid.InWindow(bucket, _zones[i].Bucket)) into.Add(_zones[i]);
    }

    private void OnAggroLost(AggroLost e)
    {
        ClearAttacking(e.Monster, e.Target);
        if (!_byId.TryGetValue(e.Monster.Value, out var entry) || entry.ChasingId != e.Target.Value) return;
        entry.ChasingId = 0;
        _relinked.Add(e.Monster.Value);
        _relinked.Add(e.Target.Value);
    }

    private void SetChasing(EntityId monster, EntityId target)
    {
        if (!_byId.TryGetValue(monster.Value, out var entry) || entry.ChasingId == target.Value) return;
        if (entry.ChasingId != 0) _relinked.Add(entry.ChasingId);
        entry.ChasingId = target.Value;
        _relinked.Add(monster.Value);
        _relinked.Add(target.Value);
    }

    /// <summary>
    /// T-1092: a skill resolved. Its cell is the ground cell, else its target's (the caster's for a self skill) as the AOI knows it; whether it hit anyone is
    /// known once the tick's events are in (<see cref="DropUsesThatHit"/>).
    /// </summary>
    private void OnSkillUsed(Effects.SkillUsed e)
    {
        if (e.PlacedHiddenZone)
        {
            HideHiddenZoneUse(e);
            return;
        }
        var target = e.Cell is null ? e.Target : null;
        GridCell cell;
        if (e.Cell is { } ground) cell = ground;
        else if (target is { } id && _byId.TryGetValue(id.Value, out var on)) cell = on.Entity.Cell;
        else if (_byId.TryGetValue(e.Caster.Value, out var by)) cell = by.Entity.Cell;
        else return;
        _uses.Add(new UseView(e.Caster, e.SkillId, target, cell));
    }

    /// <summary>
    /// T-1105: a skill that placed a hidden ground zone is told to no observer, by the zones' own rule (<see cref="OnZonePlaced"/>: a hidden zone is never
    /// kept, so it reaches no client, not even its caster's side; hard rule 11). No use (its cell is where the trap lies, and a use without one would still say
    /// something was placed), and its hits this tick keep their damage but lose the skill id (the hit stands in for the use). What the trap does when sprung is
    /// told as before: the status it applies, a plain hit for its damage. Not covered here: a cast time's <c>casts</c> / <c>cast_ends</c> still name the skill
    /// and the caster still turns to face the cell, so a watcher can tell such a skill was cast and roughly which way (follow-up task), never the cell.
    /// </summary>
    private void HideHiddenZoneUse(Effects.SkillUsed e)
    {
        for (var i = 0; i < _hits.Count; i++)
        {
            var hit = _hits[i];
            if (hit.Attacker == e.Caster && string.Equals(hit.Skill, e.SkillId, StringComparison.Ordinal)) _hits[i] = hit with { Skill = null };
        }
    }

    /// <summary>T-1092: a use whose caster dealt a hit with the same skill this tick is told by that hit (<c>hits</c> carry the skill), not again as a use.</summary>
    private void DropUsesThatHit()
    {
        if (_uses.Count == 0 || _hits.Count == 0) return;
        var kept = 0;
        for (var i = 0; i < _uses.Count; i++)
        {
            var use = _uses[i];
            var hit = false;
            for (var j = 0; j < _hits.Count && !hit; j++)
                hit = _hits[j].Attacker == use.Caster && string.Equals(_hits[j].Skill, use.Skill, StringComparison.Ordinal);
            if (!hit) _uses[kept++] = use;
        }
        _uses.RemoveRange(kept, _uses.Count - kept);
    }

    private void OnDamageDealt(DamageDealt e)
    {
        _hits.Add(new HitView(e.Source, e.Target, e.Amount, e.Result, e.Skill));
        SetAttacking(e.Source, e.Target);
    }

    private void SetAttacking(EntityId attacker, EntityId target)
    {
        if (!_byId.TryGetValue(attacker.Value, out var entry) || entry.AttackingId == target.Value) return;
        if (entry.AttackingId != 0) _relinked.Add(entry.AttackingId);
        entry.AttackingId = target.Value;
        _relinked.Add(attacker.Value);
        _relinked.Add(target.Value);
    }

    /// <summary>Ends a link only if it is still the one that ended: the attacker may have moved on to another target already.</summary>
    private void ClearAttacking(EntityId attacker, EntityId target)
    {
        if (!_byId.TryGetValue(attacker.Value, out var entry) || entry.AttackingId != target.Value) return;
        entry.AttackingId = 0;
        _relinked.Add(attacker.Value);
        _relinked.Add(target.Value);
    }

    private void OnMovementStarted(MovementStarted e)
    {
        if (!_byId.TryGetValue(e.Entity.Value, out var entry)) return;   // moving entities joined in an earlier tick, so they are known
        entry.Walking = true;
        entry.WalkSpeed = SpeedOf(entry.Entity);
    }

    private void OnCellReached(CellReached e)
    {
        if (_byId.TryGetValue(e.Entity.Value, out var entry) && entry.Walking) entry.WalkSpeed = SpeedOf(entry.Entity);
    }

    private void OnMovementStopped(MovementStopped e)
    {
        if (_byId.TryGetValue(e.Entity.Value, out var entry)) entry.Walking = false;
    }

    private void OnEnteredMap(EntityEnteredMap e)
    {
        // A warp to another cell of this map leaves the entity known here; give the warper a fresh view. Arrivals from another map are new
        // entries, which get a snapshot anyway.
        if (e.Reason == MapChangeReason.Warp) _snapshotIds.Add(e.Entity);
    }

    private static double SpeedOf(Entity entity) => entity.Stats?.Get(MoveSpeedStat) ?? 0;

    /// <summary>Brings every entry up to date with its entity, buckets included; adds newcomers and drops entities that left.</summary>
    private void Sweep(MapInstance instance, long tick, long nowMs)
    {
        var grid = _grid!;
        var entities = instance.Entities;
        for (var i = 0; i < entities.Count; i++)
        {
            var entity = entities[i];
            if (!_byId.TryGetValue(entity.Id.Value, out var entry))
            {
                entry = new AoiEntry(entity);
                Store(entry, Read(entry, nowMs));
                _byId.Add(entry.Id, entry);
                InsertSorted(entry);
                grid.Add(entry, grid.BucketOf(entry.Cell), tick);
            }
            else
            {
                Update(grid, entry, tick, nowMs);
            }
            entry.SeenTick = tick;
            SyncObserver(entry);
        }

        if (_entries.Count == entities.Count) return;
        var kept = 0;
        for (var i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            if (entry.SeenTick == tick)
            {
                _entries[kept++] = entry;
                continue;
            }
            grid.Remove(entry, tick);
            _byId.Remove(entry.Id);
            entry.Observer = null;
        }
        _entries.RemoveRange(kept, _entries.Count - kept);
    }

    /// <summary>The entity as observers should see it now. A ground item's loot owner is shown only while its priority lasts.</summary>
    private static EntityView Read(AoiEntry entry, long nowMs)
    {
        var entity = entry.Entity;
        var cell = entity.Cell;
        var facing = entity.Facing;
        GridCell? next = null;
        double speed = 0;
        if (entry.Walking && GridDirection.TryGetStep(facing, out var dx, out var dy))
        {
            next = new GridCell(cell.X + dx, cell.Y + dy);
            speed = entry.WalkSpeed;
        }
        var hp = entity.Vitals is { } vitals ? HpBar.Percent(vitals.Hp, vitals.MaxHp) : -1;
        var quantity = 0;
        EntityId? owner = null;
        if (entity.GroundItem is { } item)
        {
            quantity = item.Quantity;
            if (nowMs < item.OwnerUntilMs) owner = item.Owner;
        }
        return new EntityView(entity.Id, entity.Kind, entity.DefinitionId, cell, facing, next, speed, hp, entity.Dead, quantity, owner, entity.Look,
            entity.StatusLook, entity.Appearance, entity.Outfit, entity.StallLook, entry.PhaseNow);
    }

    private static void Store(AoiEntry entry, in EntityView v)
    {
        entry.DisplayKey = v.DisplayKey;
        entry.Cell = v.Cell;
        entry.Facing = v.Facing;
        entry.Next = v.Next;
        entry.Speed = v.Speed;
        entry.HpPercent = v.HpPercent;
        entry.Dead = v.Dead;
        entry.Quantity = v.Quantity;
        entry.LootOwner = v.LootOwner;
        entry.Look = v.Look;
        entry.Statuses = v.Statuses;
        entry.Outfit = v.Outfit;
        entry.Stall = v.Stall;
        entry.Phase = v.Phase;
    }

    private static void Update(AoiGrid grid, AoiEntry entry, long tick, long nowMs)
    {
        var v = Read(entry, nowMs);
        var changed = ViewFields.None;
        if (!string.Equals(v.DisplayKey, entry.DisplayKey, StringComparison.Ordinal)) changed |= ViewFields.DisplayKey;
        if (!Same(v.Cell, entry.Cell)) changed |= ViewFields.Cell;
        if (!string.Equals(v.Facing, entry.Facing, StringComparison.Ordinal)) changed |= ViewFields.Facing;
        if (v.Next.HasValue != entry.Next.HasValue || (v.Next.HasValue && !Same(v.Next.Value, entry.Next!.Value))) changed |= ViewFields.Next;
        if (v.Speed != entry.Speed) changed |= ViewFields.Speed;
        if (v.HpPercent != entry.HpPercent) changed |= ViewFields.Hp;
        if (v.Dead != entry.Dead) changed |= ViewFields.Dead;
        if (v.LootOwner != entry.LootOwner) changed |= ViewFields.Mine;
        if (!ReferenceEquals(v.Look, entry.Look)) changed |= ViewFields.Look;   // the inventory keeps the object while the look is the same
        if (!ReferenceEquals(v.Statuses, entry.Statuses)) changed |= ViewFields.Statuses;   // likewise combat's status look
        if (!ReferenceEquals(v.Outfit, entry.Outfit)) changed |= ViewFields.Outfit;   // and the outfit system's
        if (!ReferenceEquals(v.Stall, entry.Stall)) changed |= ViewFields.Stall;   // and the inventory's stall look (T-1024)
        if (v.Phase != entry.Phase) changed |= ViewFields.Phase;   // from the AI's events (T-1046)
        if (changed == ViewFields.None) return;

        Store(entry, v);   // the quantity of a ground item never changes, so it has no field of its own
        entry.Changed = changed;
        entry.ChangedTick = tick;

        var bucket = grid.BucketOf(v.Cell);
        if (bucket == entry.Bucket)
        {
            grid.Touch(bucket, tick);
            return;
        }
        grid.Remove(entry, tick);
        grid.Add(entry, bucket, tick);
    }

    private static bool Same(GridCell a, GridCell b) => a.X == b.X && a.Y == b.Y;

    private static void SyncObserver(AoiEntry entry)
    {
        var sink = entry.Entity.View;
        if (sink is null) entry.Observer = null;
        else if (entry.Observer is null) entry.Observer = new ObserverState(sink);
        else if (!ReferenceEquals(entry.Observer.Sink, sink))
        {
            entry.Observer.Sink = sink;
            entry.Observer.SnapshotPending = true;
        }
    }

    private void Send(TickContext context, AoiEntry entry, long tick)
    {
        var grid = _grid!;
        var observer = entry.Observer!;
        OwnVitals? vitals = entry.Entity.Vitals is { } v ? new OwnVitals(v.Hp, v.MaxHp, v.Sp, v.MaxSp) : null;
        var vitalsChanged = vitals != observer.Vitals;
        if (!observer.SnapshotPending && !vitalsChanged && entry.Bucket == observer.WindowBucket && !grid.WindowTouched(entry.Bucket, tick)) return;
        observer.Vitals = vitals;

        observer.WindowBucket = entry.Bucket;
        var visible = observer.Scratch;
        visible.Clear();
        grid.Gather(entry.Bucket, visible);
        WindowsGathered++;
        _cap.Apply(entry, observer, visible);
        visible.Sort(ById);   // a cached Comparison: Sort(IComparer) would allocate a delegate per call
        var known = observer.Known;
        observer.Known = visible;
        observer.Scratch = known;
        var zonesNow = _zoneWindow;
        GatherZones(entry.Bucket, zonesNow);
        var zonesBefore = observer.KnownZones;
        var zoneIds = observer.ZoneScratch;
        zoneIds.Clear();
        foreach (var zone in zonesNow) zoneIds.Add(zone.Id);
        observer.KnownZones = zoneIds;
        observer.ZoneScratch = zonesBefore;
        var side = entry.Entity.Side;
        var nowMs = context.SimTimeMs;

        if (observer.SnapshotPending)
        {
            observer.SnapshotPending = false;
            var snapshot = _snapshot;
            snapshot.Tick = tick;
            snapshot.MapId = context.Instance.MapId;
            snapshot.Observer = entry.Entity.Id;
            snapshot.Vitals = vitals;
            snapshot.EntityList.Clear();
            foreach (var seen in visible) snapshot.EntityList.Add(seen.ToView());
            snapshot.ZoneList.Clear();
            foreach (var zone in zonesNow) snapshot.ZoneList.Add(zone.ToView(side, nowMs));
            if (Deliver(context, entry, snapshot, null)) SnapshotsSent++;
            return;
        }

        var delta = _delta;
        delta.Clear();
        int i = 0, j = 0;
        while (i < known.Count || j < visible.Count)
        {
            var before = i < known.Count ? known[i] : null;
            var now = j < visible.Count ? visible[j] : null;
            if (now is null || (before is not null && before.Id < now.Id))
            {
                delta.DisappearedList.Add(before!.Entity.Id);
                i++;
            }
            else if (before is null || now.Id < before.Id)
            {
                delta.AppearedList.Add(now.ToView());
                j++;
            }
            else
            {
                if (now.ChangedTick == tick) delta.ChangedList.Add(new EntityChange(now.Changed, now.ToView()));
                i++;
                j++;
            }
        }
        foreach (var hit in _hits)
            if (Sees(visible, hit.Attacker.Value) || Sees(visible, hit.Target.Value)) delta.HitList.Add(hit);
        foreach (var use in _uses)
            if (Sees(visible, use.Caster.Value) || (use.Target is { } on && Sees(visible, on.Value))) delta.UseList.Add(use);
        foreach (var cast in _castStarts)
            if (Sees(visible, cast.Caster.Value)) delta.StartList.Add(cast);
        foreach (var cast in _castEnds)
            if (Sees(visible, cast.Caster.Value)) delta.EndList.Add(cast);
        int zi = 0, zj = 0;
        while (zi < zonesBefore.Count || zj < zonesNow.Count)
        {
            var before = zi < zonesBefore.Count ? zonesBefore[zi] : -1;
            var now = zj < zonesNow.Count ? zonesNow[zj] : null;
            if (now is null || (before >= 0 && before < now.Id))
            {
                delta.ZoneGoneList.Add(before);
                zi++;
            }
            else if (before < 0 || now.Id < before)
            {
                delta.ZoneList.Add(now.ToView(side, nowMs));
                zj++;
            }
            else
            {
                zi++;
                zj++;
            }
        }
        if (vitalsChanged) delta.Vitals = vitals;
        if (delta.IsEmpty) return;
        delta.Tick = tick;
        delta.MapId = context.Instance.MapId;
        delta.Observer = entry.Entity.Id;
        if (Deliver(context, entry, null, delta)) DeltasSent++;
    }

    private bool Deliver(TickContext context, AoiEntry entry, ViewSnapshot? snapshot, ViewDelta? delta)
    {
        try
        {
            if (snapshot is not null) entry.Observer!.Sink.OnSnapshot(snapshot);
            else entry.Observer!.Sink.OnDelta(delta!);
            return true;
        }
        catch (Exception ex)
        {
            SinksDetached++;
            entry.Entity.View = null;
            entry.Observer = null;
            context.Log.Error($"[{context.Instance.MapId}] tick {context.TickNumber}: the view sink of {entry.Entity.Id} threw; detached it.", ex);
            return false;
        }
    }

    /// <summary>Is <paramref name="id"/> among <paramref name="visible"/> (sorted by id)?</summary>
    internal static bool Sees(List<AoiEntry> visible, long id)
    {
        int lo = 0, hi = visible.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >>> 1;
            var at = visible[mid].Id;
            if (at == id) return true;
            if (at < id) lo = mid + 1;
            else hi = mid - 1;
        }
        return false;
    }

    private void InsertSorted(AoiEntry entry)
    {
        var index = _entries.BinarySearch(entry, EntryOrder.Instance);
        _entries.Insert(index < 0 ? ~index : index, entry);
    }

    private static readonly Comparison<AoiEntry> ById = (x, y) => x.Id.CompareTo(y.Id);

    private sealed class EntryOrder : IComparer<AoiEntry>
    {
        public static readonly EntryOrder Instance = new();

        public int Compare(AoiEntry? x, AoiEntry? y) => x!.Id.CompareTo(y!.Id);
    }
}
