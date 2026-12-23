using Game.Server.Events;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Monsters;

/// <summary>
/// <c>EntitySpawned</c>: the spawner created a monster of <c>DefinitionId</c> at <c>Cell</c>, its home, for entry <c>SpawnIndex</c> of the
/// map grid's <c>spawns</c>. Raised in the tick the entity is added, so handlers already find it in the instance.
/// </summary>
public sealed record EntitySpawned(EntityId Entity, EntityKind Kind, string DefinitionId, GridCell Cell, int SpawnIndex) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.EntitySpawned;
}

/// <summary><c>AggroGained</c>: <c>Monster</c> took <c>Target</c> as its target, for an <see cref="AggroReasons"/> term.</summary>
public sealed record AggroGained(EntityId Monster, EntityId Target, string Reason) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.AggroGained;
}

/// <summary><c>AggroLost</c>: <c>Monster</c> dropped <c>Target</c> and walks home, for an <see cref="AggroReasons"/> term.</summary>
public sealed record AggroLost(EntityId Monster, EntityId Target, string Reason) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.AggroLost;
}

/// <summary>
/// <c>AttackRequested</c>: <c>Attacker</c> decided to auto-attack <c>Target</c> this tick. It stood on <c>AttackerCell</c>, the target on
/// <c>TargetCell</c>, at Chebyshev distance at most <c>Range</c> (the monster's <c>attack_range</c>). The AI only decides: combat (T-302)
/// resolves hit, damage and death, and may still refuse (target dead or out of range by then). One request per attack, at the monster's
/// <c>aspd</c> (attacks per second); <c>SimTimeMs</c> is the tick's simulated time.
/// </summary>
public sealed record AttackRequested(EntityId Attacker, EntityId Target, GridCell AttackerCell, GridCell TargetCell, int Range, long SimTimeMs)
    : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.AttackRequested;
}

/// <summary>
/// <c>MonsterReturned</c>: <c>Monster</c>, which had given up a chase, is back on its home <c>Cell</c> (walked there or was put back after
/// <c>ai.return_timeout_ms</c>). Combat (T-302) reacts: the damage shares reset, and with <c>ai.heal_on_return</c> its HP is full again.
/// </summary>
public sealed record MonsterReturned(EntityId Monster, GridCell Cell) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.MonsterReturned;
}

/// <summary>
/// <c>BossPhaseChanged</c> (T-1018): <c>Boss</c>, a monster of <c>MonsterId</c>, fired phase <c>Phase</c> of its definition's <c>phases</c> (1 is the first)
/// because its HP was at or below <c>AtHpPercent</c> percent of its maximum for the first time in this fight. Raised by the monster AI, once per phase,
/// in list order when one hit crossed several thresholds; the phase's skills follow as <c>SkillRequested</c> in the same tick. The trigger system
/// feeds it to the <c>boss_phase</c> triggers of everybody alive on the instance. Server bus only: the AOI hears it and tells whoever sees the monster the
/// phase number, as the view field <c>phase</c> (T-1046); the threshold never leaves the server.
/// </summary>
public sealed record BossPhaseChanged(EntityId Boss, string MonsterId, int Phase, int AtHpPercent) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.BossPhaseChanged;
}
