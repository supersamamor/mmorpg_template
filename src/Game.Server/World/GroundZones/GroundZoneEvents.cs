using Game.Server.Events;
using Game.Shared.Effects;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.GroundZones;

/// <summary>
/// <c>ZoneRequested</c> (T-1008): a <c>zone</c> effect of <c>Caster</c> ran. Combat, the effect runner's host, asks the ground zone system to
/// place <c>Zone</c> around <c>Center</c> at skill level <c>Level</c>, to stay <c>DurationMs</c> once armed; the system places it on its next
/// tick. Server-side only (hard rule 11): it carries the compiled effects.
/// </summary>
public sealed record ZoneRequested(EntityId Caster, CompiledZone Zone, GridCell Center, int Level, long DurationMs) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ZoneRequested;
}

/// <summary>
/// <c>ZonePlaced</c> (T-1008): the ground zone <c>ZoneId</c> (unique on its map instance) of <c>Caster</c> lies around <c>Center</c> with
/// <c>Radius</c>. It acts on <c>Side</c> (a "Ground zone sides" term, relative to the caster's side, which is <c>CasterOnPlayerSide</c>), arms
/// at <c>ArmsAtMs</c> and ends at <c>EndsAtMs</c> at the latest (simulated time of the instance). <c>VfxAssetKey</c> is what shows it.
/// T-1081: the AOI hears it and shows the zone to the observers in view, as friend or foe by <see cref="CasterSide"/>, unless it is <c>Hidden</c>: a hidden
/// zone is never sent to any client (ARCHITECTURE §6.3).
/// </summary>
public sealed record ZonePlaced(long ZoneId, EntityId Caster, bool CasterOnPlayerSide, GridCell Center, int Radius, string Side, bool Hidden, long ArmsAtMs,
    long EndsAtMs, string? VfxAssetKey) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ZonePlaced;

    /// <summary>
    /// T-1081: the caster's <c>Entity.Side</c> when it placed the zone (0 the monsters', 1 plus the team for the players'), the side the zone acts for. An
    /// observer of the same side is told it is a friendly zone.
    /// </summary>
    public int CasterSide { get; init; }

    /// <summary>True when the side the zone acts on is the players' side (players and their summons), false when it is the monsters'.</summary>
    public bool TargetsPlayerSide => string.Equals(Side, GroundZoneSides.Allies, StringComparison.Ordinal) == CasterOnPlayerSide;

    /// <summary>
    /// Whether an observer of the given side may be told of this zone (hard rule 11): always, unless it is <c>Hidden</c> and the observer is of
    /// the side it acts on. A hidden trap is for its caster's side to see. The same answer holds for the zone's <c>ZoneArmed</c> and
    /// <c>ZoneEnded</c>, which name it by id only.
    /// </summary>
    public bool MayBeShownTo(bool observerOnPlayerSide) => !Hidden || observerOnPlayerSide != TargetsPlayerSide;
}

/// <summary><c>ZoneArmed</c> (T-1008): the <c>arm_delay_ms</c> of ground zone <c>ZoneId</c> is over: it acts from now on.</summary>
public sealed record ZoneArmed(long ZoneId) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ZoneArmed;
}

/// <summary>
/// <c>ZoneTriggered</c> (T-1008): the ground zone system decided that ground zone <c>ZoneId</c> acts. <c>Phase</c> is a "Ground zone phases"
/// term: <c>enter</c> and <c>tick</c> name the one entity <c>Target</c>; <c>expire</c> has none (everybody inside, worked out when it runs).
/// Combat runs that list of <c>Zone</c> on its next tick, with <c>Caster</c> as caster at <c>Level</c>. Server-side only (hard rule 11): it
/// carries the compiled effects, and it would give a hidden zone away.
/// </summary>
public sealed record ZoneTriggered(long ZoneId, string Phase, EntityId Caster, EntityId? Target, CompiledZone Zone, GridCell Center, int Level) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ZoneTriggered;
}

/// <summary><c>ZoneEnded</c> (T-1008): ground zone <c>ZoneId</c> is gone, for a "Ground zone end reasons" term.</summary>
public sealed record ZoneEnded(long ZoneId, string Reason) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ZoneEnded;
}
