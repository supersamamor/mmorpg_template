namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// What a trigger listens to (T-1006): the <c>on</c> of a <see cref="Game.Shared.Definitions.TriggerDef"/>. Each term is fed from one event on
    /// the bus by the trigger system; the owner is the entity that has the trigger (a learned passive skill's player, a status's bearer).
    /// VOCABULARY.md: "Trigger events".
    /// </summary>
    public static class TriggerEvents
    {
        /// <summary><c>hit</c>: the owner's attack or skill damage landed (<c>DamageDealt</c> with result <c>hit</c> or <c>crit</c> and an amount above 0).</summary>
        public const string Hit = "hit";

        /// <summary><c>crit</c>: the owner's attack or skill damage landed as a critical hit.</summary>
        public const string Crit = "crit";

        /// <summary><c>kill</c>: the owner took an entity's last HP (<c>EntityDied</c> with the owner as killer).</summary>
        public const string Kill = "kill";

        /// <summary><c>skill_used</c>: an active skill of the owner resolved (<c>SkillUsed</c>).</summary>
        public const string SkillUsed = "skill_used";

        /// <summary><c>status_tick</c>: status damage credited to the owner took HP (<c>DamageDealt</c> with result <c>status</c>): a tick of a status it applied.</summary>
        public const string StatusTick = "status_tick";

        /// <summary><c>damaged</c>: the owner lost HP to anything (<c>DamageDealt</c> on the owner with an amount above 0).</summary>
        public const string Damaged = "damaged";

        /// <summary><c>interrupted_other</c>: the owner's <c>interrupt</c> ended somebody's cast (<c>SkillInterrupted</c>).</summary>
        public const string InterruptedOther = "interrupted_other";

        /// <summary><c>weakness_hit</c>: the owner's attack or skill damage landed with an element multiplier above 1.</summary>
        public const string WeaknessHit = "weakness_hit";

        /// <summary><c>boss_phase</c>: a boss on the owner's map instance changed phase. Reserved: nothing raises it yet.</summary>
        public const string BossPhase = "boss_phase";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Hit,
            Crit,
            Kill,
            SkillUsed,
            StatusTick,
            Damaged,
            InterruptedOther,
            WeaknessHit,
            BossPhase);
    }

    /// <summary>
    /// Whom a trigger's effects run on (T-1006): the <c>target</c> of a <see cref="Game.Shared.Definitions.TriggerDef"/>. The owner is always the
    /// caster. VOCABULARY.md: "Trigger targets".
    /// </summary>
    public static class TriggerTargets
    {
        /// <summary><c>self</c>: the owner.</summary>
        public const string Self = "self";

        /// <summary><c>other</c>: the event's other party (the entity hit or killed, the attacker for <c>damaged</c>, the interrupted caster).</summary>
        public const string Other = "other";

        /// <summary><c>party</c>: the owner, then the living members of its party on the same map instance within <c>triggers.party_range</c> cells.</summary>
        public const string Party = "party";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Self,
            Other,
            Party);
    }
}
