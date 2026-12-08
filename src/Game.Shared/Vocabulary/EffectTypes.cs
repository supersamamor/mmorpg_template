namespace Game.Shared.Vocabulary
{
    /// <summary>Effect types (v1): the <c>type</c> discriminator of <see cref="Game.Shared.Definitions.EffectDef"/>. VOCABULARY.md: "Effect types (v1)".</summary>
    public static class EffectTypes
    {
        /// <summary><c>damage</c>: Physical/magic damage via formula + element.</summary>
        public const string Damage = "damage";

        /// <summary><c>heal</c>: Restore HP.</summary>
        public const string Heal = "heal";

        /// <summary><c>restore_sp</c>: Restore SP.</summary>
        public const string RestoreSp = "restore_sp";

        /// <summary><c>apply_status</c>: Apply a <c>status.*</c> with chance/duration.</summary>
        public const string ApplyStatus = "apply_status";

        /// <summary><c>remove_status</c>: Cleanse statuses by id or tag.</summary>
        public const string RemoveStatus = "remove_status";

        /// <summary><c>modify_stat</c>: Temporary stat modifier (used by statuses).</summary>
        public const string ModifyStat = "modify_stat";

        /// <summary><c>knockback</c>: Push target N cells.</summary>
        public const string Knockback = "knockback";

        /// <summary><c>teleport</c>: Move caster (random/save point/map).</summary>
        public const string Teleport = "teleport";

        /// <summary><c>summon</c>: Spawn a monster.</summary>
        public const string Summon = "summon";

        /// <summary><c>area</c>: Wrap child effects over an AoE shape.</summary>
        public const string Area = "area";

        /// <summary><c>reset_stats</c>: Every allocated stat back to its start value, refunding the points spent (T-503).</summary>
        public const string ResetStats = "reset_stats";

        /// <summary><c>reset_skills</c>: Every learned skill back to 0, refunding the skill points spent (T-503).</summary>
        public const string ResetSkills = "reset_skills";

        /// <summary><c>interrupt</c>: End the target's running cast (T-1003).</summary>
        public const string Interrupt = "interrupt";

        /// <summary><c>taunt</c>: Make the target monster fight the caster for a time (T-1004).</summary>
        public const string Taunt = "taunt";

        /// <summary><c>pull</c>: Pull target N cells toward the caster (T-1005).</summary>
        public const string Pull = "pull";

        /// <summary><c>reduce_cooldown</c>: Shorten the target's running skill cooldowns (T-1006).</summary>
        public const string ReduceCooldown = "reduce_cooldown";

        /// <summary><c>zone</c>: Leave a timed area on the ground that acts on those who enter, stand in it or are there when it ends (T-1008).</summary>
        public const string Zone = "zone";

        /// <summary><c>chain</c>: Run child effects on the target, then jump to the nearest entities not yet hit (T-1008).</summary>
        public const string Chain = "chain";

        /// <summary><c>random</c>: Run the child effects of one choice, picked by weight (T-1008).</summary>
        public const string Random = "random";

        /// <summary><c>revive</c>: Bring a dead player back to life where it lies, with a share of its max HP (T-1019).</summary>
        public const string Revive = "revive";

        /// <summary><c>open_service</c>: Open a service for the caster without an NPC (T-1022; <c>service: refine</c>).</summary>
        public const string OpenService = "open_service";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Damage,
            Heal,
            RestoreSp,
            ApplyStatus,
            RemoveStatus,
            ModifyStat,
            Knockback,
            Teleport,
            Summon,
            Area,
            ResetStats,
            ResetSkills,
            Interrupt,
            Taunt,
            Pull,
            ReduceCooldown,
            Zone,
            Chain,
            Random,
            Revive,
            OpenService);
    }
}
