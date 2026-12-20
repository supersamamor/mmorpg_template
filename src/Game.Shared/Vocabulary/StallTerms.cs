namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// Why the server refused a vending stall intent (T-1024). In <c>StallRefused</c> and on the wire as <c>rejected</c> (<c>intent</c> <c>stall_open</c>,
    /// <c>stall_close</c>, <c>stall_view</c> or <c>stall_buy</c>). VOCABULARY.md: "Stall reasons".
    /// </summary>
    public static class StallReasons
    {
        /// <summary><c>service_required</c>: <c>stall_open</c> without the <c>vending</c> service open (the skill opens it).</summary>
        public const string ServiceRequired = "service_required";

        /// <summary><c>not_in_stall_zone</c>: the seller does not stand in a <c>stall</c> zone of its map.</summary>
        public const string NotInStallZone = "not_in_stall_zone";

        /// <summary><c>cell_taken</c>: another stall stands on the seller's cell: one stall a cell.</summary>
        public const string CellTaken = "cell_taken";

        /// <summary><c>level_too_low</c>: the seller's base level is below <c>vending.min_base_level</c>.</summary>
        public const string LevelTooLow = "level_too_low";

        /// <summary><c>already_open</c>: the character has a stall open (it opens no second one, and buys nothing while it sells).</summary>
        public const string AlreadyOpen = "already_open";

        /// <summary><c>not_open</c>: <c>stall_close</c> without an open stall.</summary>
        public const string NotOpen = "not_open";

        /// <summary><c>in_combat</c>: the seller dealt or took damage within <c>regen.out_of_combat_delay_ms</c>.</summary>
        public const string InCombat = "in_combat";

        /// <summary><c>risk_on</c>: a risk mode is on (T-1023): a stall is not opened while something is at risk.</summary>
        public const string RiskOn = "risk_on";

        /// <summary><c>dead</c>: the character is dead.</summary>
        public const string Dead = "dead";

        /// <summary><c>invalid_sign</c>: the sign is not a "Stall signs" term.</summary>
        public const string InvalidSign = "invalid_sign";

        /// <summary><c>no_listings</c>: nothing was listed.</summary>
        public const string NoListings = "no_listings";

        /// <summary><c>too_many_listings</c>: more than <c>vending.max_listings</c>.</summary>
        public const string TooManyListings = "too_many_listings";

        /// <summary><c>duplicate_item</c>: the same bag entry is listed twice.</summary>
        public const string DuplicateItem = "duplicate_item";

        /// <summary><c>invalid_quantity</c>: below 1 or above what the entry (or the listing) holds.</summary>
        public const string InvalidQuantity = "invalid_quantity";

        /// <summary><c>invalid_price</c>: a unit price below 1 or above <c>vending.max_unit_price</c>.</summary>
        public const string InvalidPrice = "invalid_price";

        /// <summary><c>stall_value_limit</c>: the listings together are worth more than <c>vending.max_stall_value</c>.</summary>
        public const string StallValueLimit = "stall_value_limit";

        /// <summary><c>item_gone</c>: the entry is not carried (to list), or the listing is gone or holds fewer units than asked for (to buy).</summary>
        public const string ItemGone = "item_gone";

        /// <summary><c>item_equipped</c>: a worn entry cannot be listed.</summary>
        public const string ItemEquipped = "item_equipped";

        /// <summary><c>not_tradeable</c>: the item is bound (<c>tradeable: false</c>) or a quest item: never listed.</summary>
        public const string NotTradeable = "not_tradeable";

        /// <summary><c>cannot_afford</c>: the seller cannot pay <c>vending.open_fee</c>, or the buyer the price.</summary>
        public const string CannotAfford = "cannot_afford";

        /// <summary><c>stall_closed</c>: the target has no open stall here (closed, sold out, left, never had one).</summary>
        public const string StallClosed = "stall_closed";

        /// <summary><c>stale</c>: the stall was opened again since the buyer saw it: the listings are sent again and nothing is bought.</summary>
        public const string Stale = "stale";

        /// <summary><c>too_far</c>: the buyer is farther than <c>vending.range</c> from the stall.</summary>
        public const string TooFar = "too_far";

        /// <summary><c>own_stall</c>: a character buys nothing from its own stall.</summary>
        public const string OwnStall = "own_stall";

        /// <summary><c>blocked</c>: the seller's account blocks the buyer, or the buyer's the seller (T-901's blocks, both ways).</summary>
        public const string Blocked = "blocked";

        /// <summary><c>cannot_trade</c>: one is a saved character and the other a development login: nothing moves between them (as in a trade).</summary>
        public const string CannotTrade = "cannot_trade";

        /// <summary><c>inventory_full</c>: the buyer's bag has no free entry.</summary>
        public const string InventoryFull = "inventory_full";

        /// <summary><c>too_heavy</c>: the purchase would pass the buyer's weight limit.</summary>
        public const string TooHeavy = "too_heavy";

        /// <summary><c>currency_full</c>: the seller's held proceeds could not take the payment.</summary>
        public const string CurrencyFull = "currency_full";

        /// <summary><c>rate_limited</c>: too many stall intents from this account in a short time.</summary>
        public const string RateLimited = "rate_limited";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(ServiceRequired, NotInStallZone, CellTaken, LevelTooLow, AlreadyOpen, NotOpen, InCombat, RiskOn, Dead, InvalidSign,
            NoListings, TooManyListings, DuplicateItem, InvalidQuantity, InvalidPrice, StallValueLimit, ItemGone, ItemEquipped, NotTradeable, CannotAfford, StallClosed, Stale, TooFar,
            OwnStall, Blocked, CannotTrade, InventoryFull, TooHeavy, CurrencyFull, RateLimited);
    }

    /// <summary>Why a vending stall closed (T-1024): the <c>reason</c> of a <c>stall</c> message whose notice is <c>closed</c>, and in <c>StallClosed</c>. VOCABULARY.md: "Stall ends".</summary>
    public static class StallEnds
    {
        /// <summary><c>closed</c>: its owner closed it.</summary>
        public const string Closed = "closed";

        /// <summary><c>sold_out</c>: its last listing was sold.</summary>
        public const string SoldOut = "sold_out";

        /// <summary><c>expired</c>: its owner was away for <c>vending.offline_limit_seconds</c>.</summary>
        public const string Expired = "expired";

        /// <summary><c>left</c>: its owner left the map or the world: what the instance says when the character is gone from it.</summary>
        public const string Left = "left";

        /// <summary><c>dead</c>: its owner died.</summary>
        public const string Dead = "dead";

        /// <summary><c>zone</c>: its owner no longer stands in a stall zone (the map changed under it).</summary>
        public const string Zone = "zone";

        /// <summary>
        /// <c>restart</c>: what the owner is told at its next login when its character left the world with the stall open: the server stopped or crashed, staff ended
        /// its game, another character of the account plays, or the account's sessions ended.
        /// </summary>
        public const string Restart = "restart";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Closed, SoldOut, Expired, Left, Dead, Zone, Restart);
    }

    /// <summary>What a <c>stall</c> message is about (T-1024): its <c>notice</c>, or none for a plain statement of the state. VOCABULARY.md: "Stall notices".</summary>
    public static class StallNotices
    {
        /// <summary><c>opened</c>: the stall opened; <c>amount</c> is the fee that was paid.</summary>
        public const string Opened = "opened";

        /// <summary><c>sold</c>: a buyer bought from it; <c>amount</c> is what was added to the proceeds (the price less the tax).</summary>
        public const string Sold = "sold";

        /// <summary><c>closed</c>: the stall closed; <c>reason</c> is a "Stall ends" term.</summary>
        public const string Closed = "closed";

        /// <summary><c>collected</c>: held proceeds went into the bag; <c>amount</c> says how much.</summary>
        public const string Collected = "collected";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Opened, Sold, Closed, Collected);
    }

    /// <summary>
    /// What a vending stall's sign says (T-1024): a closed list, chosen by the seller and shown over the stall. There is no free text on a stall. VOCABULARY.md: "Stall signs".
    /// </summary>
    public static class StallSigns
    {
        /// <summary><c>general</c>: a bit of everything (the default).</summary>
        public const string General = "general";

        /// <summary><c>gear</c>: equipment.</summary>
        public const string Gear = "gear";

        /// <summary><c>supplies</c>: consumables.</summary>
        public const string Supplies = "supplies";

        /// <summary><c>materials</c>: materials and loot.</summary>
        public const string Materials = "materials";

        /// <summary><c>cards</c>: cards.</summary>
        public const string Cards = "cards";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(General, Gear, Supplies, Materials, Cards);
    }
}
