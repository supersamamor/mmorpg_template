using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Game.Server.World.Channels;
using Game.Server.World.Instances;
using Game.Shared.Random;
using Game.Shared.Vocabulary;
using Game.Shared.Time;
using Game.Shared.World;

namespace Game.Server.World;

/// <summary>
/// Every map instance of one server run, plus what they share: the entity id allocator and the entity → instance
/// directory used to route intents. One instance per shared map, made at the start; a private map (T-1020, <c>instance: party</c>) has none until a group's first
/// character walks in, then one per group, each dropped when it has closed. Thread-safe entry points (<see cref="TryEnqueue"/>,
/// <see cref="Spawn"/>, <see cref="Despawn"/>, <see cref="Warp"/>) only queue work; it happens on the target instance's
/// next tick. Does no I/O and owns no threads; the host ticks the instances.
/// </summary>
public sealed class GameWorld
{
    private readonly Dictionary<string, MapInstance> _byMap = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<EntityId, MapInstance> _locations = new();
    private readonly ConcurrentDictionary<EntityId, byte> _removals = new(); // despawned from outside a tick, until the removal is applied
    private long _unknownEntityIntents;
    // T-1020: private maps. Everything below is under _privateLock, except _all, which is replaced whole.
    private readonly Dictionary<string, MapGrid> _privateGrids = new(StringComparer.Ordinal);
    private readonly Dictionary<(string MapId, string Owner), MapInstance> _private = new();
    private readonly Dictionary<string, int> _ordinals = new(StringComparer.Ordinal);
    private readonly List<Action<MapInstance>> _onInstance = new();
    private readonly object _privateLock = new();
    private readonly SystemPipeline _pipeline;
    private readonly ulong _seed;
    private readonly IClock _clock;
    private readonly IServerLog _log;
    private readonly int _intentCapacity;
    private readonly Instancing? _instancing;
    // T-1025: channeled maps. The lists (each map's open channels, channel 1 first) and every channel's Inside are under _privateLock too.
    private readonly Channeling? _channeling;
    private readonly Dictionary<string, List<MapInstance>> _channels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (Dictionary<string, long> Channels, long UntilMs)> _remembered = new(StringComparer.Ordinal);
    private long _channelSerial;
    private int _rememberedSince;
    private volatile MapInstance[] _all;
    private int _open;
    private Reload.ContentSwap? _lastSwap;

    /// <summary>
    /// Creates one instance per grid, ordered by map id. Each instance gets its own systems from
    /// <paramref name="pipeline"/> and its own PCG32 stream: <paramref name="seed"/> with a stream number derived from
    /// the map id, so adding a map does not change other maps' sequences. A grid of a map the pipeline's <see cref="SystemPipeline.Instancing"/> lists as
    /// private (T-1020) gets no instance here: it is kept for the instances made later.
    /// </summary>
    public GameWorld(IEnumerable<MapGrid> grids, SystemPipeline pipeline, ulong seed, IClock clock, IServerLog log,
        int intentCapacity = IntentQueue.DefaultCapacity)
    {
        ArgumentNullException.ThrowIfNull(grids);
        ArgumentNullException.ThrowIfNull(pipeline);
        _pipeline = pipeline;
        _seed = seed;
        _clock = clock;
        _log = log;
        _intentCapacity = intentCapacity;
        _instancing = pipeline.Instancing;
        _channeling = pipeline.Channeling;
        var instances = new List<MapInstance>();
        foreach (var grid in grids.OrderBy(g => g.MapId, StringComparer.Ordinal))
        {
            if (_byMap.ContainsKey(grid.MapId) || _privateGrids.ContainsKey(grid.MapId)) throw new ArgumentException($"Two grids for map '{grid.MapId}'.", nameof(grids));
            if (_instancing is not null && _instancing.Rules.IsPrivate(grid.MapId))
            {
                _privateGrids.Add(grid.MapId, grid);
                continue;
            }
            // T-1025: a channeled map's instance is its channel 1, which always exists; its other channels are made as players arrive.
            var first = _channeling is not null && _channeling.Rules.TryGet(grid.MapId, out var spec) ? new MapChannel(spec, ChannelRules.First, ++_channelSerial) : null;
            var instance = new MapInstance(this, grid, pipeline.Build(), new Pcg32Random(seed, StreamFor(grid.MapId)), clock, log, intentCapacity, channel: first);
            _byMap.Add(grid.MapId, instance);
            if (first is not null) _channels.Add(grid.MapId, [instance]);
            instances.Add(instance);
        }
        _all = instances.ToArray();
    }

