using Game.Shared.Definitions;
using Game.Shared.Items;
using Game.Shared.Vocabulary;
using Game.Tests.Items;

namespace Game.Tests.Vending;

/// <summary>
/// T-1024's stall rules on their own: what may be listed and every limit of a listing, the tax arithmetic, the sale (both bags and the proceeds change, or nothing),
/// a listing the bag no longer backs, and collecting the proceeds up to what a bag's currency holds.
/// </summary>
public class StallRulesTests
{
    private const string Blade = "item.iron_blade";
    private const string Draught = "item.healing_draught";
    private const string Token = "item.warden_token";   // tradeable: false
    private long _next = 9_000;
    private readonly InventoryRules _rules = new(new ItemLookup(InventoryRulesTests.Items()), InventoryRulesTests.Balance(maxEntries: 4));
    private readonly VendingBalanceDef _limits = new() { MaxListings = 3, MaxUnitPrice = 1_000, MaxStallValue = 5_000, TaxPercent = 5 };

    private long NewId() => ++_next;

    private InventoryState Bag(long currency, params InventoryEntry[] entries)
    {
        var bag = new InventoryState { Currency = currency, WeightLimit = 1_000 };
        bag.SetEntries(entries);
        _rules.Refresh(bag);
        return bag;
    }

    private string? Plan(InventoryState bag, out List<StallListing> listings, params StallOffer[] offers)
    {
        listings = new List<StallListing>();
        return StallRules.Plan(_rules, _limits, bag, offers, listings);
    }

    private string? Sell(InventoryState seller, StallListing listing, int quantity, InventoryState buyer, ref long proceeds, out StallSale sale, int tax = 5) =>
        StallRules.TrySell(_rules, seller, listing, quantity, buyer, buyer.WeightLimit, ref proceeds, tax, NewId, new InventoryDelta(), new InventoryDelta(), out sale);

    private static string Picture(InventoryState bag) =>
        string.Join(";", bag.Entries.Select(e => $"{e.Id}:{e.ItemId}x{e.Quantity}+{e.Refine}[{string.Join(",", e.Cards)}]{e.Slot}")) + $"|{bag.Currency}";

    // ---- listing -------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_plan_lists_whole_entries_and_parts_of_stacks_in_the_order_asked_and_changes_nothing()
    {
        var bag = Bag(0, new InventoryEntry(1, Blade, 1) { Refine = 3 }, new InventoryEntry(2, Draught, 10));
        var before = Picture(bag);
        Plan(bag, out var listings, new StallOffer(2, 4, 25), new StallOffer(1, 1, 1_000)).ShouldBeNull();
        listings.Select(l => (l.Entry.Id, l.Quantity, l.Price)).ShouldBe([(2L, 4, 25L), (1L, 1, 1_000L)]);
        Picture(bag).ShouldBe(before, "listing moves nothing: the items stay in the bag");
    }

