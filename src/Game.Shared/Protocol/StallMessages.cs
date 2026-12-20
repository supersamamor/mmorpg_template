using System.Collections.Generic;

namespace Game.Shared.Protocol
{
    // ---- records (T-1024): display data only ----------------------------------------------------------------------------------------------------

    /// <summary>One line of a <see cref="StallOpenMessage"/> (T-1024), on the wire <c>[entry, quantity, price]</c>: a bag entry, how many of its units, and the price of one.</summary>
    /// <param name="Entry">The bag entry's id.</param>
    /// <param name="Quantity">Units to list, 1 to what the entry holds.</param>
    /// <param name="Price">The price of one unit, as the seller asks it. The server checks it against <c>vending.max_unit_price</c>.</param>
    public sealed record StallOfferRecord(long Entry, int Quantity, long Price);

    /// <summary>
    /// One listing of a stall (T-1024), in a <see cref="StallMessage"/> and a <see cref="StallShownMessage"/>: the seller's entry id (what a buy names), the item, the
    /// units for sale, the price of one, and for equipment its cards, refine level and crafter's name as a trade shows them.
    /// </summary>
    public sealed record StallItemRecord(long Entry, string Item, int Quantity, long Price, IReadOnlyList<string>? Cards = null, int Refine = 0, string? Crafter = null);

    /// <summary>The rules of opening a stall (T-1024), in every <see cref="StallMessage"/>: the server's numbers, so the panel shows them and computes nothing that matters.</summary>
    /// <param name="MinLevel">The base level needed.</param>
    /// <param name="MaxListings">Most listings.</param>
    /// <param name="MaxPrice">The highest unit price.</param>
    /// <param name="MaxValue">The most all listings may be worth together.</param>
    /// <param name="Fee">Currency taken when the stall opens.</param>
    /// <param name="TaxPercent">The share of every sale that is not paid out.</param>
    /// <param name="OfflineSeconds">How long the stall stands while its owner is away.</param>
    public sealed record StallRulesRecord(int MinLevel, int MaxListings, long MaxPrice, long MaxValue, long Fee, int TaxPercent, int OfflineSeconds);

    // ---- client to server ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>stall_open</c> (T-1024): <c>{"type":"stall_open","stall":{"sign":"general","items":[[17,3,250],[21,1,9000]]}}</c>. Open a vending stall on the character's cell. Needs the
    /// <c>vending</c> service open and a <c>stall</c> zone; refused with a "Stall reasons" term (<c>rejected</c>).
    /// </summary>
    public sealed record StallOpenMessage(string Sign, IReadOnlyList<StallOfferRecord> Items) : ClientMessage
    {
        /// <summary>Most lines the parser takes; the game's own limit is <c>vending.max_listings</c>.</summary>
        public const int MostItems = 64;

        /// <inheritdoc />
        public override string Type => MessageTypes.StallOpen;
    }

    /// <summary><c>stall_close</c> (T-1024): <c>{"type":"stall_close"}</c>. Close the own stall; the held proceeds go to the bag.</summary>
    public sealed record StallCloseMessage : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.StallClose;
    }

    /// <summary><c>stall_view</c> (T-1024): <c>{"type":"stall_view","target":42}</c>. Ask for the listings of the stall of entity <paramref name="Target"/>; answered with <see cref="StallShownMessage"/>.</summary>
    public sealed record StallViewMessage(long Target) : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.StallView;
    }

    /// <summary>
    /// <c>stall_buy</c> (T-1024): <c>{"type":"stall_buy","stall":{"target":42,"id":7,"entry":17,"quantity":2}}</c>. Buy <paramref name="Quantity"/> units of the listing
    /// <paramref name="Entry"/> of the stall <paramref name="Stall"/> (the id the buyer was shown) of entity <paramref name="Target"/>. It carries no price: the server
    /// charges the listing's.
    /// </summary>
    public sealed record StallBuyMessage(long Target, long Stall, long Entry, int Quantity) : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.StallBuy;
    }

    // ---- server to client ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>stall</c> (T-1024, owner only): this character's own stall as it stands, with every fresh view and after every change of it. Its data is under <c>stall</c>:
    /// <c>{"type":"stall","stall":{"open":true,"id":7,"sign":"general","proceeds":0,"rules":{...},"items":[{"entry":17,"item":"item.x","quantity":3,"price":250}]}}</c>.
    /// </summary>
    /// <param name="Open">Whether the stall is open.</param>
    /// <param name="Stall">The open stall's id (a new one every time it opens); 0 when closed.</param>
    /// <param name="Sign">Its sign (a "Stall signs" term); null when closed.</param>
    /// <param name="Items">Its listings; empty when closed.</param>
    /// <param name="Proceeds">Currency held for the owner: sales not collected yet.</param>
    /// <param name="Rules">The rules of opening one.</param>
    /// <param name="Notice">What this message is about (a "Stall notices" term), or null for the state alone.</param>
    /// <param name="Reason">For <c>closed</c>: a "Stall ends" term; else null.</param>
    /// <param name="Amount">For <c>opened</c> the fee paid, for <c>sold</c> what the proceeds grew by, for <c>collected</c> and <c>closed</c> what went to the bag; else 0.</param>
    public sealed record StallMessage(bool Open, long Stall, string? Sign, IReadOnlyList<StallItemRecord> Items, long Proceeds, StallRulesRecord Rules,
        string? Notice = null, string? Reason = null, long Amount = 0) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.Stall;
    }

    /// <summary>
    /// <c>stall_shown</c> (T-1024, the asker only): the listings of the stall of <paramref name="Target"/>, after a <c>stall_view</c> and after each of the asker's
    /// own purchases from it. <paramref name="Open"/> false: it has closed (sold out), and <paramref name="Items"/> is empty.
    /// </summary>
    public sealed record StallShownMessage(long Target, string Name, long Stall, string Sign, IReadOnlyList<StallItemRecord> Items, bool Open = true) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.StallShown;
    }
}