    /// <summary>Who saves characters as they leave (T-702), or null when nothing is saved. Set before the instances tick.</summary>
    public IEntityKeeper? Keeper { get; set; }

    /// <summary>The instances there are now: the shared ones in map id order, then the private ones (T-1020) in the order they were made. A copy: it does not change under the reader.</summary>
    public IReadOnlyList<MapInstance> Instances => _all;

    /// <summary>
    /// T-1020: <paramref name="attach"/> is called for every instance there is, and for every private instance made later, on the thread that makes it and before
    /// its first tick: the place to subscribe to its events. The handlers of earlier calls run first.
    /// </summary>
    public void OnInstance(Action<MapInstance> attach)
    {
        ArgumentNullException.ThrowIfNull(attach);
        lock (_privateLock)
        {
            _onInstance.Add(attach);
            foreach (var instance in _all) attach(instance);
        }
    }

    /// <summary>T-1020: a private instance has closed and left <see cref="Instances"/>; raised on its own tick thread, inside its last tick.</summary>
    public event Action<MapInstance>? InstanceDropped;

    /// <summary>True when <paramref name="mapId"/> is a private map of this world (T-1020): it has an instance per group, none of them found by <see cref="TryGetInstance"/>.</summary>
    public bool IsPrivate(string mapId) => mapId is not null && _privateGrids.ContainsKey(mapId);

    /// <summary>How many private instances are open (T-1020).</summary>
    public int PrivateInstances => Volatile.Read(ref _open);

    /// <summary>
    /// T-801: hands a new content set to every instance; each swaps it in between two of its own ticks (<see cref="MapInstance.RequestReload"/>), so
    /// instances may run different sets for up to one tick. Thread-safe. The world's maps cannot change: the caller refuses a set whose maps differ.
    /// </summary>
    public void Reload(Reload.ContentSwap swap)
    {
        ArgumentNullException.ThrowIfNull(swap);
        lock (_privateLock)   // no private instance is made between the count and the hand-over; one made later takes the set as it is built
        {
            var all = _all;
            _lastSwap = swap;
            swap.Expect(all.Length);
            foreach (var instance in all) instance.RequestReload(swap);
        }
    }

    /// <summary>The shared entity id source.</summary>
    public EntityIdAllocator Ids { get; } = new();

    /// <summary>Intents refused by <see cref="TryEnqueue"/> because the entity is not in the world.</summary>
    public long IntentsUnknownEntity => Interlocked.Read(ref _unknownEntityIntents);

    /// <summary>Finds a shared map's instance (of a channeled map, T-1025: its channel 1). A private map (T-1020) has none to find by its id: see <see cref="TryGetInstanceOf"/>.</summary>
    public bool TryGetInstance(string mapId, [NotNullWhen(true)] out MapInstance? instance) => _byMap.TryGetValue(mapId, out instance);

    /// <summary>The instance that holds (or is about to receive) the entity: shared or private. Thread-safe.</summary>
    public bool TryGetInstanceOf(EntityId id, [NotNullWhen(true)] out MapInstance? instance) => _locations.TryGetValue(id, out instance);

    /// <summary>A shared map's instance; throws <see cref="KeyNotFoundException"/> if there is none.</summary>
    public MapInstance GetInstance(string mapId) =>
        _byMap.TryGetValue(mapId, out var instance) ? instance : throw new KeyNotFoundException($"No instance for map '{mapId}'.");

    /// <summary>The map the entity is on (or warping to), or null if it is not in the world. Thread-safe.</summary>
    public string? LocationOf(EntityId id) => _locations.TryGetValue(id, out var instance) ? instance.MapId : null;

