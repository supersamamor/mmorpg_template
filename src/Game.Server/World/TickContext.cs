using Game.Server.Events;
using Game.Shared.Random;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World;

/// <summary>
/// What a system sees during one tick of one instance. Reused across ticks; do not keep it or its
/// <see cref="Intents"/> list after <see cref="ITickSystem.Tick"/> returns. Structural requests
/// (<see cref="Spawn(EntityKind, GridCell, string)"/>, <see cref="Despawn"/>, <see cref="Warp"/>) are queued and applied in tick phase 3, after every
/// system has run, in request order.
/// </summary>
public sealed class TickContext
{
    private static readonly IReadOnlyList<IIntent> NoIntents = [];
    private readonly MapInstance _instance;

    internal TickContext(MapInstance instance) => _instance = instance;

    /// <summary>This tick's number: 0 for an instance's first tick, then +1 per tick.</summary>
    public long TickNumber { get; internal set; }

    /// <summary>Simulated time at the start of this tick: <see cref="TickNumber"/> × <see cref="TickRate.IntervalMs"/>.</summary>
    public long SimTimeMs => TickNumber * TickRate.IntervalMs;

    /// <summary>Simulated milliseconds this tick covers.</summary>
    public int DeltaMs => TickRate.IntervalMs;

    /// <summary>The instance being ticked: its map id, grid and entities.</summary>
    public MapInstance Instance => _instance;

    /// <summary>The instance's random source. The only randomness a system may use.</summary>
    public IRandom Random => _instance.Random;

    /// <summary>The server log. For problems worth an operator's attention; never for per-tick chatter.</summary>
    public IServerLog Log => _instance.Log;

    /// <summary>
    /// T-1014: the calendar as this instance sees it during this tick: whether a schedule is active, the game day and the game week. Read-only and the same
    /// for every system of the tick (the calendar system, first in the pipeline, moves it); unknown (nothing active) without that system or before the first wall time.
    /// </summary>
    public Game.Server.World.Calendar.ICalendarView Calendar => _instance.Calendar;

    /// <summary>
    /// T-1015: the bonuses of the live events that are on (EXP, job EXP, currency, drop chance), in percent points. Read-only and the same for every system of
    /// the tick (the live event system, second in the pipeline, sets it); all 0 without that system or while no event is on.
    /// </summary>
    public Game.Server.World.LiveEvents.IActiveBonuses Bonuses => _instance.Bonuses;

    /// <summary>The intents routed to the system currently running, in arrival order. Owning entities exist and are not dead
    /// (<see cref="IDeadEntityIntent"/>s excepted).</summary>
    public IReadOnlyList<IIntent> Intents { get; internal set; } = NoIntents;

    /// <summary>Queues an event; it is dispatched in phase 4 of this tick.</summary>
    public void Publish<T>(T e) where T : IGameEvent => _instance.Events.Publish(e);

    /// <summary>
    /// Allocates an id and queues a new entity on this instance's map; it appears in phase 3. Throws
    /// <see cref="ArgumentException"/> if the cell is not walkable or the facing is not a <c>Directions</c> term.
    /// </summary>
    public EntityId Spawn(EntityKind kind, GridCell cell, string facing) => Spawn(kind, cell, facing, null);

    /// <summary>
    /// Like <see cref="Spawn(EntityKind, GridCell, string)"/>, and <paramref name="initialize"/> runs when the entity is added (phase 3), before
    /// <c>EntityEnteredMap</c> and before any system or the AOI sees it: the place to set <see cref="Entity.Stats"/> and
    /// <see cref="Entity.DefinitionId"/>. An initializer that throws is logged and the entity joins as it is.
    /// </summary>
    public EntityId Spawn(EntityKind kind, GridCell cell, string facing, Action<Entity>? initialize)
    {
        var entity = _instance.World.CreateEntity(kind, _instance.MapId, cell, facing);
        _instance.Defer(new StructuralChange.Add(entity, MapChangeReason.Spawn, initialize));
        return entity.Id;
    }

    /// <summary>Queues removal of an entity of this instance (phase 3). Unknown ids are ignored then.</summary>
    public void Despawn(EntityId id) => _instance.Defer(new StructuralChange.Remove(id));

    /// <summary>
    /// Queues a warp (phase 3): to another cell of this map, or to another map's instance, which the entity joins on
    /// that instance's next tick. Rejected with a <see cref="WarpRejected"/> event if the map is unknown or the cell is
    /// not walkable there.
    /// </summary>
    public void Warp(EntityId id, string targetMapId, GridCell targetCell) =>
        _instance.Defer(new StructuralChange.Warp(id, targetMapId, targetCell));

    /// <summary>
    /// T-1025: a <see cref="Warp"/> to where <paramref name="toward"/> stands (the duo bond's teleport). On a channeled map it goes to the channel that holds
    /// <paramref name="toward"/> while that has room, also when the map is the one the entity is on; otherwise exactly as <see cref="Warp"/>.
    /// </summary>
    public void WarpToward(EntityId id, string targetMapId, GridCell targetCell, EntityId toward) =>
        _instance.Defer(new StructuralChange.Warp(id, targetMapId, targetCell) { Toward = toward });

    /// <summary>
    /// T-1025: queues the entity's move to channel <paramref name="number"/> of this instance's map, to the cell it stands on; applied in phase 3, where the world
    /// decides (a "Channel reasons" term in a <c>ChannelRefused</c> when it says no). <paramref name="readyAtMs"/> is the clock time from which its next switch
    /// is taken, set only when this one goes through.
    /// </summary>
    public void SwitchChannel(EntityId id, int number, long readyAtMs) =>
        _instance.Defer(new StructuralChange.Switch(id, number, readyAtMs));

    /// <summary>T-1050: the same for staff's move (<paramref name="staff"/>), which phase 3 answers instead of telling the player of a refusal.</summary>
    internal void SwitchChannel(EntityId id, int number, long readyAtMs, Admin.StaffChannelMove staff) =>
        _instance.Defer(new StructuralChange.Switch(id, number, readyAtMs) { Staff = staff });

    internal static void CheckFacing(string facing)
    {
        if (facing is null || !Directions.All.Contains(facing))
            throw new ArgumentException($"'{facing}' is not a Directions term.", nameof(facing));
    }
}

/// <summary>A change to an instance's entity set, applied only in tick phase 3.</summary>
internal abstract record StructuralChange
{
    private StructuralChange()
    {
    }

    /// <summary>Add an entity (spawn or warp arrival); <c>Initialize</c>, if any, runs on the tick just before <c>EntityEnteredMap</c>.</summary>
    public sealed record Add(Entity Entity, MapChangeReason Reason, Action<Entity>? Initialize = null) : StructuralChange;

    /// <summary>Remove (despawn) an entity.</summary>
    public sealed record Remove(EntityId Id) : StructuralChange;

    /// <summary>Move an entity to a cell of this or another map.</summary>
    public sealed record Warp(EntityId Id, string TargetMapId, GridCell TargetCell) : StructuralChange
    {
        /// <summary>T-1025: the entity this warp leads to, or null; on a channeled map the warp follows it to its channel.</summary>
        public EntityId? Toward { get; init; }
    }

    /// <summary>T-1025: the entity moves to another channel of the map it is on, keeping its cell.</summary>
    public sealed record Switch(EntityId Id, int Channel, long ReadyAtMs) : StructuralChange
    {
        /// <summary>T-1050: staff's move this switch answers, or null for the player's own.</summary>
        public Admin.StaffChannelMove? Staff { get; init; }
    }
}
