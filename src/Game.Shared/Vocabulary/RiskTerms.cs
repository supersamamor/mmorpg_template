namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// Why the server refused a risk mode toggle (T-1023). In <c>RiskModeRefused</c> and on the wire as <c>rejected</c> (<c>intent</c> <c>risk_toggle</c>).
    /// VOCABULARY.md: "Risk reasons".
    /// </summary>
    public static class RiskReasons
    {
        /// <summary><c>unknown_mode</c>: no risk mode with this id.</summary>
        public const string UnknownMode = "unknown_mode";

        /// <summary><c>already_on</c>: a mode is on already (one at a time).</summary>
        public const string AlreadyOn = "already_on";

        /// <summary><c>not_on</c>: the mode to switch off is not on.</summary>
        public const string NotOn = "not_on";

        /// <summary><c>safe_zone</c>: a mode cannot be switched on inside a safe zone.</summary>
        public const string SafeZone = "safe_zone";

        /// <summary><c>in_combat</c>: a mode cannot be switched off while the character is in combat.</summary>
        public const string InCombat = "in_combat";

        /// <summary><c>on_cooldown</c>: the last switch was too recent.</summary>
        public const string OnCooldown = "on_cooldown";

        /// <summary><c>not_here</c> (T-1026): a mode cannot be switched on on a map where teams fight (<c>hostility: teams</c>): a death there costs nothing.</summary>
        public const string NotHere = "not_here";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(UnknownMode, AlreadyOn, NotOn, SafeZone, InCombat, OnCooldown, NotHere);
    }

    /// <summary>What a <c>risk</c> message is about (T-1023): its <c>notice</c>, or none for a plain statement of the state. VOCABULARY.md: "Risk notices".</summary>
    public static class RiskNotices
    {
        /// <summary><c>on</c>: the mode was switched on.</summary>
        public const string On = "on";

        /// <summary><c>off</c>: the mode was switched off; the pouch stays at risk until it is banked.</summary>
        public const string Off = "off";

        /// <summary><c>ended</c>: the mode is no longer in the content, so it went off.</summary>
        public const string Ended = "ended";

        /// <summary><c>pouched</c>: a pick-up went to the pouch.</summary>
        public const string Pouched = "pouched";

        /// <summary><c>banked</c>: the whole pouch was moved to the bag in a safe zone.</summary>
        public const string Banked = "banked";

        /// <summary><c>bank_refused</c>: some of the pouch did not fit the bag and stays in the pouch; <c>reason</c> says why (<c>inventory_full</c> or <c>too_heavy</c>).</summary>
        public const string BankRefused = "bank_refused";

        /// <summary><c>lost</c>: the character died: the pouch was destroyed and the mode went off.</summary>
        public const string Lost = "lost";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(On, Off, Ended, Pouched, Banked, BankRefused, Lost);
    }
}