    /// <summary>
    /// Queues an intent on the instance that holds (or is about to receive) the entity. Thread-safe. Returns
    /// <see cref="EnqueueResult.UnknownEntity"/> without queuing when the world does not know the entity.
    /// </summary>
    public EnqueueResult TryEnqueue(IIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        if (_locations.TryGetValue(intent.Entity, out var instance)) return instance.TryEnqueue(intent);
        Interlocked.Increment(ref _unknownEntityIntents);
        return EnqueueResult.UnknownEntity;
    }

    /// <summary>
    /// Allocates an id and queues a new entity on a map; it appears on that instance's next tick. Thread-safe. Throws
    /// <see cref="ArgumentException"/> for an unknown map, an unwalkable cell or a facing that is not a <c>Directions</c> term.
    /// </summary>
    public EntityId Spawn(EntityKind kind, string mapId, GridCell cell, string facing) => Spawn(kind, mapId, cell, facing, null);

    /// <summary>
    /// Like <see cref="Spawn(EntityKind, string, GridCell, string)"/>, and <paramref name="initialize"/> runs on that instance's tick when
    /// the entity is added (phase 3), before <c>EntityEnteredMap</c> is raised and before any system or the AOI sees it: the place to set
    /// <see cref="Entity.Stats"/>, <see cref="Entity.DefinitionId"/> and <see cref="Entity.View"/> of a joining player. Thread-safe. An
    /// initializer that throws is logged and the entity joins as it is.
    /// </summary>
    public EntityId Spawn(EntityKind kind, string mapId, GridCell cell, string facing, Action<Entity>? initialize) => Spawn(kind, mapId, cell, facing, initialize, null);

    /// <summary>The same for a saved character (T-702): <paramref name="save"/> is on the entity from the start, so the <see cref="Keeper"/> hears of it whatever becomes of it.</summary>
    public EntityId Spawn(EntityKind kind, string mapId, GridCell cell, string facing, Action<Entity>? initialize, Saving.CharacterTicket? save) =>
        Spawn(kind, mapId, cell, facing, initialize, save, null);

    /// <summary>
    /// The same, and (T-1025) <paramref name="returnKey"/> is what the world remembers the player's channels by: the channel it left the world on is where it
    /// enters again, while that is open and has room and <c>channels.remember_seconds</c> are not over. A player entering a channeled map goes to a channel by
    /// the arrival rule (<see cref="ChannelRules.Choose"/>); every other kind, and a player without a key, is put on channel 1 or by that rule without a memory.
    /// </summary>
    public EntityId Spawn(EntityKind kind, string mapId, GridCell cell, string facing, Action<Entity>? initialize, Saving.CharacterTicket? save, string? returnKey)
    {
        var instance = GetInstanceOrThrow(mapId);
        var entity = CreateEntity(kind, mapId, cell, facing);
        entity.Save = save;
        if (kind == EntityKind.Player && _channeling is not null)
        {
            entity.ReturnKey = returnKey;
            if (returnKey is not null) entity.LastChannels = Recall(returnKey);
            if (instance.Channel is not null) instance = Arrive(entity, mapId, instance.TickNumber, null);
        }
        _locations[entity.Id] = instance;
        instance.Post(new StructuralChange.Add(entity, MapChangeReason.Spawn, initialize));
        return entity.Id;
    }

    /// <summary>
    /// Queues removal of an entity on its instance's next tick. Thread-safe. False if the world does not know it. The removal is never lost,
    /// even when the entity is between maps (a warp in flight, or a spawn not yet applied): it is marked here, so the instance it arrives on
    /// drops it instead of adding it, and a removal that reaches an instance the entity has already left follows it to where it is now.
    /// </summary>
    public bool Despawn(EntityId id)
    {
        if (!_locations.TryGetValue(id, out var instance)) return false;
        _removals[id] = 0;
        instance.Post(new StructuralChange.Remove(id));
        return true;
    }

