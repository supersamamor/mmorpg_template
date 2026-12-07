using System.Collections.Generic;
using Game.Shared.Vocabulary;

namespace Game.Shared.Definitions
{
    /// <summary>
    /// A daily track (T-1016, ARCHITECTURE §6.14): a checklist on top of quests. Each entry is a daily quest (<c>reset: daily</c>) worth points the day it is
    /// completed; a milestone pays its rewards once a day when the day's points reach it; and <see cref="CatchUp"/> grants vouchers that make up for a missed day.
    /// Nothing here names a time: the day and the week are the calendar's (<c>balance.yaml</c> <c>calendar</c>). Every display name is data.
    /// </summary>
    public sealed record TrackDef : IDefinition
    {
        /// <summary>Id namespace for daily tracks.</summary>
        public const string IdPrefix = IdPrefixes.Track;

        /// <summary>Track id, e.g. <c>track.dtr</c>.</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>Display name, shown on the checklist.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Display description.</summary>
        public string? Description { get; init; }

        /// <summary>Display name of the track's points, e.g. the sample's "KPI Points".</summary>
        public string PointsName { get; init; } = string.Empty;

        /// <summary>The daily quests that count, each once a day. A later task adds an entry by adding a line here and a quest with <c>reset: daily</c>.</summary>
        public IReadOnlyList<TrackEntryDef> Entries { get; init; } = Empty.List<TrackEntryDef>();

        /// <summary>What the day's points pay, by rising points. Each is claimed once a day.</summary>
        public IReadOnlyList<TrackMilestoneDef> Milestones { get; init; } = Empty.List<TrackMilestoneDef>();

        /// <summary>Vouchers for a missed day; left out, the track has none.</summary>
        public TrackCatchUpDef? CatchUp { get; init; }
    }

    /// <summary>One entry of a track: a daily quest and what completing it is worth that day.</summary>
    public sealed record TrackEntryDef
    {
        /// <summary>The quest (<c>quest.*</c>, <c>reset: daily</c>).</summary>
        public string QuestId { get; init; } = string.Empty;

        /// <summary>Points for completing it, once a day. At least 1.</summary>
        public int Points { get; init; }
    }

    /// <summary>One milestone of a track: rewards for reaching <see cref="Points"/> in a day.</summary>
    public sealed record TrackMilestoneDef
    {
        /// <summary>The day's points it needs: at least 1, at most the sum of the entries' points, and no two milestones at the same points.</summary>
        public int Points { get; init; }

        /// <summary>Display name, e.g. a chest's.</summary>
        public string? Name { get; init; }

        /// <summary>What it pays: the quest reward types except <c>status</c>. Items and currency go into the bag in one transaction with the claim.</summary>
        public IReadOnlyList<RewardDef> Rewards { get; init; } = Empty.List<RewardDef>();
    }

    /// <summary>Catch-up vouchers of a track: granted each game week, each makes up for one missed day (ARCHITECTURE §6.14 has the exact rule).</summary>
    public sealed record TrackCatchUpDef
    {
        /// <summary>Display name of a voucher.</summary>
        public string VoucherName { get; init; } = string.Empty;

        /// <summary>Vouchers granted when a new game week begins. At least 1.</summary>
        public int VouchersPerWeek { get; init; }

        /// <summary>The most vouchers a character holds; a grant stops here. At least <see cref="VouchersPerWeek"/>.</summary>
        public int MaxVouchers { get; init; }
    }
}
