using Game.Server.Events;
using Game.Shared.Effects;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Effects;

/// <summary>
/// <c>StatusApplied</c>: <c>Caster</c> applied <c>StatusId</c> to <c>Target</c>; <c>Change</c> says whether it started, stacked or was only refreshed.
/// It now has <c>Stacks</c> and ends at <c>EndsAtMs</c> (simulated time). Raised by the effect runner's host (combat).
/// </summary>
public sealed record StatusApplied(EntityId Caster, EntityId Target, string StatusId, StatusChange Change, int Stacks, long EndsAtMs) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.StatusApplied;
}

/// <summary><c>StatusExpired</c>: <c>StatusId</c> on <c>Target</c> ran out; its modifiers are gone.</summary>
public sealed record StatusExpired(EntityId Target, string StatusId) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.StatusExpired;
}

/// <summary><c>StatusRemoved</c>: <c>StatusId</c> on <c>Target</c> ended early, for a <see cref="StatusEndReasons"/> term; its modifiers are gone.</summary>
public sealed record StatusRemoved(EntityId Target, string StatusId, string Reason) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.StatusRemoved;
}

/// <summary>
/// <c>DamageAbsorbed</c> (T-1002): the <c>absorb</c> pool of <c>StatusId</c> on <c>Target</c> soaked <c>Amount</c> of the damage <c>Source</c> dealt, before its HP;
/// <c>PoolLeft</c> is what the pool still holds (at 0 the status ends, <c>depleted</c>). Server-side only: the pool is never sent to a client.
/// </summary>
public sealed record DamageAbsorbed(EntityId Source, EntityId Target, string StatusId, int Amount, long PoolLeft) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.DamageAbsorbed;
}

/// <summary>
/// <c>DamageRedirected</c> (T-1002): the <c>redirect</c> of <c>StatusId</c> on <c>From</c> sent <c>Amount</c> of the damage <c>Source</c> dealt it to <c>To</c>, the status's
/// applier. Raised before that damage lands on <c>To</c> (its own <c>DamageDealt</c>, result <c>redirected</c>, follows).
/// </summary>
public sealed record DamageRedirected(EntityId Source, EntityId From, EntityId To, string StatusId, int Amount) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.DamageRedirected;
}

/// <summary>
/// <c>DeathPrevented</c> (T-1002): damage by <c>Source</c> would have killed <c>Entity</c>; the <c>on_lethal</c> of <c>StatusId</c> kept it at 1 HP and runs its effects next.
/// It can do so again at <c>ReadyAtMs</c> (simulated time of this map).
/// </summary>
public sealed record DeathPrevented(EntityId Entity, EntityId Source, string StatusId, long ReadyAtMs) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.DeathPrevented;
}

/// <summary><c>HpRestored</c>: a <c>heal</c> by <c>Source</c> gave <c>Target</c> <c>Amount</c> HP (after the cap at max HP), leaving <c>Hp</c>.</summary>
public sealed record HpRestored(EntityId Source, EntityId Target, int Amount, int Hp) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.HpRestored;
}

/// <summary><c>SpRestored</c>: a <c>restore_sp</c> by <c>Source</c> gave <c>Target</c> <c>Amount</c> SP (after the cap at max SP), leaving <c>Sp</c>.</summary>
public sealed record SpRestored(EntityId Source, EntityId Target, int Amount, int Sp) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.SpRestored;
}

/// <summary>
/// <c>KnockedBack</c>: a <c>knockback</c> by <c>Source</c> pushes <c>Target</c> from <c>From</c> to <c>To</c>. The move itself is a same-map warp,
/// applied in phase 3 of the same tick: walkers stop (<c>MovementStopped</c> <c>warped</c>), and observers see a cell change.
/// </summary>
public sealed record KnockedBack(EntityId Source, EntityId Target, GridCell From, GridCell To) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.KnockedBack;
}