    /// <summary>
    /// Queues a warp on the entity's instance's next tick (same rules as <see cref="TickContext.Warp"/>). Thread-safe.
    /// False if the world does not know the entity.
    /// </summary>
    public bool Warp(EntityId id, string targetMapId, GridCell targetCell)
    {
        if (!_locations.TryGetValue(id, out var instance)) return false;
        instance.Post(new StructuralChange.Warp(id, targetMapId, targetCell));
        return true;
    }

    internal Entity CreateEntity(EntityKind kind, string mapId, GridCell cell, string facing)
    {
        if (mapId is null || !TryGetGrid(mapId, out var grid)) throw new ArgumentException($"No instance for map '{mapId}'.", nameof(mapId));
        if (!grid.IsWalkable(cell.X, cell.Y)) throw new ArgumentException($"Cell {cell} of '{mapId}' is not walkable.", nameof(cell));
        TickContext.CheckFacing(facing);
        return new Entity(Ids.Next(), kind, mapId, cell, facing);
    }

    internal void SetLocation(EntityId id, MapInstance instance) => _locations[id] = instance;

    /// <summary>The instance that holds (or is about to receive) the entity, or null.</summary>
    internal MapInstance? InstanceOf(EntityId id) => _locations.TryGetValue(id, out var instance) ? instance : null;

    /// <summary>True when <see cref="Despawn"/> was asked for the entity and the removal has not been applied yet.</summary>
    internal bool RemovalPending(EntityId id) => _removals.ContainsKey(id);

    /// <summary>The entity's pending removal is done (applied, or the entity is gone anyway).</summary>
    internal void RemovalDone(EntityId id) => _removals.TryRemove(id, out _);

    /// <summary>Forgets the entity only if <paramref name="instance"/> still holds it (a later warp may have moved it on).</summary>
    internal void ClearLocation(EntityId id, MapInstance instance) =>
        _locations.TryRemove(new KeyValuePair<EntityId, MapInstance>(id, instance));

    // ---- T-1020: private instances ---------------------------------------------------------------------------------------------------------

    /// <summary>The grid of a map of this world, shared or private.</summary>
    internal bool TryGetGrid(string mapId, [NotNullWhen(true)] out MapGrid? grid)
    {
        if (_byMap.TryGetValue(mapId, out var instance))
        {
            grid = instance.Grid;
            return true;
        }
        return _privateGrids.TryGetValue(mapId, out grid);
    }

    /// <summary>
    /// Where a warp of <paramref name="entity"/> from <paramref name="from"/> to <paramref name="targetMapId"/> goes. A shared map: its instance. A private map:
    /// the instance of the entity's group, made now if there is none, or a refusal (an "Instance reasons" term) and null. Called on <paramref name="from"/>'s tick
    /// thread in phase 3; a character let in counts as inside from here on, so the cap holds for characters still on their way.
    /// </summary>
    internal MapInstance? Admit(Entity entity, MapInstance from, string targetMapId, out string? refusal, EntityId? toward = null)
    {
        refusal = null;
        if (_byMap.TryGetValue(targetMapId, out var shared))
            return shared.Channel is not null && entity.Kind == EntityKind.Player ? Arrive(entity, targetMapId, from.TickNumber, toward) : shared;   // T-1025
        if (_instancing is null || entity.Kind != EntityKind.Player || !_privateGrids.TryGetValue(targetMapId, out var grid) || !_instancing.Rules.TryGet(targetMapId, out var rules))
        {
            refusal = "unknown map";
            return null;
        }
        var policy = _instancing.Policy;
        if (entity.InCombatUntilMs > from.TickNumber * TickRate.IntervalMs)
        {
            refusal = InstanceReasons.InCombat;
            return null;
        }
        if (policy.Refusal(entity, rules) is { } why)   // T-1021: a duo's map without a bond, or without the partner
        {
            refusal = why;
            return null;
        }
        var group = policy.GroupOf(entity, rules);
        if (group.Count > rules.MaxPlayers)
        {
            refusal = InstanceReasons.PartyTooLarge;
            return null;
        }
        var owner = policy.OwnerOf(entity, rules);
        var locked = policy.LockedOut(entity, rules, from.Calendar);
        lock (_privateLock)
        {
            if (!_private.TryGetValue((targetMapId, owner), out var instance) && Adoptable(targetMapId, group) is { } theirs)
            {
                // The group has no instance under its own key, but its members are alone in one made under another: a player who walked in alone and formed
                // the party inside, or a party that became another. The instance is the group's from now on.
                _private.Remove((targetMapId, theirs.Private!.Owner));
                theirs.Private.Owner = owner;
                _private.Add((targetMapId, owner), theirs);
                instance = theirs;
            }
            if (instance is not null)
            {
                var lease = instance.Private!;
                if (!lease.Members.Contains(entity.Id) && locked) refusal = InstanceReasons.LockedOut;
                else if (!lease.Inside.Contains(entity.Id) && lease.Inside.Count >= lease.Rules.MaxPlayers) refusal = InstanceReasons.InstanceFull;
                if (refusal is not null) return null;
            }
            else
            {
                if (locked) refusal = InstanceReasons.LockedOut;
                else if (_open >= _instancing.MaxOpen) refusal = InstanceReasons.InstancesBusy;
                if (refusal is not null) return null;
                instance = Open(grid, rules, owner, from.TickNumber);
            }
            instance.Private!.Inside.Add(entity.Id);
            instance.Private.Members.Add(entity.Id);
            return instance;
        }
    }

