namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// What a premium ledger row does to the account's premium currency (T-1053, ADR-008 R13). Rows are only ever added: a correction is a new row. VOCABULARY.md: "Premium ledger kinds".
    /// </summary>
    public static class PremiumLedgerKinds
    {
        /// <summary><c>grant</c>: currency added (a store order, an ad reward, a pass reward, staff).</summary>
        public const string Grant = "grant";

        /// <summary><c>spend</c>: currency the player spent on a catalogue entry, in the transaction that delivered it.</summary>
        public const string Spend = "spend";

        /// <summary><c>revoke</c>: currency taken back (a refund or chargeback by its order id, or staff), never below zero.</summary>
        public const string Revoke = "revoke";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Grant, Spend, Revoke);
    }

    /// <summary>
    /// Why a premium ledger row was written (T-1053, ADR-008 R13), with the id that makes it unique: the same reason and id twice is one change, the second answered with the first.
    /// VOCABULARY.md: "Premium ledger reasons".
    /// </summary>
    public static class PremiumReasons
    {
        /// <summary><c>store_order</c>: a grant paid for at a store (T-1054); its id is the store's order id. The only <b>paid</b> reason.</summary>
        public const string StoreOrder = "store_order";

        /// <summary><c>ad_reward</c>: a grant for a watched ad (T-1059); its id is the ad network's callback id. Earned.</summary>
        public const string AdReward = "ad_reward";

        /// <summary><c>pass_reward</c>: a grant from the season pass (T-1056); its id names the season, lane and level. Earned.</summary>
        public const string PassReward = "pass_reward";

        /// <summary><c>staff_grant</c>: a grant by staff with a written reason (support); its id is the admin request id. Earned.</summary>
        public const string StaffGrant = "staff_grant";

        /// <summary><c>staff_revoke</c>: a revoke by staff with a written reason; its id is the admin request id.</summary>
        public const string StaffRevoke = "staff_revoke";

        /// <summary><c>refund</c>: a revoke of a store order that was refunded or charged back; its id is the order id. Down to zero; what was already spent is the row's shortfall.</summary>
        public const string Refund = "refund";

        /// <summary><c>purchase</c>: a spend on a premium catalogue entry; its id is the client's request id, unique per account.</summary>
        public const string Purchase = "purchase";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(StoreOrder, AdReward, PassReward, StaffGrant, StaffRevoke, Refund, Purchase);

        /// <summary>The reasons of grants.</summary>
        public static readonly VocabularySet Grants = new VocabularySet(StoreOrder, AdReward, PassReward, StaffGrant);

        /// <summary>The reasons of revokes.</summary>
        public static readonly VocabularySet Revokes = new VocabularySet(StaffRevoke, Refund);

        /// <summary>The "Premium ledger kinds" term of <paramref name="reason"/>, or null for a word that is not a reason.</summary>
        public static string? KindOf(string reason) =>
            Grants.Contains(reason) ? PremiumLedgerKinds.Grant : Revokes.Contains(reason) ? PremiumLedgerKinds.Revoke : reason == Purchase ? PremiumLedgerKinds.Spend : null;

        /// <summary>True when a grant for <paramref name="reason"/> is <b>paid</b> (real money); every other grant is earned (ADR-008 R11).</summary>
        public static bool IsPaid(string reason) => reason == StoreOrder;
    }

    /// <summary>What came of a premium currency change (T-1053). VOCABULARY.md: "Premium outcomes".</summary>
    public static class PremiumOutcomes
    {
        /// <summary><c>done</c>: the change was made and its ledger row written.</summary>
        public const string Done = "done";

        /// <summary><c>repeated</c>: the reason and id were seen before: the answer is the first change's row, and nothing changed now (ADR-008 R13: an order never pays twice).</summary>
        public const string Repeated = "repeated";

        /// <summary><c>refused</c>: nothing changed; the refusal is a "Premium refusals" term.</summary>
        public const string Refused = "refused";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Done, Repeated, Refused);
    }

    /// <summary>Why a premium currency change was refused (T-1053): nothing changed and nothing was written. VOCABULARY.md: "Premium refusals".</summary>
    public static class PremiumRefusals
    {
        /// <summary><c>invalid_amount</c>: the amount is not 1 to the most one change may move.</summary>
        public const string InvalidAmount = "invalid_amount";

        /// <summary><c>invalid_id</c>: the order, callback or request id is empty or too long, or the reason is not one of the change's.</summary>
        public const string InvalidId = "invalid_id";

        /// <summary><c>id_conflict</c>: the id was used before for another account or another amount: the first change stands, this one is not made.</summary>
        public const string IdConflict = "id_conflict";

        /// <summary><c>not_enough</c>: the balance is less than the spend (or a staff revoke); the balance never goes below zero.</summary>
        public const string NotEnough = "not_enough";

        /// <summary><c>balance_full</c>: the grant would take the balance over the most an account holds.</summary>
        public const string BalanceFull = "balance_full";

        /// <summary><c>unknown_order</c>: a refund names an order id that granted nothing.</summary>
        public const string UnknownOrder = "unknown_order";

        /// <summary><c>not_delivered</c>: what a spend bought could not be delivered: the spend was rolled back with it.</summary>
        public const string NotDelivered = "not_delivered";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(InvalidAmount, InvalidId, IdConflict, NotEnough, BalanceFull, UnknownOrder, NotDelivered);
    }

    /// <summary>
    /// What a premium catalogue entry may grant (T-1053, ADR-008 R15): an allow-list. Anything else is a load error; so is an item that fails R15's item rules. The account unlocks (R4) and
    /// the pass entitlement (R2) join when T-1058 and T-1056 build them. VOCABULARY.md: "Premium grant kinds".
    /// </summary>
    public static class PremiumGrantKinds
    {
        /// <summary><c>outfit</c>: an outfit (<c>outfit_id</c>), looks only (R1).</summary>
        public const string Outfit = "outfit";

        /// <summary><c>premium_currency</c>: premium currency (<c>amount</c>), e.g. a bundle's bonus.</summary>
        public const string PremiumCurrency = Currencies.PremiumCurrency;

        /// <summary>
        /// <c>item</c>: an item (<c>item_id</c>, <c>count</c>) only if it has no item modifiers or effects, no equipment or card block, no card slots or refining, a sell price of 0,
        /// <c>tradeable: false</c>, and no other source in the content (drop tables, quests and requisitions, shops, rewards, dialogue). R7 and R10 still apply: ADR-008 sells no item today.
        /// </summary>
        public const string Item = "item";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Outfit, PremiumCurrency, Item);
    }
}