/// <summary>
/// <c>Pulled</c> (T-1005): a <c>pull</c> by <c>Source</c> draws <c>Target</c> from <c>From</c> to <c>To</c>, toward the source. The move itself is the
/// same same-map warp as a knockback's (phase 3 of the same tick): walkers stop (<c>MovementStopped</c> <c>warped</c>), observers see a cell change.
/// </summary>
public sealed record Pulled(EntityId Source, EntityId Target, GridCell From, GridCell To) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.Pulled;
}

/// <summary><c>Teleported</c>: a <c>teleport</c> sends <c>Entity</c> to <c>Cell</c> of <c>MapId</c> (a warp, applied in phase 3 of the same tick).</summary>
public sealed record Teleported(EntityId Entity, string MapId, GridCell Cell) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.Teleported;
}

/// <summary>
/// <c>SummonRequested</c>: a <c>summon</c> by <c>Owner</c> asks for <c>Count</c> × <c>MonsterId</c> near <c>Near</c>, each living <c>DurationMs</c>
/// (null: until killed). The spawner creates them on its next tick, by its own rules and within the cap.
/// </summary>
public sealed record SummonRequested(EntityId Owner, string MonsterId, int Count, GridCell Near, int? DurationMs) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.SummonRequested;
}

/// <summary>
/// <c>MonsterSummoned</c>: the spawner created <c>Monster</c> (a <c>MonsterId</c>) on <c>Cell</c> for <c>Owner</c>; it is despawned at <c>ExpiresAtMs</c>
/// (simulated time; <see cref="long.MaxValue"/> for never), and is never respawned.
/// </summary>
public sealed record MonsterSummoned(EntityId Owner, EntityId Monster, string MonsterId, GridCell Cell, long ExpiresAtMs) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.MonsterSummoned;
}

/// <summary><c>AreaApplied</c>: an <c>area</c> by <c>Caster</c> around <c>Center</c> (<c>Radius</c> cells) ran its children on <c>Targets</c> entities.</summary>
public sealed record AreaApplied(EntityId Caster, GridCell Center, int Radius, int Targets) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.AreaApplied;
}

/// <summary>
/// <c>SkillCastStarted</c>: <c>Caster</c> began casting <c>SkillId</c> at <c>Level</c> on <c>Target</c> (an entity) or <c>Cell</c>; it resolves
/// after <c>CastMs</c> of simulated time (the skill's <c>cast_time_ms</c> × the caster's <c>cast_time_mod</c>) unless interrupted.
/// </summary>
public sealed record SkillCastStarted(EntityId Caster, string SkillId, int Level, EntityId? Target, GridCell? Cell, int CastMs) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.SkillCastStarted;
}

/// <summary>
/// <c>SkillRequested</c>: <c>Caster</c> finished casting <c>SkillId</c> at <c>Level</c> on <c>Target</c> (null for a self or ground skill) or
/// <c>Cell</c> (ground). Combat resolves it on its next tick, re-checking everything (like <c>AttackRequested</c>), and runs its effects.
/// <c>SpCost</c> (T-1006) is the SP the caster paid for it (0 for a monster's skill). <c>CurrencyCost</c> (T-1009) is the currency the inventory was asked
/// to take for it (<c>SkillCostRequested</c>; 0 for none and for a monster's skill): above 0, combat holds the request one more tick for the inventory's
/// answer (<c>SkillCostResolved</c>) and runs the effects only when it says the cost was taken. <c>Phase</c> (T-1018): the skill of a monster's phase, not a
/// cast: a status that prevents skills does not refuse it.
/// </summary>
public sealed record SkillRequested(EntityId Caster, string SkillId, int Level, EntityId? Target, GridCell? Cell, long SimTimeMs, int SpCost = 0, long CurrencyCost = 0,
    bool Phase = false) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.SkillRequested;
}

/// <summary>
/// <c>SkillCostRequested</c> (T-1009): the cast of <c>SkillId</c> by the player <c>Player</c> ended, and the skill costs <c>Amount</c> currency (its
/// <c>currency_cost</c>, above 0). Raised by combat where it takes the SP, right before the cast's <c>SkillRequested</c>. Combat only asks: the bag is the
/// inventory's (hard rule 7), which takes the amount in one step or not at all and answers with <c>SkillCostResolved</c>.
/// </summary>
public sealed record SkillCostRequested(EntityId Player, string SkillId, long Amount) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.SkillCostRequested;
}