    /// <summary>
    /// Under the lock: an open instance of the map that holds somebody, and nobody who is not of <paramref name="group"/>: the one a group without an instance of
    /// its own takes over. The oldest, when there are several.
    /// </summary>
    private MapInstance? Adoptable(string mapId, IReadOnlyList<EntityId> group)
    {
        MapInstance? found = null;
        foreach (var ((map, _), candidate) in _private)
        {
            if (!string.Equals(map, mapId, StringComparison.Ordinal)) continue;
            var lease = candidate.Private!;
            if (lease.Inside.Count == 0 || (found is not null && found.Private!.Ordinal < lease.Ordinal)) continue;
            var all = true;
            foreach (var inside in lease.Inside)
            {
                if (group.Contains(inside)) continue;
                all = false;
                break;
            }
            if (all) found = candidate;
        }
        return found;
    }

    /// <summary>Under the lock: makes a private instance, tells whoever listens (<see cref="OnInstance"/>) and lists it. It starts at <paramref name="startTick"/>, so the
    /// simulated times its first character carries (cooldowns, "in combat until") mean the same here as where it came from.</summary>
    private MapInstance Open(MapGrid grid, InstanceRules rules, string owner, long startTick)
    {
        _ordinals.TryGetValue(grid.MapId, out var ordinal);
        _ordinals[grid.MapId] = ordinal + 1;
        var lease = new PrivateInstance(rules, owner, ordinal, startTick);
        var instance = new MapInstance(this, grid, _pipeline.Build(), new Pcg32Random(_seed, StreamFor(grid.MapId, ordinal)), _clock, _log, _intentCapacity, lease, startTick);
        _private.Add((grid.MapId, owner), instance);
        _open++;
        List(instance);
        return instance;
    }

    /// <summary>Under the lock: an instance made after the start takes the newest content, is handed to whoever listens (<see cref="OnInstance"/>) and joins <see cref="Instances"/>.</summary>
    private void List(MapInstance instance)
    {
        if (_lastSwap is { } swap) instance.Adopt(swap.Next);   // made after a hot reload: its systems were built from the first content
        foreach (var attach in _onInstance) attach(instance);
        var all = _all;
        var next = new MapInstance[all.Length + 1];
        all.CopyTo(next, 0);
        next[^1] = instance;
        _all = next;   // last: whoever ticks what is listed finds it with its subscribers in place
    }

