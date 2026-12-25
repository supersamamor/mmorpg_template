namespace Game.Shared.Vocabulary
{
    /// <summary>Namespace prefixes of content ids, one per definition type. VOCABULARY.md: "Id namespaces".</summary>
    public static class IdPrefixes
    {
        /// <summary><c>job.</c>: Job / class (<c>job.warden</c>).</summary>
        public const string Job = "job.";

        /// <summary><c>skill.</c>: Skill (<c>skill.bash</c>).</summary>
        public const string Skill = "skill.";

        /// <summary><c>item.</c>: Item of any kind (<c>item.red_potion</c>).</summary>
        public const string Item = "item.";

        /// <summary><c>monster.</c>: Monster (<c>monster.slime</c>).</summary>
        public const string Monster = "monster.";

        /// <summary><c>status.</c>: Buff / debuff (<c>status.stun</c>).</summary>
        public const string Status = "status.";

        /// <summary><c>quest.</c>: Quest (<c>quest.first_hunt</c>).</summary>
        public const string Quest = "quest.";

        /// <summary><c>npc.</c>: NPC (<c>npc.guide</c>).</summary>
        public const string Npc = "npc.";

        /// <summary><c>dialogue.</c>: Dialogue graph (<c>dialogue.guide_intro</c>).</summary>
        public const string Dialogue = "dialogue.";

        /// <summary><c>shop.</c>: Shop (<c>shop.meadow_goods</c>), T-603.</summary>
        public const string Shop = "shop.";

        /// <summary><c>outfit.</c>: Outfit (<c>outfit.rain_cloak</c>), cosmetic only, T-708.</summary>
        public const string Outfit = "outfit.";

        /// <summary><c>schedule.</c>: Schedule (<c>schedule.night_shift</c>): when something is on, by the server's calendar, T-1014.</summary>
        public const string Schedule = "schedule.";

        /// <summary><c>event.</c>: Live event (<c>event.night_differential</c>): bonuses and announcements while a schedule is active, T-1015.</summary>
        public const string Event = "event.";

        /// <summary><c>track.</c>: Daily track (<c>track.dtr</c>): daily quests worth points, milestones with rewards and catch-up vouchers, T-1016.</summary>
        public const string Track = "track.";

        /// <summary><c>risk_mode.</c>: Risk mode (<c>risk_mode.overtime</c>): a toggle a player switches on for bonuses, a growing status and a pouch that is lost on death, T-1023.</summary>
        public const string RiskMode = "risk_mode.";

        /// <summary><c>war.</c>: Guild war (<c>war.hostile_takeover</c>): a scheduled match between two guilds on a map whose rule makes the teams hostile, T-1026.</summary>
        public const string War = "war.";

        /// <summary><c>premium.</c>: Premium catalogue entry (<c>premium.rain_cloak</c>): what the premium currency buys, an allow-list checked at load (ADR-008 R15), T-1053.</summary>
        public const string Premium = "premium.";

        /// <summary><c>map.</c>: Map (<c>map.starter_town</c>).</summary>
        public const string Map = "map.";

        /// <summary><c>drop.</c>: Drop table (<c>drop.slime</c>).</summary>
        public const string Drop = "drop.";

        /// <summary><c>exp.</c>: EXP table (<c>exp.base</c>).</summary>
        public const string Exp = "exp.";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Job,
            Skill,
            Item,
            Monster,
            Status,
            Quest,
            Npc,
            Dialogue,
            Shop,
            Outfit,
            Schedule,
            Event,
            Track,
            RiskMode,
            War,
            Premium,
            Map,
            Drop,
            Exp);

        /// <summary>Regex for the part after the prefix: lowercase <c>a-z0-9_</c>.</summary>
        public const string LocalPartPattern = "[a-z0-9_]+";
    }
}
