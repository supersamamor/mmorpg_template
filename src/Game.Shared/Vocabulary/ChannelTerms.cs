namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// Why the server refused a channel intent (T-1025). In <c>ChannelRefused</c> and on the wire as <c>rejected</c> (<c>intent</c> <c>channel_switch</c> or
    /// <c>channel_list</c>). VOCABULARY.md: "Channel reasons".
    /// </summary>
    public static class ChannelReasons
    {
        /// <summary><c>not_channeled</c>: the map the character stands on has no channels.</summary>
        public const string NotChanneled = "not_channeled";

        /// <summary><c>unknown_channel</c>: no open channel of this map has that number.</summary>
        public const string UnknownChannel = "unknown_channel";

        /// <summary><c>same_channel</c>: the character is on that channel already.</summary>
        public const string SameChannel = "same_channel";

        /// <summary><c>channel_full</c>: the channel holds as many characters as the map allows one to hold.</summary>
        public const string ChannelFull = "channel_full";

        /// <summary><c>dead</c>: a dead character does not switch; it respawns first.</summary>
        public const string Dead = "dead";

        /// <summary><c>in_combat</c>: the character is in combat.</summary>
        public const string InCombat = "in_combat";

        /// <summary><c>trading</c>: a trade is open.</summary>
        public const string Trading = "trading";

        /// <summary><c>stall_open</c>: the character's vending stall is open: a stall belongs to its channel.</summary>
        public const string StallOpen = "stall_open";

        /// <summary><c>on_cooldown</c>: the last switch was too recent.</summary>
        public const string OnCooldown = "on_cooldown";

        /// <summary><c>rate_limited</c>: too many channel messages in a short time.</summary>
        public const string RateLimited = "rate_limited";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(NotChanneled, UnknownChannel, SameChannel, ChannelFull, Dead, InCombat, Trading, StallOpen, OnCooldown, RateLimited);
    }
}
