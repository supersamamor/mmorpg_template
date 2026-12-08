namespace Game.Shared.Vocabulary
{
    /// <summary>Why the server refused a duo intent (T-1019, VOCABULARY.md "Duo reasons"): the <c>reason</c> of a <c>duo_refused</c>.</summary>
    public static class DuoReasons
    {
        /// <summary><c>not_online</c>: nobody of that name plays now; also what an ask answers when either of the two blocks the other (a block does not show).</summary>
        public const string NotOnline = "not_online";

        /// <summary><c>invalid_target</c>: an ask of oneself.</summary>
        public const string InvalidTarget = "invalid_target";

        /// <summary><c>already_bonded</c>: this character, or the one asked, has a duo bond already.</summary>
        public const string AlreadyBonded = "already_bonded";

        /// <summary><c>ask_pending</c>: the one asked has an ask it has not answered yet, or this character's own ask still waits.</summary>
        public const string AskPending = "ask_pending";

        /// <summary><c>no_ask</c>: there is no ask to answer: none came, it expired, or its asker is gone.</summary>
        public const string NoAsk = "no_ask";

        /// <summary><c>cooldown</c>: a bond of this character, or of the one asked, was broken too recently; for one's own, <c>retry_after</c> says when the next may be made.</summary>
        public const string Cooldown = "cooldown";

        /// <summary><c>not_bonded</c>: this character has no duo bond.</summary>
        public const string NotBonded = "not_bonded";

        /// <summary><c>invalid_card</c>: a profile card names an option the content does not have, a tag twice, or more tags than <c>duo.max_tags</c>.</summary>
        public const string InvalidCard = "invalid_card";

        /// <summary><c>locked</c>: the bond's level has not unlocked this yet (or the content has none).</summary>
        public const string Locked = "locked";

        /// <summary><c>partner_away</c>: the partner does not play now.</summary>
        public const string PartnerAway = "partner_away";

        /// <summary><c>too_far</c>: the partner is on another map, or farther away than this needs.</summary>
        public const string TooFar = "too_far";

        /// <summary><c>dead</c>: this character is dead (or, for the check-in, the partner is).</summary>
        public const string Dead = "dead";

        /// <summary><c>not_dead</c>: the partner is alive: there is nobody to revive.</summary>
        public const string NotDead = "not_dead";

        /// <summary><c>in_combat</c>: this character dealt or took damage too recently to teleport.</summary>
        public const string InCombat = "in_combat";

        /// <summary><c>unreached_map</c>: the partner is on a map this character has never been on.</summary>
        public const string UnreachedMap = "unreached_map";

        /// <summary><c>instance</c> (T-1020): the partner is inside a private instance; nobody teleports into one.</summary>
        public const string Instance = "instance";

        /// <summary><c>already_there</c>: the partner stands on this character's cell.</summary>
        public const string AlreadyThere = "already_there";

        /// <summary><c>on_cooldown</c>: the teleport or the revive was used too recently; <c>retry_after</c> says when the next may be.</summary>
        public const string OnCooldown = "on_cooldown";

        /// <summary><c>rate_limited</c>: too many duo messages in a short time; <c>retry_after</c> says when the next may go.</summary>
        public const string RateLimited = "rate_limited";

        /// <summary><c>unavailable</c>: the database did not answer, or this character is not a stored one on a server with a database.</summary>
        public const string Unavailable = "unavailable";

        /// <summary>Every reason, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(NotOnline, InvalidTarget, AlreadyBonded, AskPending, NoAsk, Cooldown, NotBonded, InvalidCard, Locked, PartnerAway,
            TooFar, Dead, NotDead, InCombat, UnreachedMap, Instance, AlreadyThere, OnCooldown, RateLimited, Unavailable);
    }

    /// <summary>What a <c>duo_notice</c> tells (T-1019, VOCABULARY.md "Duo notices"): news the <c>duo</c> message alone does not carry.</summary>
    public static class DuoNotices
    {
        /// <summary><c>ask_sent</c>: the ask went out (to the asker).</summary>
        public const string AskSent = "ask_sent";

        /// <summary><c>declined</c>: the one asked said no (to the asker).</summary>
        public const string Declined = "declined";

        /// <summary><c>expired</c>: nobody answered in time (to both).</summary>
        public const string Expired = "expired";

        /// <summary><c>bonded</c>: the two are a duo now (to both).</summary>
        public const string Bonded = "bonded";

        /// <summary><c>broken</c>: the bond was broken (to both; the name is the other one's).</summary>
        public const string Broken = "broken";

        /// <summary><c>checked_in</c>: the two checked in together, the first time today (to both).</summary>
        public const string CheckedIn = "checked_in";

        /// <summary><c>level_up</c>: the bond reached a level (to both; the name is the level's).</summary>
        public const string LevelUp = "level_up";

        /// <summary><c>card_saved</c>: the profile card was stored (to its owner).</summary>
        public const string CardSaved = "card_saved";

        /// <summary>Every notice, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(AskSent, Declined, Expired, Bonded, Broken, CheckedIn, LevelUp, CardSaved);
    }

    /// <summary>What a bond's level can unlock (T-1019, VOCABULARY.md "Duo unlocks"): the <c>kind</c> of an entry of the <c>duo</c> message's <c>unlocks</c>.</summary>
    public static class DuoUnlocks
    {
        /// <summary><c>exp_status</c>: the shared-EXP status, held while the two are near each other (<c>duo.exp_status</c>).</summary>
        public const string ExpStatus = "exp_status";

        /// <summary><c>teleport</c>: the teleport to the partner (<c>duo.teleport</c>).</summary>
        public const string Teleport = "teleport";

        /// <summary><c>revive</c>: the revive of the partner (<c>duo.revive</c>).</summary>
        public const string Revive = "revive";

        /// <summary>Every unlock, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(ExpStatus, Teleport, Revive);
    }

    /// <summary>The prefixes of a profile card's option ids (T-1019, VOCABULARY.md "Duo card option namespaces"): options of <c>balance.yaml</c> <c>duo</c>, not registry definitions.</summary>
    public static class DuoOptionPrefixes
    {
        /// <summary><c>playstyle.</c>: how its owner plays (<c>playstyle.chill</c>).</summary>
        public const string Playstyle = "playstyle.";

        /// <summary><c>shift.</c>: when its owner plays (<c>shift.night</c>).</summary>
        public const string Shift = "shift.";

        /// <summary><c>voice.</c>: voice chat (<c>voice.sometimes</c>).</summary>
        public const string Voice = "voice.";

        /// <summary><c>dept.</c>: a department tag (<c>dept.finance</c>).</summary>
        public const string Tag = "dept.";

        /// <summary>Every prefix, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Playstyle, Shift, Voice, Tag);
    }
}
