namespace Game.Shared.Vocabulary
{
    /// <summary>
    /// Services an <c>open_service</c> dialogue action can open (an NPC's), and the client opens a panel for; those in <see cref="BySkill"/> can also be opened
    /// by a skill's <c>open_service</c> effect (T-1022). VOCABULARY.md: "Service ids".
    /// </summary>
    public static class ServiceIds
    {
        /// <summary><c>refine</c>: refining equipment. While it is open, the <c>refine</c> intent works (when <c>dialogue.refine_needs_service</c> is on).</summary>
        public const string Refine = "refine";

        /// <summary><c>shop</c> (T-603): buying and selling. The <c>open_service</c> action names the shop (<c>shop_id</c>); while it is open the <c>shop_buy</c> and <c>shop_sell</c> intents work.</summary>
        public const string Shop = "shop";

        /// <summary>
        /// <c>storage</c> (T-818): the account's personal storage. While it is open (and its NPC within <c>dialogue.talk_range</c>) the <c>storage_deposit</c> and
        /// <c>storage_withdraw</c> intents work; opening it costs <c>storage.open_fee</c>.
        /// </summary>
        public const string Storage = "storage";

        /// <summary>
        /// <c>vending</c> (T-1024): setting up a vending stall. While it is open the <c>stall_open</c> intent works, in a <c>stall</c> zone; the stall itself then stands
        /// on its own, whatever becomes of the service.
        /// </summary>
        public const string Vending = "vending";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(Refine, Shop, Storage, Vending);

        /// <summary>
        /// The services a skill's <c>open_service</c> effect can open (T-1022): those that need no NPC to stand beside. A shop sells an NPC's stock and the
        /// storage is a place with a fee, so only <c>refine</c> and (T-1024) <c>vending</c>.
        /// </summary>
        public static readonly VocabularySet BySkill = new VocabularySet(Refine, Vending);
    }
}
