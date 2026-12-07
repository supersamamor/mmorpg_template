using System.Collections.Generic;
using Game.Shared.Vocabulary;

namespace Game.Shared.Definitions
{
    /// <summary>
    /// A live event (T-1015, ARCHITECTURE §6.13): something that is on while a schedule (<c>schedule.*</c>, §6.12) is active. It gives its <see cref="Bonuses"/> to
    /// everyone playing, is announced when it starts and ends, and is listed to the players while it is on. What is only <i>available</i> during an event (a quest, a
    /// shop, a dialogue line) is not written here: it is a dialogue choice with a <c>schedule_active</c> condition on the same schedule.
    /// Server only: a client is told the name and the description of the events that are on, never a number.
    /// </summary>
    public sealed record LiveEventDef : IDefinition
    {
        /// <summary>Id namespace for live events.</summary>
        public const string IdPrefix = IdPrefixes.Event;

        /// <summary>Event id, e.g. <c>event.night_differential</c>.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>The schedule (<c>schedule.*</c>) the event is on with.</summary>
        public string ScheduleId { get; init; } = string.Empty;

        /// <summary>Display name, shown to players while the event is on.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Display description: what the event gives, in the game's words. Shown to players with the name.</summary>
        public string? Description { get; init; }

        /// <summary>What the event raises while it is on. May be empty (an event that only opens quests or shops); no kind twice.</summary>
        public IReadOnlyList<LiveEventBonusDef> Bonuses { get; init; } = Empty.List<LiveEventBonusDef>();

        /// <summary>Said to everyone playing when the event starts; left out, nothing is said.</summary>
        public string? StartAnnouncement { get; init; }

        /// <summary>Said to everyone playing when the event ends; left out, nothing is said.</summary>
        public string? EndAnnouncement { get; init; }
    }

    /// <summary>One bonus of a live event: <see cref="Percent"/> more of what <see cref="Kind"/> names, while the event is on.</summary>
    public sealed record LiveEventBonusDef
    {
        /// <summary>A "Bonus kinds" term: <c>exp</c>, <c>job_exp</c>, <c>currency</c>, <c>drop_rate</c> or <c>affinity</c>.</summary>
        public string Kind { get; init; } = string.Empty;

        /// <summary>Percent points added: 20 is +20%. From 1 to <see cref="LiveEvents.LiveEventRules.MaxPercent"/>.</summary>
        public int Percent { get; init; }
    }

    /// <summary>The <c>events</c> section of <c>balance.yaml</c> (T-1015).</summary>
    public sealed record LiveEventBalanceDef
    {
        /// <summary>
        /// The most the bonuses of every event active at once add up to, per kind, in percent points: 0 to <see cref="LiveEvents.LiveEventRules.MaxPercent"/>.
        /// Bonuses of the same kind add up, and the sum is cut here. Default 0: without it in <c>balance.yaml</c> no event bonus counts.
        /// </summary>
        public int MaxBonusPercent { get; init; }
    }
}
