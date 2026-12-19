using System.Collections.Generic;
using Game.Shared.Vocabulary;

namespace Game.Shared.Definitions
{
    /// <summary>
    /// A risk mode (T-1023, ARCHITECTURE §6.17): a toggle a player switches on outside safe zones. While it is on the character has the mode's
    /// <see cref="Bonuses"/> (through the live events' bonus path and cap, §6.13), a status grows on it stack by stack, and what it picks up from monsters goes to a
    /// pouch instead of the bag. The pouch is moved to the bag when the character stands in a safe zone, and destroyed when it dies.
    /// Server only: a client is told the names and texts of the modes, never a number.
    /// </summary>
    public sealed record RiskModeDef : IDefinition
    {
        /// <summary>Id namespace for risk modes.</summary>
        public const string IdPrefix = IdPrefixes.RiskMode;

        /// <summary>Mode id, e.g. <c>risk_mode.overtime</c>.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Display name, shown on the toggle and as a mark while the mode is on.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Display description: what the mode gives, in the game's words.</summary>
        public string Description { get; init; } = string.Empty;

        /// <summary>What the player is told before switching on: what is at risk. Shown in the confirmation.</summary>
        public string RiskText { get; init; } = string.Empty;

        /// <summary>Display name of the pouch, e.g. "Unbanked OT loot".</summary>
        public string PouchName { get; init; } = string.Empty;

        /// <summary>
        /// What the character has more of while the mode is on. A "Bonus kinds" term a character can carry: <c>exp</c>, <c>job_exp</c> or <c>drop_rate</c>; no kind twice.
        /// Added to the live events' bonuses and a run bonus, cut together at <c>events.max_bonus_percent</c>.
        /// </summary>
        public IReadOnlyList<LiveEventBonusDef> Bonuses { get; init; } = Empty.List<LiveEventBonusDef>();

        /// <summary>
        /// The status (<c>status.*</c>) that grows while the mode is on: one stack every <see cref="StatusIntervalSeconds"/>, up to the status's own <c>max_stacks</c>.
        /// It is held without a timer; it ends when the character dies, and once the mode is off and the character stands in a safe zone. Null: none.
        /// </summary>
        public string? StatusId { get; init; }

        /// <summary>Seconds of the mode being on for each stack of <see cref="StatusId"/>. At least 1 when a status is named.</summary>
        public int StatusIntervalSeconds { get; init; }

        /// <summary>How many different items the pouch holds (a stack of one item counts once, whatever its quantity). From 1 to <see cref="RiskModes.RiskRules.MaxPouchSlots"/>.</summary>
        public int PouchSlots { get; init; }

        /// <summary>Seconds after any switch (on, off, or the death that ends the mode) before the next switch is taken. From 0 to <see cref="RiskModes.RiskRules.MaxCooldownSeconds"/>.</summary>
        public int ToggleCooldownSeconds { get; init; }
    }
}