    /// <summary>The entity is no longer inside (or on its way into) the private <paramref name="instance"/>. Called on that instance's tick thread.</summary>
    internal void Left(MapInstance instance, EntityId id)
    {
        if (instance.Channel is { } channel)   // T-1025
        {
            lock (_privateLock) channel.Inside.Remove(id);
            return;
        }
        if (instance.Private is not { } lease) return;
        lock (_privateLock) lease.Inside.Remove(id);
    }

    /// <summary>
    /// The private <paramref name="instance"/> takes nobody in from now on; its group's next warp makes a new one. False (and nothing changes) when
    /// <paramref name="onlyIfEmpty"/> and somebody is inside or on the way in. Called on the instance's tick thread.
    /// </summary>
    internal bool BeginClose(MapInstance instance, bool onlyIfEmpty)
    {
        if (instance.Private is not { } lease) return false;
        lock (_privateLock)
        {
            if (lease.Closing) return true;
            if (onlyIfEmpty && lease.Inside.Count > 0) return false;
            Volatile.Write(ref lease._closing, 1);
            if (_private.TryGetValue((instance.MapId, lease.Owner), out var listed) && ReferenceEquals(listed, instance)) _private.Remove((instance.MapId, lease.Owner));
            return true;
        }
    }

    /// <summary>A closing private instance with nobody left in it leaves the world. False while somebody is still on the way in or out. Called on its tick thread.</summary>
    internal bool Drop(MapInstance instance)
    {
        if (instance.Private is not { Closing: true } lease) return false;
        lock (_privateLock)
        {
            if (lease.Inside.Count > 0 || instance.Dropped) return false;
            instance.Dropped = true;
            _open--;
            _all = _all.Where(i => !ReferenceEquals(i, instance)).ToArray();
        }
        InstanceDropped?.Invoke(instance);
        return true;
    }

    // ---- T-1025: channels ------------------------------------------------------------------------------------------------------------------

    /// <summary>True when <paramref name="mapId"/> runs as channels in this world (T-1025).</summary>
    public bool IsChanneled(string mapId) => mapId is not null && _channels.ContainsKey(mapId);

    /// <summary>The open channels of <paramref name="mapId"/> by number, each with the characters inside or on their way in; empty for a map without channels. A copy. Thread-safe.</summary>
    public IReadOnlyList<ChannelLoad> ChannelsOf(string mapId)
    {
        if (mapId is null || !_channels.TryGetValue(mapId, out var list)) return [];
        lock (_privateLock) return Loads(list);
    }

    /// <summary>The number of the channel of <paramref name="mapId"/> that holds (or is about to receive) the entity; 0 when it is elsewhere or the map has no channels. Thread-safe.</summary>
    public int ChannelOn(EntityId id, string mapId) =>
        _locations.TryGetValue(id, out var instance) && instance.Channel is { } channel && string.Equals(instance.MapId, mapId, StringComparison.Ordinal) ? channel.Number : 0;

    /// <summary>The number of the channel that holds (or is about to receive) the entity, whatever the map; 0 when it is on no channeled map. Thread-safe.</summary>
    public int ChannelOf(EntityId id) => _locations.TryGetValue(id, out var instance) && instance.Channel is { } channel ? channel.Number : 0;

    /// <summary>The open channel <paramref name="number"/> of <paramref name="mapId"/>, or false. Thread-safe.</summary>
    public bool TryGetChannel(string mapId, int number, [NotNullWhen(true)] out MapInstance? instance)
    {
        instance = null;
        if (mapId is null || !_channels.TryGetValue(mapId, out var list)) return false;
        lock (_privateLock)
            foreach (var candidate in list)
                if (candidate.Channel!.Number == number) instance = candidate;
        return instance is not null;
    }

    private static ChannelLoad[] Loads(List<MapInstance> list)
    {
        var loads = new ChannelLoad[list.Count];
        for (var i = 0; i < loads.Length; i++) loads[i] = new ChannelLoad(list[i].Channel!.Number, list[i].Channel!.Inside.Count);
        Array.Sort(loads, (a, b) => a.Number.CompareTo(b.Number));
        return loads;
    }

