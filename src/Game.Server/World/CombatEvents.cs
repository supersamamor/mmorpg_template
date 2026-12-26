using Game.Server.Events;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World;

/// <summary>
/// <c>EntityDied</c>: an entity's HP reached 0. Published by combat (T-302) in the tick of the killing hit, with <see cref="Entity.Dead"/>
/// already set; the monster spawner despawns a dead monster it owns and schedules its respawn. <c>Killer</c> is the entity credited with
/// the kill (the one whose hit took the last HP), or null (environment, script). <c>Kind</c>, <c>DefinitionId</c> (the monster id, null for
/// players) and <c>Cell</c> describe the dead entity at the moment of death, so listeners (quests) need not look it up.
/// </summary>
public sealed record EntityDied(EntityId Entity, EntityId? Killer, EntityKind Kind, string? DefinitionId, GridCell Cell) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.EntityDied;
}

/// <summary>
/// <c>DamageDealt</c>: <c>Source</c> attacked <c>Target</c>; one per resolved attack, plus one per share a <c>redirect</c> status sent to its
/// applier (result <c>redirected</c>, T-1002). <c>Amount</c> is the resolver's damage after the target's statuses acted on it (the damage intake,
/// ARCHITECTURE §6.3): 0 on a miss, an immune element, an <c>immune</c> status or a hit wholly absorbed; negative when the element heals. The
/// target's HP changed by <c>Amount</c>, clamped to 0..max_hp, leaving <c>HpLeft</c>. <c>Result</c> is a <see cref="HitResults"/> term. Published
/// by combat (T-302); a passive monster that is hit takes the source as its target. <c>Weakness</c> (T-1006) is true for an attack that landed with
/// an element multiplier above 1 and took HP: what the trigger event <c>weakness_hit</c> listens to. <c>Skill</c> (T-1092) is the skill whose effects dealt it,
/// by its own caster while the skill ran (null for an auto-attack, a status tick, a redirected share, a zone or a trigger): the AOI tells it with the hit so the
/// client can show the skill's effect. Server-side only: it is not sent to a client as such.
/// </summary>
public sealed record DamageDealt(EntityId Source, EntityId Target, int Amount, string Result, int HpLeft, bool Weakness = false, string? Skill = null) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.DamageDealt;
}
