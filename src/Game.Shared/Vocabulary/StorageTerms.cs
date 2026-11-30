namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// Why a personal storage move (<c>storage_deposit</c>, <c>storage_withdraw</c>) was refused (T-818), as the <c>rejected</c> message's reason. VOCABULARY.md: "Storage reasons". The bag's
    /// side is <c>GuildStorageRules</c>' (T-905), so its terms are the same words as "Guild reasons": one rule, one word.
    /// </summary>
    public static class StorageReasons
    {
        /// <summary><c>service_required</c>: no storage service is open (talk to a storage NPC first), or the move came before the open did.</summary>
        public const string ServiceRequired = ItemReasons.ServiceRequired;

        /// <summary><c>out_of_range</c>: the storage NPC is farther than <c>dialogue.talk_range</c> (or gone).</summary>
        public const string OutOfRange = ItemReasons.OutOfRange;

        /// <summary><c>item_gone</c>: the entry is not there (any more), or not in that quantity, or not that much currency: in the bag for a deposit, in the storage for a withdrawal.</summary>
        public const string ItemGone = GuildReasons.ItemGone;

        /// <summary><c>item_equipped</c>: a worn item cannot be stored.</summary>
        public const string ItemEquipped = GuildReasons.ItemEquipped;

        /// <summary><c>not_tradeable</c>: content marks the item not tradeable (<c>tradeable: false</c>); it is bound to its character and cannot be stored.</summary>
        public const string NotTradeable = GuildReasons.NotTradeable;

        /// <summary><c>storage_full</c>: the storage holds <c>storage.max_entries</c> entries, or would hold more than <c>storage.max_currency</c>.</summary>
        public const string StorageFull = GuildReasons.StorageFull;

        /// <summary><c>inventory_full</c>: the bag has <c>inventory.max_entries</c> entries.</summary>
        public const string InventoryFull = GuildReasons.InventoryFull;

        /// <summary><c>too_heavy</c>: the withdrawal would take the character over its weight limit.</summary>
        public const string TooHeavy = GuildReasons.TooHeavy;

        /// <summary><c>currency_full</c>: the bag would hold more currency than a bag holds.</summary>
        public const string CurrencyFull = GuildReasons.CurrencyFull;

        /// <summary><c>rate_limited</c>: too many storage intents in a short time.</summary>
        public const string RateLimited = GuildReasons.RateLimited;

        /// <summary><c>unavailable</c>: the database or the tick did not answer in time, or the character has no stored account (a dev login); nothing moved.</summary>
        public const string Unavailable = GuildReasons.Unavailable;

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(ServiceRequired, OutOfRange, ItemGone, ItemEquipped, NotTradeable, StorageFull, InventoryFull, TooHeavy, CurrencyFull,
            RateLimited, Unavailable);
    }
}