    /// <summary>
    /// The channel of the channeled map <paramref name="mapId"/> that an arriving player goes to (<see cref="ChannelRules.Choose"/>): that of
    /// <paramref name="toward"/> and of the policy's companions (the party leader, the duo partner) while it has room, else the one it last stood on, else
    /// the fullest with room, else a new one, else the least full. The player counts as inside from here on. Called on the tick thread it leaves from, or
    /// on a login's thread; <paramref name="startTick"/> is the tick a new channel starts at.
    /// </summary>
    private MapInstance Arrive(Entity entity, string mapId, long startTick, EntityId? toward)
    {
        var companions = _channeling!.Policy.Companions(entity);   // rosters, read outside the lock
        lock (_privateLock)
        {
            var list = _channels[mapId];
            var spec = list[0].Channel!.Spec;
            var preferred = new List<int>(companions.Count + 2);
            if (toward is { } followed && ChannelOn(followed, mapId) is > 0 and var theirs) preferred.Add(theirs);
            foreach (var companion in companions)
                if (ChannelOn(companion, mapId) is > 0 and var number) preferred.Add(number);
            if (entity.LastChannels is { } last && last.TryGetValue(mapId, out var serial))
                foreach (var candidate in list)
                    if (candidate.Channel!.Serial == serial) preferred.Add(candidate.Channel.Number);
            var loads = Loads(list);
            var chosen = ChannelRules.Choose(loads, spec.Players, spec.Max, preferred);
            MapInstance? instance = null;
            if (chosen == ChannelRules.OpenNew) instance = OpenChannel(list, spec, ChannelRules.NextNumber(loads), startTick);
            else
                foreach (var candidate in list)
                    if (candidate.Channel!.Number == chosen) instance = candidate;
            instance!.Channel!.Inside.Add(entity.Id);
            return instance;
        }
    }

    /// <summary>Under the lock: opens one more channel of a channeled map, with its own systems, tick thread and random stream, exactly as a private instance is made.</summary>
    private MapInstance OpenChannel(List<MapInstance> list, ChannelSpec spec, int number, long startTick)
    {
        var grid = list[0].Grid;
        _ordinals.TryGetValue(grid.MapId, out var ordinal);
        _ordinals[grid.MapId] = ordinal + 1;
        var channel = new MapChannel(spec, number, ++_channelSerial);
        var instance = new MapInstance(this, grid, _pipeline.Build(), new Pcg32Random(_seed, StreamFor(grid.MapId, ordinal)), _clock, _log, _intentCapacity, null, startTick, channel);
        list.Add(instance);
        List(instance);
        return instance;
    }

    /// <summary>
    /// A player's own switch from the channel <paramref name="from"/> to channel <paramref name="number"/> of the same map: the instance, with the player
    /// counted as inside, or null and a "Channel reasons" term (<c>unknown_channel</c>, <c>same_channel</c>, <c>channel_full</c>). Called on
    /// <paramref name="from"/>'s tick thread in phase 3.
    /// </summary>
    internal MapInstance? SwitchTo(Entity entity, MapInstance from, int number, out string? refusal)
    {
        refusal = null;
        if (from.Channel is null || !_channels.TryGetValue(from.MapId, out var list))
        {
            refusal = ChannelReasons.NotChanneled;
            return null;
        }
        lock (_privateLock)
        {
            MapInstance? target = null;
            foreach (var candidate in list)
                if (candidate.Channel!.Number == number) target = candidate;
            if (target is null) refusal = ChannelReasons.UnknownChannel;
            else if (ReferenceEquals(target, from)) refusal = ChannelReasons.SameChannel;
            else if (!ChannelRules.HasRoom(target.Channel!.Inside.Count, target.Channel.Spec.Players)) refusal = ChannelReasons.ChannelFull;
            if (refusal is not null) return null;
            target!.Channel!.Inside.Add(entity.Id);
            return target;
        }
    }

