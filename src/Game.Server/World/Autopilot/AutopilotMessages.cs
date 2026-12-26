using Game.Server.Events;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Server.World.Autopilot;

/// <summary>
/// A player asks the server to play its active quests <c>Quests</c> in this order, with the shortcut skills <c>Skills</c> in slot order (T-604). Refused with
/// <see cref="AutopilotRefused"/>; a run in progress is replaced. Routed although the entity is dead, so a dead player is told <c>dead</c>. With <c>Battle</c>, an
/// <see cref="AutoBattleFilters"/> term (T-811), it is auto-battle instead: no quests, the monsters around the cell it starts on. With <c>Support</c> (T-1097) it is support mode:
/// follow a party member, heal and buff the party.
/// </summary>
public sealed record StartAutopilot(EntityId Entity, IReadOnlyList<string> Quests, IReadOnlyList<SkillLevelRecord> Skills, string? Battle = null, SupportOptions? Support = null)
    : IDeadEntityIntent;

/// <summary>
/// A support start's options (T-1097): the party member to follow, the heal share in percent the player chose (null: <c>support.heal_below_percent</c>) and whether it fights the
/// leader's target while nobody needs a heal (off unless asked).
/// </summary>
public sealed record SupportOptions(EntityId Leader, int? HealBelow, bool Assist);

/// <summary>
/// <c>SupportShareChanged</c> (T-1097): whether the follower <c>Player</c>, in support mode, shares its party's EXP (<c>Earns</c>), by the anti-leech guard
/// (<c>support.share_window_ms</c>). Raised when it changes and, with <c>Earns</c> true, when the run ends. Combat leaves a follower that does not earn out of a party's share.
/// </summary>
public sealed record SupportShareChanged(EntityId Player, bool Earns) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.SupportShareChanged;
}

/// <summary>Ends a player's autopilot run for <c>Reason</c>, an <see cref="AutopilotStops"/> term: <c>stopped</c> (the player) or <c>disconnected</c> (the gateway). Ignored without a run.</summary>
public sealed record StopAutopilot(EntityId Entity, string Reason) : IDeadEntityIntent, ICancelsAutomation;

/// <summary>
/// The player sent an order of its own: a run ends (<c>manual_input</c>). Sent by the gateway just before the order itself. <c>IsOrder</c>: that order says where to go or what to
/// fight, so the walk in progress is its to end; otherwise (an item used, a dialogue closed) the run's own walk is stopped too.
/// </summary>
public sealed record ManualInput(EntityId Entity, bool IsOrder) : IDeadEntityIntent, ICancelsAutomation;

/// <summary>What a run is doing, as its owner is told: an <see cref="AutopilotModes"/> term, the quest, an <see cref="AutopilotActivities"/> term and an
/// <see cref="AutopilotPauses"/> or <see cref="AutopilotStops"/> term. An auto-battle run (T-811) has no quest.</summary>
public sealed record AutopilotStatus(string Mode, string? QuestId, string? Doing, string? Reason);

/// <summary><c>AutopilotChanged</c> (T-604): <c>Player</c>'s autopilot status is now <c>Status</c>, different from the last one.</summary>
public sealed record AutopilotChanged(EntityId Player, AutopilotStatus Status) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.AutopilotChanged;
}

/// <summary><c>AutopilotRefused</c> (T-604): a <see cref="StartAutopilot"/> was refused for an <see cref="AutopilotReasons"/> (or, T-811, <see cref="AutoBattleReasons"/>) term about <c>QuestId</c> or <c>SkillId</c>; nothing changed.</summary>
public sealed record AutopilotRefused(EntityId Player, string Reason, string? QuestId, string? SkillId) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.AutopilotRefused;
}
