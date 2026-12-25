namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// Currency ids. The display names (balance.yaml <c>currency_name</c>, default "crowns"; <c>premium_currency_name</c>, T-1053) are data; the engine ids are fixed. VOCABULARY.md: "Currency".
    /// </summary>
    public static class Currencies
    {
        /// <summary><c>currency</c>: Engine id of the single currency.</summary>
        public const string Currency = "currency";

        /// <summary>
        /// <c>premium_currency</c> (T-1053, ADR-008 R9-R11): the account's premium currency. Not the bag's <see cref="Currency"/>: it belongs to the account on every world, has no item form,
        /// never enters a trade, stall, drop, storage or any message that moves <see cref="Currency"/>, and never converts to or from it. No reward type, shop or formula names it.
        /// </summary>
        public const string PremiumCurrency = "premium_currency";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            Currency,
            PremiumCurrency);
    }
}