/// <summary>
/// <c>SkillCostResolved</c> (T-1009): the inventory's answer to a <c>SkillCostRequested</c>. <c>Reason</c> null: <c>Amount</c> was taken from the bag (the
/// owner hears of it as <c>InventoryChanged</c> <c>skill_cost</c>). Otherwise a "Skill reasons" term (<c>cannot_afford</c>: the bag no longer holds it) and
/// nothing changed; combat then refuses the skill and gives back what the cast took.
/// </summary>
public sealed record SkillCostResolved(EntityId Player, string SkillId, long Amount, string? Reason) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.SkillCostResolved;
}

/// <summary>
/// <c>SkillUsed</c>: <c>SkillId</c> by <c>Caster</c> resolved on <c>Target</c> (the caster for a self skill) or <c>Cell</c>; its effects ran.
/// <c>SpCost</c> (T-1006) is the SP it cost its caster: the formula variable <c>event_sp_cost</c> of a <c>skill_used</c> trigger.
/// </summary>
public sealed record SkillUsed(EntityId Caster, string SkillId, int Level, EntityId? Target, GridCell? Cell, int SpCost = 0) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.SkillUsed;

    /// <summary>
    /// T-1105: its effects placed a <c>hidden</c> ground zone of its caster's (a trap). A hidden zone reaches no client (T-1081), so neither does this use: the
    /// AOI sends no <c>uses</c> entry for it and drops the skill id from its hits, to every observer.
    /// </summary>
    public bool PlacedHiddenZone { get; init; }
}

/// <summary><c>SkillRefused</c>: a <c>SkillRequested</c> was dropped for a <see cref="SkillReasons"/> term; nothing ran.</summary>
public sealed record SkillRefused(EntityId Caster, string SkillId, EntityId? Target, string Reason) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.SkillRefused;
}

/// <summary>One status as others see it (ARCHITECTURE §10): id, stacks, when it ends and whether it is a debuff. Never chances or numbers.</summary>
public readonly record struct StatusIcon(string Id, int Stacks, long EndsAtMs, bool Debuff);

/// <summary>
/// What observers see of an entity's statuses, on <see cref="Entity.StatusLook"/>: set by combat (the runner's host) whenever the set changes, read
/// by the AOI. Immutable; a new object means a change (as <see cref="Inventory.WornLook"/>). In application order.
/// </summary>
public sealed class StatusLook
{
    /// <summary>No statuses.</summary>
    public static readonly StatusLook None = new([], 0);

    /// <summary>Creates a look.</summary>
    public StatusLook(IReadOnlyList<StatusIcon> icons, int revision)
    {
        Icons = icons;
        Revision = revision;
    }

    /// <summary>The statuses.</summary>
    public IReadOnlyList<StatusIcon> Icons { get; }

    /// <summary>The <see cref="StatusSet.Revision"/> it was built from.</summary>
    public int Revision { get; }
}

/// <summary>
/// <c>SkillCastEnded</c> (T-502): the cast of <c>SkillId</c> by <c>Caster</c> ended with a <see cref="Game.Shared.Protocol.CastResults"/> term: <c>done</c>
/// (the cast time ran out; <c>SkillRequested</c> follows), <c>cancelled</c> (the caster moved, gave a new order or stopped) or <c>interrupted</c>.
/// Raised for every caster whose cast had a cast time (monsters included), so observers can close the cast bar.
/// </summary>
public sealed record SkillCastEnded(EntityId Caster, string SkillId, string Result) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.SkillCastEnded;
}

/// <summary>
/// <c>InterruptRequested</c> (T-1003): an <c>interrupt</c> effect by <c>Source</c> landed on <c>Target</c>, whose casts combat does not run (a monster's are the
/// monster AI's). The AI ends a running cast when it hears this (<c>SkillCastEnded</c> <c>interrupted</c>, then <c>SkillInterrupted</c>); a target that is not
/// casting ignores it.
/// </summary>
public sealed record InterruptRequested(EntityId Source, EntityId Target) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.InterruptRequested;
}

