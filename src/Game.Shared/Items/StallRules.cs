using System;
using System.Collections.Generic;
using Game.Shared.Definitions;
using Game.Shared.Shop;
using Game.Shared.Vocabulary;

namespace Game.Shared.Items
{
    /// <summary>One line a seller asks to list (T-1024): a bag entry, how many of its units, and the price of one unit.</summary>
    public sealed record StallOffer(long EntryId, int Quantity, long Price);

    /// <summary>
    /// One listing of an open stall (T-1024): the bag entry as it was when it was listed (it stays in the seller's bag until it is sold), the units still for
    /// sale and the price of one. Mutable: a sale lowers <see cref="Quantity"/>.
    /// </summary>
    public sealed class StallListing
    {
        /// <summary>Creates a listing of <paramref name="quantity"/> units of <paramref name="entry"/> at <paramref name="price"/> each.</summary>
        public StallListing(InventoryEntry entry, int quantity, long price)
        {
            Entry = entry ?? throw new ArgumentNullException(nameof(entry));
            Quantity = quantity;
            Price = price;
        }

        /// <summary>The listed entry as the seller carries it (its quantity is the bag's, not the listing's).</summary>
        public InventoryEntry Entry { get; internal set; }

        /// <summary>Units still for sale.</summary>
        public int Quantity { get; internal set; }

        /// <summary>The price of one unit.</summary>
        public long Price { get; }
    }

    /// <summary>What a sale moved (T-1024): the price paid, the tax destroyed, and the entry id the units have in the buyer's bag.</summary>
    public readonly struct StallSale
    {
        /// <summary>Creates the record.</summary>
        public StallSale(long total, long tax, long toEntryId)
        {
            Total = total;
            Tax = tax;
            ToEntryId = toEntryId;
        }

        /// <summary>What the buyer paid.</summary>
        public long Total { get; }

        /// <summary>The part of it that is destroyed (the sink).</summary>
        public long Tax { get; }

        /// <summary>What the seller's proceeds grew by.</summary>
        public long Net => Total - Tax;

        /// <summary>The entry the units are in the buyer's bag (the seller's id when the entry moved whole).</summary>
        public long ToEntryId { get; }
    }

    /// <summary>
    /// Vending stalls (T-1024, hard rule 10), pure and deterministic. A listed item never leaves the seller's bag until the moment it is sold, so a stall holds nothing
    /// that could be lost with it; a sale moves the units with the trade's own swap (<see cref="TradeRules.TrySwap"/>: the same checks of the entry, the buyer's room and
    /// weight, the same ids) and the currency in the same step, or nothing at all. The price never goes into the seller's bag: it is added to the stall's held proceeds,
    /// less the tax, and collected later.
    /// </summary>
    public static class StallRules
    {
        /// <summary>
        /// Whether <paramref name="entry"/> may be listed: carried, not worn, tradeable (what a trade takes) and not a quest item. Null when it may; else a "Stall reasons" term.
        /// </summary>
        public static string? CanList(InventoryRules rules, InventoryEntry? entry)
        {
            if (rules == null) throw new ArgumentNullException(nameof(rules));
            switch (TradeRules.CanOffer(rules, entry))
            {
                case null: break;
                case TradeReasons.ItemEquipped: return StallReasons.ItemEquipped;
                case TradeReasons.NotTradeable: return StallReasons.NotTradeable;
                default: return StallReasons.ItemGone;
            }
            return rules.Items.TryGet(entry!.ItemId, out var item) && item.Kind == ItemKind.Quest ? StallReasons.NotTradeable : null;
        }

        /// <summary>
        /// Checks everything a seller asks to list against its bag and the limits, changing nothing. Returns null with the listings in <paramref name="listings"/> (in the
        /// order asked), else a "Stall reasons" term and an empty list.
        /// </summary>
        public static string? Plan(InventoryRules rules, VendingBalanceDef limits, InventoryState bag, IReadOnlyList<StallOffer> offers, List<StallListing> listings)
        {
            if (limits == null) throw new ArgumentNullException(nameof(limits));
            if (bag == null) throw new ArgumentNullException(nameof(bag));
            if (listings == null) throw new ArgumentNullException(nameof(listings));
            listings.Clear();
            var reason = PlanInto(rules, limits, bag, offers, listings);
            if (reason != null) listings.Clear();
            return reason;
        }

        private static string? PlanInto(InventoryRules rules, VendingBalanceDef limits, InventoryState bag, IReadOnlyList<StallOffer>? offers, List<StallListing> listings)
        {
            if (offers == null || offers.Count == 0) return StallReasons.NoListings;
            if (offers.Count > limits.MaxListings) return StallReasons.TooManyListings;
            var seen = new HashSet<long>();
            long value = 0;
            foreach (var offer in offers)
            {
                if (offer == null) return StallReasons.NoListings;
                if (!seen.Add(offer.EntryId)) return StallReasons.DuplicateItem;
                var entry = bag.Find(offer.EntryId);
                var reason = CanList(rules, entry);
                if (reason != null) return reason;
                if (offer.Quantity < 1 || offer.Quantity > entry!.Quantity) return StallReasons.InvalidQuantity;
                if (offer.Price < 1 || offer.Price > limits.MaxUnitPrice) return StallReasons.InvalidPrice;
                if (!ShopRules.TryTotal(offer.Price, offer.Quantity, out var line) || line > limits.MaxStallValue - value) return StallReasons.StallValueLimit;
                value += line;
                listings.Add(new StallListing(entry, offer.Quantity, offer.Price));
            }
            return null;
        }