    /// <summary>
    /// The other channel of <paramref name="from"/>'s map that holds <paramref name="toward"/>, with <paramref name="entity"/> counted as inside, when it has
    /// room; null when <paramref name="toward"/> is on this channel, on another map, or its channel is full (the warp then stays on this channel).
    /// </summary>
    internal MapInstance? Follow(Entity entity, MapInstance from, EntityId toward)
    {
        if (from.Channel is null || entity.Kind != EntityKind.Player) return null;
        lock (_privateLock)
        {
            if (!_locations.TryGetValue(toward, out var theirs) || ReferenceEquals(theirs, from) || theirs.Channel is not { } channel || theirs.Dropped) return null;
            if (!string.Equals(theirs.MapId, from.MapId, StringComparison.Ordinal) || !ChannelRules.HasRoom(channel.Inside.Count, channel.Spec.Players)) return null;
            channel.Inside.Add(entity.Id);
            return theirs;
        }
    }

    /// <summary>
    /// A channel other than the first, with nobody inside or on the way in, leaves the world: no arrival finds it any more, its tick thread ends, and what
    /// lay on its ground is gone with it. False (and nothing changes) for channel 1 and while somebody is inside. Called on its tick thread.
    /// </summary>
    internal bool CloseChannel(MapInstance instance)
    {
        if (instance.Channel is not { } channel || channel.Number == ChannelRules.First) return false;
        lock (_privateLock)
        {
            if (channel.Inside.Count > 0 || instance.Dropped) return false;
            instance.Dropped = true;
            _channels[instance.MapId].Remove(instance);
            _all = _all.Where(i => !ReferenceEquals(i, instance)).ToArray();
        }
        foreach (var entity in instance.Entities) ClearLocation(entity.Id, instance);   // its monsters, NPCs and ground items are no longer anywhere
        InstanceDropped?.Invoke(instance);
        return true;
    }

    /// <summary>The player leaves the world from <paramref name="instance"/>: its channels are kept under its key for its next login. Tick thread.</summary>
    internal void Remember(MapInstance instance, Entity entity)
    {
        if (_channeling is not { Rules.RememberMs: > 0 } channeling || entity.ReturnKey is not { } key) return;
        var channels = entity.LastChannels;
        if (instance.Channel is { } here) (channels ??= new Dictionary<string, long>(StringComparer.Ordinal))[instance.MapId] = here.Serial;
        if (channels is null) return;
        var now = _clock.NowMilliseconds;
        lock (_privateLock)
        {
            _remembered[key] = (channels, now + channeling.Rules.RememberMs);
            if (++_rememberedSince < RememberedSweep) return;
            _rememberedSince = 0;
            foreach (var old in _remembered.Where(r => r.Value.UntilMs <= now).Select(r => r.Key).ToList()) _remembered.Remove(old);
        }
    }

    /// <summary>How many leaves pass between two sweeps of the remembered channels whose time is over.</summary>
    private const int RememberedSweep = 64;

    /// <summary>The channels remembered under <paramref name="key"/>, taken out; null when there are none or their time is over.</summary>
    private Dictionary<string, long>? Recall(string key)
    {
        lock (_privateLock)
            return _remembered.Remove(key, out var kept) && kept.UntilMs > _clock.NowMilliseconds ? new Dictionary<string, long>(kept.Channels, StringComparer.Ordinal) : null;
    }

    private MapInstance GetInstanceOrThrow(string mapId) =>
        mapId is not null && _byMap.TryGetValue(mapId, out var instance)
            ? instance
            : throw new ArgumentException($"No instance for map '{mapId}'.", nameof(mapId));

    /// <summary>FNV-1a 64 of the map id: a stable PCG32 stream selector per map.</summary>
    private static ulong StreamFor(string mapId)
    {
        var hash = 14695981039346656037UL;
        foreach (var c in mapId)
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }
        return hash;
    }

    /// <summary>T-1020: the stream of a private map's <paramref name="ordinal"/>-th instance: the map's own number moved on by the ordinal, so a run with the same
    /// seed that makes its instances in the same order repeats, and no instance shares a stream with a shared map.</summary>
    private static ulong StreamFor(string mapId, int ordinal) => unchecked(StreamFor(mapId) + 0x9E3779B97F4A7C15UL * (ulong)(ordinal + 1));
}