    [Fact]
    public void Each_limit_of_a_listing_refuses_the_whole_plan()
    {
        var worn = new InventoryEntry(3, Blade, 1, EquipSlots.Weapon);
        var bag = Bag(0, new InventoryEntry(1, Blade, 1), new InventoryEntry(2, Draught, 10), worn, new InventoryEntry(4, Token, 1));
        Plan(bag, out var none).ShouldBe(StallReasons.NoListings);
        none.ShouldBeEmpty();
        Plan(bag, out _, new StallOffer(1, 1, 1), new StallOffer(2, 1, 1), new StallOffer(2, 2, 1), new StallOffer(1, 1, 2)).ShouldBe(StallReasons.TooManyListings);
        Plan(bag, out _, new StallOffer(2, 1, 1), new StallOffer(2, 2, 1)).ShouldBe(StallReasons.DuplicateItem);
        Plan(bag, out _, new StallOffer(99, 1, 1)).ShouldBe(StallReasons.ItemGone);
        Plan(bag, out _, new StallOffer(3, 1, 1)).ShouldBe(StallReasons.ItemEquipped);
        Plan(bag, out _, new StallOffer(4, 1, 1)).ShouldBe(StallReasons.NotTradeable, "what a trade refuses, a stall refuses");
        Plan(bag, out _, new StallOffer(2, 0, 1)).ShouldBe(StallReasons.InvalidQuantity);
        Plan(bag, out _, new StallOffer(2, 11, 1)).ShouldBe(StallReasons.InvalidQuantity);
        Plan(bag, out _, new StallOffer(2, 1, 0)).ShouldBe(StallReasons.InvalidPrice);
        Plan(bag, out _, new StallOffer(2, 1, 1_001)).ShouldBe(StallReasons.InvalidPrice, "above max_unit_price");
        Plan(bag, out var over, new StallOffer(1, 1, 1_000), new StallOffer(2, 9, 500)).ShouldBe(StallReasons.StallValueLimit, "1000 + 4500 is above max_stall_value");
        over.ShouldBeEmpty("a refused plan lists nothing");
        Plan(bag, out _, new StallOffer(1, 1, 1_000), new StallOffer(2, 8, 500)).ShouldBeNull("exactly the limit is allowed");
    }

    [Fact]
    public void A_quest_item_is_never_listed()
    {
        var items = InventoryRulesTests.Items();
        var quest = items.Values.FirstOrDefault(i => i.Kind == ItemKind.Quest);
        if (quest is null) return;   // the fixture has none: the server test covers the real content's
        var rules = new InventoryRules(new ItemLookup(items), InventoryRulesTests.Balance(maxEntries: 4));
        StallRules.CanList(rules, new InventoryEntry(1, quest.Id, 1)).ShouldBe(StallReasons.NotTradeable);
    }

    // ---- the tax -------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(100, 5, 5)]
    [InlineData(99, 5, 4)]      // rounded down: the seller is never charged more than the percent
    [InlineData(19, 5, 0)]      // a sale too small to tax
    [InlineData(1_000_000, 5, 50_000)]
    [InlineData(100, 0, 0)]
    [InlineData(100, 100, 100)]
    [InlineData(long.MaxValue, 5, 461168601842738790)]   // no overflow at any amount
    [InlineData(0, 5, 0)]
    [InlineData(-7, 5, 0)]
    public void The_tax_is_whole_percent_of_the_price_rounded_down(long total, int percent, long tax) => StallRules.Tax(total, percent).ShouldBe(tax);

    // ---- the sale ------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_whole_entry_moves_with_its_id_cards_refine_and_crafter_and_the_price_goes_to_the_proceeds_less_the_tax()
    {
        var crafter = Guid.NewGuid();
        var blade = new InventoryEntry(1, Blade, 1) { Refine = 4, Cards = ["item.gelcap_card"], Crafter = crafter };
        var seller = Bag(10, blade);
        var buyer = Bag(1_000);
        Plan(seller, out var listings, new StallOffer(1, 1, 900)).ShouldBeNull();
        long proceeds = 0;
        Sell(seller, listings[0], 1, buyer, ref proceeds, out var sale).ShouldBeNull();
        buyer.Find(1).ShouldBe(blade, "the same entry: id, cards, refine level and the crafter's stamp");
        seller.Find(1).ShouldBeNull();
        (sale.Total, sale.Tax, sale.Net, sale.ToEntryId).ShouldBe((900, 45, 855, 1));
        (buyer.Currency, seller.Currency, proceeds).ShouldBe((100, 10, 855), "the seller's bag gets nothing: the proceeds are held");
        listings[0].Quantity.ShouldBe(0);
        (seller.Weight, buyer.Weight).ShouldBe((_rules.WeightOf(seller), _rules.WeightOf(buyer)));
    }