        /// <summary>The tax on a sale of <paramref name="total"/>: <paramref name="percent"/> whole percent of it, rounded down; never more than the total.</summary>
        public static long Tax(long total, int percent)
        {
            if (total <= 0 || percent <= 0) return 0;
            if (percent >= 100) return total;
            return (long)(total / 100m * percent);   // decimal: exact, and no overflow for any long
        }

        /// <summary>
        /// Whether the seller still carries what <paramref name="listing"/> lists: the same entry (item, cards, refine level, crafter), not worn, tradeable, with at least
        /// the listed units. A listing that is not backed sells nothing and is taken off the stall.
        /// </summary>
        public static bool Backed(InventoryRules rules, InventoryState bag, StallListing listing)
        {
            if (listing == null || listing.Quantity < 1) return false;
            var now = bag.Find(listing.Entry.Id);
            if (CanList(rules, now) != null || now!.Quantity < listing.Quantity) return false;
            return (now with { Quantity = listing.Entry.Quantity }).Equals(listing.Entry);
        }

        /// <summary>
        /// The sale: <paramref name="quantity"/> units of <paramref name="listing"/> from <paramref name="seller"/> to <paramref name="buyer"/> for the listing's price,
        /// all or nothing. Returns null when done: the units are in the buyer's bag (bag and weight checked by the trade's swap), the buyer paid, the listing holds that
        /// many fewer, <paramref name="proceeds"/> grew by the price less the tax, and <paramref name="sale"/> says what moved. Else a "Stall reasons" term
        /// (<c>invalid_quantity</c>, <c>item_gone</c>, <c>cannot_afford</c>, <c>currency_full</c>, <c>inventory_full</c>, <c>too_heavy</c>) with nothing changed.
        /// </summary>
        public static string? TrySell(InventoryRules rules, InventoryState seller, StallListing listing, int quantity, InventoryState buyer, int buyerWeightLimit, ref long proceeds,
            int taxPercent, Func<long> newId, InventoryDelta sellerDelta, InventoryDelta buyerDelta, out StallSale sale)
        {
            if (rules == null) throw new ArgumentNullException(nameof(rules));
            if (seller == null) throw new ArgumentNullException(nameof(seller));
            if (buyer == null) throw new ArgumentNullException(nameof(buyer));
            sale = default;
            sellerDelta.Clear();
            buyerDelta.Clear();
            if (ReferenceEquals(seller, buyer)) return StallReasons.OwnStall;
            if (quantity < 1) return StallReasons.InvalidQuantity;
            if (!Backed(rules, seller, listing) || quantity > listing.Quantity) return StallReasons.ItemGone;
            if (!ShopRules.TryTotal(listing.Price, quantity, out var total) || !ShopRules.CanAfford(buyer.Currency, total)) return StallReasons.CannotAfford;
            var tax = Tax(total, taxPercent);
            if (!ShopRules.TryCredit(proceeds, total - tax, out var credited)) return StallReasons.CurrencyFull;

            var carried = seller.Find(listing.Entry.Id)!;
            var ids = new long[1];
            var gives = new TradeOffer(new[] { new TradeLine(carried, quantity) }, 0);
            var reason = TradeRules.TrySwap(rules, seller, gives, int.MaxValue, buyer, TradeOffer.Empty, buyerWeightLimit, newId, sellerDelta, buyerDelta, out _, ids);
            if (reason != null)
            {
                sellerDelta.Clear();
                buyerDelta.Clear();
                return reason == TradeEnds.InventoryFull ? StallReasons.InventoryFull : reason == TradeEnds.TooHeavy ? StallReasons.TooHeavy : StallReasons.ItemGone;
            }
            // Nothing below can fail: the currency was checked above and only this step touches it.
            buyer.Currency -= total;
            proceeds = credited;
            listing.Quantity -= quantity;
            if (seller.Find(carried.Id) is { } left) listing.Entry = left;
            sale = new StallSale(total, tax, ids[0]);
            return null;
        }

        /// <summary>
        /// Moves held <paramref name="proceeds"/> into <paramref name="bag"/>: all of it, or as much as the bag's currency can hold; the rest stays held. Returns what moved.
        /// </summary>
        public static long Collect(InventoryState bag, ref long proceeds)
        {
            if (bag == null) throw new ArgumentNullException(nameof(bag));
            if (proceeds <= 0 || bag.Currency < 0) return 0;
            var moved = Math.Min(proceeds, long.MaxValue - bag.Currency);
            if (moved <= 0) return 0;
            bag.Currency += moved;
            proceeds -= moved;
            return moved;
        }
    }
}