/// <summary>
/// <c>SkillInterrupted</c> (T-1003): an <c>interrupt</c> effect by <c>Source</c> ended the running cast of <c>SkillId</c> by <c>Target</c>. Raised right after that
/// cast's <c>SkillCastEnded</c> (<c>interrupted</c>), by whoever runs the cast: combat for a player, the monster AI for a monster. Nothing was paid and no
/// cooldown started.
/// </summary>
public sealed record SkillInterrupted(EntityId Source, EntityId Target, string SkillId) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.SkillInterrupted;
}

/// <summary>
/// <c>TauntRequested</c> (T-1004): a <c>taunt</c> effect by <c>Source</c>, of the players' side, landed on <c>Target</c>, a living monster of the wild side, for
/// <c>DurationMs</c> of simulated time. Combat only asks: a monster's target is the monster AI's (hard rule 7). The AI rolls the monster's
/// <c>ai.taunt_resist</c> and, when the taunt lands, answers with <c>AggroGained</c> <c>taunted</c> on its next tick.
/// </summary>
public sealed record TauntRequested(EntityId Source, EntityId Target, long DurationMs) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.TauntRequested;
}

/// <summary>
/// <c>SkillCooldownStarted</c> (T-502): <c>SkillId</c> of player <c>Player</c> is on cooldown for <c>Ms</c> milliseconds from now. Raised when a cast
/// starts the cooldown, and again (T-1006) when a <c>reduce_cooldown</c> effect shortened it, with the time now left; a cooldown cut to nothing is
/// told as 1 ms, because a client ignores a cooldown of 0.
/// </summary>
public sealed record SkillCooldownStarted(EntityId Player, string SkillId, int Ms) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.SkillCooldownStarted;
}

/// <summary><c>SkillLearnRefused</c> (T-502): a <c>learn_skill</c> of <c>Player</c> was refused for a <see cref="SkillReasons"/> term.</summary>
public sealed record SkillLearnRefused(EntityId Player, string SkillId, string Reason) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.SkillLearnRefused;
}

/// <summary><c>JobChangeRefused</c> (T-502): a <c>change_job</c> of <c>Player</c> was refused; <c>Reason</c> is the first failed requirement's term.</summary>
public sealed record JobChangeRefused(EntityId Player, string JobId, string Reason) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.JobChangeRefused;
}

/// <summary><c>StatRaised</c> (T-503): <c>Player</c> raised primary stat <c>Stat</c> to <c>Value</c>, spending <c>Cost</c> stat points.</summary>
public sealed record StatRaised(EntityId Player, string Stat, int Value, int Cost) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.StatRaised;
}

/// <summary><c>StatRaiseRefused</c> (T-503): a <c>raise_stat</c> of <c>Player</c> was refused for a <see cref="StatReasons"/> term; nothing changed.</summary>
public sealed record StatRaiseRefused(EntityId Player, string Stat, string Reason) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.StatRaiseRefused;
}

/// <summary><c>StatsReset</c> (T-503): <c>Player</c>'s allocated stats went back to the start value; <c>Refunded</c> stat points came back.</summary>
public sealed record StatsReset(EntityId Player, int Refunded) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.StatsReset;
}

/// <summary><c>SkillsReset</c> (T-503): <c>Player</c>'s learned skills went back to 0; <c>Refunded</c> skill points came back.</summary>
public sealed record SkillsReset(EntityId Player, int Refunded) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.SkillsReset;
}

/// <summary>
/// <c>StatusHoldRequested</c> (T-1023): a system asks combat, which alone changes statuses, to hold <c>StatusId</c> on <c>Target</c> at <c>Stacks</c> stacks
/// (within the status's <c>max_stacks</c>), with no timer and the target as its own applier. Combat does it on its next tick, as it holds an aura's status
/// (a new one starts; one that is there is brought to the count); ended with <c>AuraUncovered</c>. Server-side only.
/// </summary>
public sealed record StatusHoldRequested(EntityId Target, string StatusId, int Stacks) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.StatusHoldRequested;
}