    [Fact]
    public void Part_of_a_listing_is_a_new_entry_for_the_buyer_and_the_listing_holds_the_rest()
    {
        var seller = Bag(0, new InventoryEntry(2, Draught, 10));
        var buyer = Bag(500);
        Plan(seller, out var listings, new StallOffer(2, 6, 20)).ShouldBeNull();
        long proceeds = 0;
        Sell(seller, listings[0], 4, buyer, ref proceeds, out var sale).ShouldBeNull();
        seller.Find(2)!.Quantity.ShouldBe(6);
        var got = buyer.Entries.Single();
        (got.ItemId, got.Quantity).ShouldBe((Draught, 4));
        got.Id.ShouldBeGreaterThan(9_000, "a new id");
        sale.ToEntryId.ShouldBe(got.Id);
        listings[0].Quantity.ShouldBe(2);
        (sale.Total, sale.Tax, proceeds, buyer.Currency).ShouldBe((80, 4, 76, 420));
        // The rest of the listing sells, and not one unit more: four units stay in the bag, unlisted.
        Sell(seller, listings[0], 3, buyer, ref proceeds, out _).ShouldBe(StallReasons.ItemGone);
        Sell(seller, listings[0], 2, buyer, ref proceeds, out _).ShouldBeNull();
        seller.Find(2)!.Quantity.ShouldBe(4);
        Sell(seller, listings[0], 1, buyer, ref proceeds, out _).ShouldBe(StallReasons.ItemGone, "an empty listing sells nothing, whatever the bag still holds");
    }

    [Fact]
    public void Every_refusal_leaves_both_bags_the_listing_and_the_proceeds_as_they_were()
    {
        var seller = Bag(0, new InventoryEntry(1, Blade, 1), new InventoryEntry(2, Draught, 10));
        Plan(seller, out var listings, new StallOffer(1, 1, 900), new StallOffer(2, 10, 20)).ShouldBeNull();
        long proceeds = 7;

        void Refused(InventoryState buyer, StallListing listing, int quantity, string reason, long held = 7)
        {
            var (before, mine, left, was) = (Picture(seller), Picture(buyer), listing.Quantity, held);
            var p = held;
            Sell(seller, listing, quantity, buyer, ref p, out var sale).ShouldBe(reason);
            (Picture(seller), Picture(buyer), listing.Quantity, p, sale.Total).ShouldBe((before, mine, left, was, 0));
        }

        Refused(Bag(1_000), listings[1], 0, StallReasons.InvalidQuantity);
        Refused(Bag(1_000), listings[1], 11, StallReasons.ItemGone);
        Refused(Bag(899), listings[0], 1, StallReasons.CannotAfford);
        Refused(Bag(1_000), listings[0], 1, StallReasons.CurrencyFull, held: long.MaxValue - 100);
        Refused(Bag(1_000, new InventoryEntry(11, Draught, 1), new InventoryEntry(12, Draught, 1), new InventoryEntry(13, Draught, 1), new InventoryEntry(14, Draught, 1)),
            listings[0], 1, StallReasons.InventoryFull);
        var weak = Bag(1_000);
        weak.WeightLimit = 0;
        Refused(weak, listings[0], 1, StallReasons.TooHeavy);
        long own = 0;
        StallRules.TrySell(_rules, seller, listings[0], 1, seller, 1_000, ref own, 5, NewId, new InventoryDelta(), new InventoryDelta(), out _).ShouldBe(StallReasons.OwnStall);
        _ = proceeds;
    }

