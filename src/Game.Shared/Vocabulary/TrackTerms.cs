namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// Why a milestone claim or a catch-up voucher was refused (T-1016). In <c>TrackRefused</c> and on the wire as <c>rejected</c> (<c>intent</c> <c>track_claim</c>).
    /// VOCABULARY.md: "Track reasons".
    /// </summary>
    public static class TrackReasons
    {
        /// <summary><c>unknown_track</c>: no track with this id.</summary>
        public const string UnknownTrack = "unknown_track";

        /// <summary><c>unknown_milestone</c>: the track has no milestone at these points.</summary>
        public const string UnknownMilestone = "unknown_milestone";

        /// <summary><c>not_enough_points</c>: today's points are below the milestone.</summary>
        public const string NotEnoughPoints = "not_enough_points";

        /// <summary><c>already_claimed</c>: the milestone was claimed today.</summary>
        public const string AlreadyClaimed = "already_claimed";

        /// <summary><c>no_voucher</c>: no catch-up voucher is left (or the track has none).</summary>
        public const string NoVoucher = "no_voucher";

        /// <summary><c>no_missed_day</c>: there is no missed day to catch up. Today is never one.</summary>
        public const string NoMissedDay = "no_missed_day";

        /// <summary><c>busy</c>: an earlier claim of this track is still being paid.</summary>
        public const string Busy = "busy";

        /// <summary><c>inventory_full</c>: the rewards do not fit (no free entry); nothing changed.</summary>
        public const string InventoryFull = "inventory_full";

        /// <summary><c>too_heavy</c>: the rewards would pass the weight limit; nothing changed.</summary>
        public const string TooHeavy = "too_heavy";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(UnknownTrack, UnknownMilestone, NotEnoughPoints, AlreadyClaimed, NoVoucher, NoMissedDay, Busy, InventoryFull, TooHeavy);
    }
}