    [Fact]
    public void A_listing_the_bag_no_longer_backs_sells_nothing()
    {
        var blade = new InventoryEntry(1, Blade, 1);
        var seller = Bag(0, blade, new InventoryEntry(2, Draught, 10));
        Plan(seller, out var listings, new StallOffer(1, 1, 100), new StallOffer(2, 10, 5)).ShouldBeNull();
        StallRules.Backed(_rules, seller, listings[0]).ShouldBeTrue();
        // The blade changed under the listing (refined, as a staff fix or a bug might do): it is not what was listed any more.
        seller.SetEntries([blade with { Refine = 1 }, new InventoryEntry(2, Draught, 6)]);
        StallRules.Backed(_rules, seller, listings[0]).ShouldBeFalse("another refine level");
        StallRules.Backed(_rules, seller, listings[1]).ShouldBeFalse("fewer units than listed");
        long proceeds = 0;
        Sell(seller, listings[0], 1, Bag(1_000), ref proceeds, out _).ShouldBe(StallReasons.ItemGone);
        // More units than listed is fine: a reward added to the stack.
        seller.SetEntries([new InventoryEntry(2, Draught, 14)]);
        StallRules.Backed(_rules, seller, listings[1]).ShouldBeTrue();
        // Worn: not for sale.
        seller.SetEntries([blade with { Slot = EquipSlots.Weapon }]);
        StallRules.Backed(_rules, seller, listings[0]).ShouldBeFalse();
    }

    // ---- the proceeds --------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Collecting_moves_all_the_proceeds_or_what_the_bag_can_hold_and_keeps_the_rest()
    {
        var bag = Bag(40);
        long proceeds = 60;
        StallRules.Collect(bag, ref proceeds).ShouldBe(60);
        (bag.Currency, proceeds).ShouldBe((100, 0));
        StallRules.Collect(bag, ref proceeds).ShouldBe(0, "nothing held, nothing moves");

        var full = Bag(long.MaxValue - 10);
        proceeds = 25;
        StallRules.Collect(full, ref proceeds).ShouldBe(10, "the cap: what fits goes");
        (full.Currency, proceeds).ShouldBe((long.MaxValue, 15), "and the rest stays held, never lost");
        StallRules.Collect(full, ref proceeds).ShouldBe(0);
        proceeds.ShouldBe(15);
    }

    [Fact]
    public void Random_sales_and_collections_never_make_or_lose_a_unit_or_a_coin_but_the_tax()
    {
        var random = new Random(1024);
        for (var round = 0; round < 200; round++)
        {
            var seller = Bag(random.Next(0, 50), new InventoryEntry(1, Blade, 1), new InventoryEntry(2, Draught, random.Next(1, 30)));
            var buyers = new[] { Bag(random.Next(0, 3_000)), Bag(random.Next(0, 3_000)) };
            var units = seller.Entries.Sum(e => e.Quantity);
            var coins = seller.Currency + buyers.Sum(b => b.Currency);
            Plan(seller, out var listings, new StallOffer(1, 1, random.Next(1, 1_001)), new StallOffer(2, random.Next(1, seller.Find(2)!.Quantity + 1), random.Next(1, 100))).ShouldBeNull();
            var listed = listings.Sum(l => l.Quantity);
            long proceeds = 0, taxed = 0, sold = 0;
            for (var step = 0; step < 30; step++)
            {
                var buyer = buyers[random.Next(2)];
                if (random.Next(6) == 0) StallRules.Collect(seller, ref proceeds);
                else if (Sell(seller, listings[random.Next(2)], random.Next(0, 6), buyer, ref proceeds, out var sale, tax: random.Next(0, 21)) is null)
                {
                    taxed += sale.Tax;
                    sold += buyers.Sum(b => b.Entries.Sum(e => e.Quantity)) - sold;
                }
            }
            (seller.Entries.Sum(e => e.Quantity) + buyers.Sum(b => b.Entries.Sum(e => e.Quantity))).ShouldBe(units, "units");
            (seller.Currency + proceeds + buyers.Sum(b => b.Currency) + taxed).ShouldBe(coins, "coins: only the tax left the game");
            sold.ShouldBeLessThanOrEqualTo(listed, "never more than was listed");
            var ids = seller.Entries.Concat(buyers.SelectMany(b => b.Entries)).Select(e => e.Id).ToList();
            ids.Distinct().Count().ShouldBe(ids.Count, "an entry id twice");
        }
    }
}
