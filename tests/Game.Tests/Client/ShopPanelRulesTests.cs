using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Items;
using Game.Client.Core.Shop;
using Game.Client.Core.Ui.Kit;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Tests.Client;

/// <summary>
/// The pure rules of the shop panel (T-1046, design D-1045 "Shop"): the filter chips, a card's "Short" mark, what the stepper may go up to, the comparison with
/// what is worn, the hints shown before the press, the totals' words, and the painted grid's layout.
/// </summary>
public class ShopPanelRulesTests
{
    // ---- filters ----

    [Theory]
    [InlineData(ItemKinds.Consumable, ShopFilter.Supplies)]
    [InlineData(ItemKinds.Ammo, ShopFilter.Supplies)]
    [InlineData(ItemKinds.Equip, ShopFilter.Gear)]
    [InlineData(ItemKinds.Material, ShopFilter.Other)]
    [InlineData(ItemKinds.Card, ShopFilter.Other)]
    [InlineData(ItemKinds.Quest, ShopFilter.Other)]
    [InlineData("a_kind_added_later", ShopFilter.Other)]
    [InlineData(null, ShopFilter.Other)]
    public void Each_item_kind_has_its_chip(string? kind, ShopFilter filter)
    {
        ShopFilters.Of(kind).ShouldBe(filter);
        ShopFilters.Shows(ShopFilter.All, kind).ShouldBeTrue();
        ShopFilters.Shows(filter, kind).ShouldBeTrue();
        foreach (var other in ShopFilters.All.Where(f => f != ShopFilter.All && f != filter)) ShopFilters.Shows(other, kind).ShouldBeFalse();
    }

    [Fact]
    public void A_filter_lists_only_its_kinds_in_the_shops_order_and_the_chips_say_how_many_there_are()
    {
        var bundle = ClientBundleFixture.Bundle();
        var stock = new List<ShopStockRecord> { new("item.bone_dirk", 100), new("item.healing_draught", 40), new("item.gel_glob", 4), new("item.padded_vest", 200), new("item.unknown_to_the_bundle", 1) };
        var into = new List<ShopStockRecord>();
        ShopFilters.Fill(stock, bundle, ShopFilter.All, into);
        into.ShouldBe(stock);
        ShopFilters.Fill(stock, bundle, ShopFilter.Gear, into);
        into.Select(s => s.Item).ShouldBe(["item.bone_dirk", "item.padded_vest"]);
        ShopFilters.Fill(stock, bundle, ShopFilter.Supplies, into);
        into.Select(s => s.Item).ShouldBe(["item.healing_draught"]);
        ShopFilters.Fill(stock, bundle, ShopFilter.Other, into);
        into.Select(s => s.Item).ShouldBe(["item.gel_glob", "item.unknown_to_the_bundle"]);
        UiText.ShopFilterName(ShopFilter.All, 38).ShouldBe("All 38");
        ShopFilters.All.Select(f => UiText.ShopFilterName(f, 5)).ShouldBe(["All 5", "Supplies", "Gear", "Other"]);
    }

    [Fact]
    public void The_book_keeps_the_filter_and_a_new_shop_starts_on_all()
    {
        var book = new ShopBook();
        book.Apply(new ShopMessage(1, "shop.x", 99, [new ShopStockRecord("item.a", 10)], []));
        var version = book.Version;
        book.SetFilter(ShopFilter.Gear);
        book.Filter.ShouldBe(ShopFilter.Gear);
        book.Version.ShouldBeGreaterThan(version);
        version = book.Version;
        book.SetFilter(ShopFilter.Gear);
        book.Version.ShouldBe(version);
        book.Apply(new ShopMessage(1, "shop.x", 99, [], []));
        book.Filter.ShouldBe(ShopFilter.All);
    }

    // ---- a card, the stepper ----

    [Fact]
    public void A_card_is_short_when_the_balance_does_not_cover_one_and_says_so_in_words()
    {
        ShopPreview.IsShort(750, 749).ShouldBeTrue();
        ShopPreview.IsShort(750, 750).ShouldBeFalse();
        ShopCardMarks.Of(new ShopCardView { Name = "x", ShortWord = UiText.ShopShort }).ShouldBe([KitMark.StateWords]);
        ShopCardMarks.Of(new ShopCardView { Name = "x", Selected = true }).ShouldBe([KitMark.Ring, KitMark.Tick]);
        ShopCardMarks.Of(new ShopCardView { Name = "x" }).ShouldBeEmpty();
        new ShopCardView { Name = "x", Price = "1" }.Equals(new ShopCardView { Name = "x", Price = "1" }).ShouldBeTrue();
        new ShopCardView { Name = "x", Price = "1" }.Equals(new ShopCardView { Name = "x", Price = "1", Selected = true }).ShouldBeFalse();
    }

    [Theory]
    [InlineData(99, 40, 1240, 31)]     // the balance covers 31
    [InlineData(99, 40, 100000, 99)]   // the shop's limit for one purchase
    [InlineData(99, 750, 440, 0)]      // not one: the stepper stays at 1 and Buy is off
    [InlineData(99, 0, 0, 99)]         // a free item
    [InlineData(0, 10, 100, 1)]        // a limit of nothing still lets one be asked for
    public void Max_never_passes_what_the_balance_covers_on_buy(int limit, long price, long balance, int most)
    {
        ShopPreview.MaxBuy(limit, price, balance).ShouldBe(most);
        var stepper = new StepperModel(most);
        stepper.ToMax();
        stepper.Value.ShouldBe(Math.Max(1, most));
        if (price > 0) ((long)stepper.Value * price <= balance || most == 0).ShouldBeTrue();
    }

    [Fact]
    public void Max_is_the_carried_count_on_sell()
    {
        ShopPreview.MaxSell(14).ShouldBe(14);
        ShopPreview.MaxSell(-3).ShouldBe(0);
        var stepper = new StepperModel(ShopPreview.MaxSell(14));
        stepper.ToMax();
        stepper.Value.ShouldBe(14);
        stepper.CanPlus.ShouldBeFalse();
    }

    // ---- totals ----

    [Fact]
    public void The_totals_are_previews_in_words_with_grouped_numbers()
    {
        var total = ShopBook.Total(750, 1);
        UiText.ShopTotal("pesos", total).ShouldBe("Total 750 pesos");
        UiText.ShopYouHave("pesos", 1240, ShopPreview.AfterBuy(1240, total)).ShouldBe("You have 1,240 pesos · 490 left after");
        UiText.ShopBuyAction(1, "pesos", total).ShouldBe("Buy 1 · 750 pesos");
        UiText.ShopYouGet("pesos", ShopBook.Total(15, 5)).ShouldBe("You get 75 pesos");
        UiText.ShopSellLine("pesos", 15, ShopPreview.AfterSell(1240, 75)).ShouldBe("15 pesos each · 1,315 pesos after");
        UiText.ShopSellAction(5, "pesos", 75).ShouldBe("Sell 5 · 75 pesos");
        UiText.ShopEach(1480).ShouldBe("1,480 each");
        // Out of reach: nothing is "left after", and the sheet says by how much.
        ShopPreview.AfterBuy(440, 750).ShouldBeNull();
        ShopPreview.ShortBy(440, 750).ShouldBe(310);
        UiText.ShopYouHave("pesos", 440, null).ShouldBe("You have 440 pesos");
        UiText.ShopCannotAfford(440, 310).ShouldBe("You have 440: 310 short.");
        // A total that does not fit a number is a dash, as the server would refuse it.
        UiText.ShopTotal("pesos", null).ShouldBe("Total -");
        ShopPreview.AfterSell(long.MaxValue, 1).ShouldBeNull();
    }

    // ---- hints before the press ----

    [Fact]
    public void A_full_bag_turns_buy_off_unless_the_item_joins_a_stack_it_already_holds()
    {
        ShopPreview.BagFull(100, 100, ItemKinds.Consumable, carried: 0).ShouldBeTrue();
        ShopPreview.BagFull(100, 100, ItemKinds.Consumable, carried: 3).ShouldBeFalse();   // it joins the stack
        ShopPreview.BagFull(100, 100, ItemKinds.Equip, carried: 3).ShouldBeTrue();         // gear never stacks
        ShopPreview.BagFull(99, 100, ItemKinds.Equip, carried: 0).ShouldBeFalse();
        ShopPreview.BagFull(5, 0, ItemKinds.Equip, carried: 0).ShouldBeFalse();            // the bag's size is not known yet
        UiText.ShopBagFull(100, 100).ShouldBe("Bag full: 100 / 100. Sell or store something first.");
    }

    [Fact]
    public void Too_heavy_is_a_hint_from_the_bundles_weight_and_leaves_buy_on()
    {
        ShopPreview.TooHeavy(itemWeight: 30, quantity: 2, bagWeight: 2000, weightLimit: 2040).ShouldBeTrue();
        ShopPreview.TooHeavy(20, 2, 2000, 2040).ShouldBeFalse();   // exactly the limit is carried
        ShopPreview.TooHeavy(0, 99, 2040, 2040).ShouldBeFalse();   // no weight stated: no hint
        ShopPreview.TooHeavy(30, 1, 10, 0).ShouldBeFalse();        // the limit is not known yet
        ShopPreview.BlocksBuy(ShopHint.TooHeavy).ShouldBeFalse();
        ShopPreview.BlocksBuy(ShopHint.CannotAfford).ShouldBeTrue();
        ShopPreview.BlocksBuy(ShopHint.BagFull).ShouldBeTrue();
        ShopPreview.BlocksBuy(ShopHint.None).ShouldBeFalse();
    }

    [Fact]
    public void The_hint_names_the_first_thing_in_the_way()
    {
        ShopHint Hint(long balance, long? total, int entries = 10, int carried = 0, int weight = 0) =>
            ShopPreview.BuyHint(balance, total, entries, 100, ItemKinds.Equip, carried, weight, 1, 2000, 2040);
        Hint(1240, 750).ShouldBe(ShopHint.None);
        Hint(440, 750).ShouldBe(ShopHint.CannotAfford);
        Hint(440, 750, entries: 100, weight: 500).ShouldBe(ShopHint.CannotAfford);
        Hint(1240, null).ShouldBe(ShopHint.CannotAfford);   // a total that does not fit a number
        Hint(1240, 750, entries: 100).ShouldBe(ShopHint.BagFull);
        Hint(1240, 750, weight: 41).ShouldBe(ShopHint.TooHeavy);
    }

    [Fact]
    public void The_servers_refusal_stays_beside_the_button_until_the_player_changes_something()
    {
        var book = new ShopBook();
        book.Refused("no shop yet");
        book.Refusal.ShouldBe(string.Empty);   // nothing is open: nothing to show it on
        book.Apply(new ShopMessage(1, "shop.x", 99, [new ShopStockRecord("item.a", 10), new ShopStockRecord("item.b", 10)], []));
        book.SelectItem("item.a");
        var version = book.Version;
        book.Refused(UiText.ItemRefused(ItemReasons.TooHeavy));
        book.Refusal.ShouldBe(UiText.ItemRefused(ItemReasons.TooHeavy));
        book.Version.ShouldBeGreaterThan(version);
        book.SetQuantity(2, 99);
        book.Refusal.ShouldBe(string.Empty);
        book.Refused("again");
        book.SelectItem("item.b");
        book.Refusal.ShouldBe(string.Empty);
        book.Refused("again");
        book.SetTab(ShopTab.Sell);
        book.Refusal.ShouldBe(string.Empty);
        book.Refused("again");
        book.ClearRefusal();
        book.Refusal.ShouldBe(string.Empty);
    }

    // ---- compared with what you wear ----

    private static ItemDisplay Gear(string id, int attack = 0, int cardSlots = 0, bool refinable = true, string[]? slots = null, params ItemModifierLine[] modifiers) =>
        new(id, id, ItemKinds.Equip, null, slots ?? [EquipSlots.Weapon], WeaponTypes.Mace, null) { WeaponAttack = attack, CardSlots = cardSlots, Refinable = refinable, Modifiers = modifiers };

    private static ItemModifierLine Flat(string stat, params long[] amounts) => new(stat, "flat", amounts);

    private static ItemModifierLine Percent(string stat, params long[] amounts) => new(stat, "percent", amounts);

    [Fact]
    public void More_less_and_the_same_each_have_their_words_and_the_design_s_example_reads_as_drawn()
    {
        // The design's example: a hammer against a worn +2 opener.
        var hammer = Gear("hammer", 36, 1, true, null, Flat("str", 1));
        var opener = Gear("opener", 12, 0, true);
        var lines = new List<ItemCompareLine>();
        ItemCompare.Fill(hammer, 0, opener, 2, lines);
        lines.ShouldBe(
        [
            new ItemCompareLine("ATK", "36", CompareKind.Better, "24 more"),
            new ItemCompareLine("STR", "+1", CompareKind.Better, "1 more"),
            new ItemCompareLine("Card slots", "1", CompareKind.Better, "1 more"),
            new ItemCompareLine("Refine", "+0", CompareKind.Worse, "yours is +2"),
        ]);

        ItemCompare.Fill(opener, 0, hammer, 0, lines);
        lines.ShouldBe(
        [
            new ItemCompareLine("ATK", "12", CompareKind.Worse, "24 less"),
            new ItemCompareLine("STR", "+0", CompareKind.Worse, "1 less"),
            new ItemCompareLine("Card slots", "0", CompareKind.Worse, "1 less"),
            new ItemCompareLine("Refine", "+0", CompareKind.Same, "same"),
        ]);
    }

    [Fact]
    public void A_modifier_is_read_at_each_piece_s_refine_level_and_a_percentage_is_written_as_one()
    {
        var offered = Gear("a", 0, 0, true, [EquipSlots.Body], Percent("max_hp", 5, 6, 7), Flat("def", 2, 3, 4));
        var worn = Gear("b", 0, 0, true, [EquipSlots.Body], Percent("max_hp", 5, 6, 8), Flat("def", 2, 2, 2), Flat("agi", 3));
        var lines = new List<ItemCompareLine>();
        ItemCompare.Fill(offered, 0, worn, 2, lines);
        lines.ShouldBe(
        [
            new ItemCompareLine("Max HP", "+5%", CompareKind.Worse, "3% less"),
            new ItemCompareLine("DEF", "+2", CompareKind.Same, "same"),
            new ItemCompareLine("AGI", "+0", CompareKind.Worse, "3 less"),   // a stat only the worn piece has is a line too
            new ItemCompareLine("Refine", "+0", CompareKind.Worse, "yours is +2"),
        ]);
        ItemCompare.Fill(offered, 2, worn, 0, lines);
        lines[0].ShouldBe(new ItemCompareLine("Max HP", "+7%", CompareKind.Better, "2% more"));
        lines[1].ShouldBe(new ItemCompareLine("DEF", "+4", CompareKind.Better, "2 more"));
        lines[^1].ShouldBe(new ItemCompareLine("Refine", "+2", CompareKind.Better, "2 more"));
        // Every line that is not "same" has an arrow and words (never the colour alone).
        foreach (var line in lines.Where(l => l.Kind != CompareKind.Same))
        {
            KitMarks.Of(line.Kind).ShouldContain(KitMark.ArrowGlyph);
            line.Words.ShouldNotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void With_nothing_worn_every_number_is_more_and_a_piece_with_nothing_to_compare_has_no_lines()
    {
        var lines = new List<ItemCompareLine>();
        ItemCompare.Fill(Gear("hammer", 36, 1, true, null, Flat("str", 1)), 0, null, 0, lines);
        lines.Select(l => (l.Label, l.Kind, l.Words)).ShouldBe(
            [("ATK", CompareKind.Better, "36 more"), ("STR", CompareKind.Better, "1 more"), ("Card slots", CompareKind.Better, "1 more"), ("Refine", CompareKind.Same, "same")]);
        ItemCompare.Fill(Gear("plain", refinable: false), 0, Gear("other", refinable: false), 0, lines);
        lines.ShouldBeEmpty();
    }

    [Fact]
    public void The_comparison_is_with_the_piece_in_the_first_slot_the_item_takes_and_only_for_equipment()
    {
        var bundle = ClientBundleFixture.Bundle();
        var bag = new InventoryView();
        bag.Apply(new InventoryMessage(1, 100, 10, 2040, WeightStates.Normal,
            [new InventoryEntryRecord(2, "item.bone_dirk", 1, EquipSlots.Weapon, null, 2), new InventoryEntryRecord(3, "item.healing_draught", 5)]));
        var comparison = new ItemComparison();

        ItemCompare.Compare(bundle.Item("item.healing_draught"), 0, bag, bundle.Item, comparison);
        comparison.Applies.ShouldBeFalse();
        comparison.Lines.ShouldBeEmpty();
        ItemCompare.Compare(null, 0, bag, bundle.Item, comparison).Applies.ShouldBeFalse();

        ItemCompare.Compare(bundle.Item("item.bone_dirk"), 0, bag, bundle.Item, comparison);
        comparison.Applies.ShouldBeTrue();
        comparison.Slot.ShouldBe(EquipSlots.Weapon);
        comparison.NamesSlot.ShouldBeFalse();
        comparison.Worn!.Id.ShouldBe(2);
        UiText.ComparedWith(UiText.RefinedName("Letter Opener", comparison.Worn.Refine), null).ShouldBe("COMPARED WITH WHAT YOU WEAR: +2 Letter Opener");

        // A kind with two slots (accessories) is compared with the first, and the heading says which.
        var ring = Gear("ring", slots: [EquipSlots.Accessory1, EquipSlots.Accessory2]);
        ItemCompare.Compare(ring, 0, bag, bundle.Item, comparison);
        comparison.Slot.ShouldBe(EquipSlots.Accessory1);
        comparison.NamesSlot.ShouldBeTrue();
        comparison.Worn.ShouldBeNull();
        UiText.ComparedWith(null, comparison.Slot).ShouldBe("COMPARED WITH WHAT YOU WEAR: nothing (Ring 1)");
    }

    [Fact]
    public void The_sheet_s_lines_under_the_name_come_from_the_bundle_s_kind_and_limits()
    {
        UiText.ItemKindLine(ItemKinds.Equip, WeaponTypes.Mace, EquipSlots.Weapon).ShouldBe("Weapon · Mace");
        UiText.ItemKindLine(ItemKinds.Equip, null, EquipSlots.Body).ShouldBe("Gear · Body");
        UiText.ItemKindLine(ItemKinds.Material, null, null).ShouldBe("Material");
        UiText.ItemCarried("Material", 14).ShouldBe("Material · you carry 14");
        UiText.ItemLimits(["Accounts Payable"], 10).ShouldBe("Accounts Payable · from base Lv 10");
        UiText.ItemLimits([], 10).ShouldBe("from base Lv 10");
        UiText.ItemLimits(["A", "B"], 0).ShouldBe("A, B");
        UiText.ItemLimits([], 1).ShouldBe(string.Empty);   // all jobs from the first level: the line is left out
        UiText.ShopKeeper("Kuya Ben", "Store Clerk").ShouldBe("Kuya Ben, Store Clerk");
        UiText.ShopKeeper("Kuya Ben", null).ShouldBe("Kuya Ben");
    }

    // ---- the painted grid ----

    [Fact]
    public void The_grid_lays_out_as_many_columns_as_fit_and_cards_stretch_to_fill_the_row()
    {
        var cards = KitGridLayout.Compute(38, 700, 228, 72, 8, 8, stretch: true);
        cards.Columns.ShouldBe(3);
        cards.Rows.ShouldBe(13);
        cards.CellWidth.ShouldBe((700 - 16) / 3.0, 0.001);
        cards.Width.ShouldBe(700, 0.001);
        cards.Height.ShouldBe(13 * 72 + 12 * 8);
        (cards.X(4), cards.Y(4)).ShouldBe((cards.CellWidth + 8, 80));

        var cells = KitGridLayout.Compute(10, 300, 62, 78, 6, 6, stretch: false);
        cells.Columns.ShouldBe(4);
        cells.CellWidth.ShouldBe(62);
        cells.Rows.ShouldBe(3);

        // Narrower than one cell: still one column, as wide as there is room.
        var narrow = KitGridLayout.Compute(3, 150, 196, 56, 5, 5, stretch: true);
        narrow.Columns.ShouldBe(1);
        narrow.CellWidth.ShouldBe(150);
        KitGridLayout.Compute(0, 300, 62, 62, 6, 6, false).Height.ShouldBe(0);
    }

    [Fact]
    public void A_point_finds_its_cell_and_only_the_rows_in_view_are_painted()
    {
        var grid = KitGridLayout.Compute(10, 300, 62, 78, 6, 6, stretch: false);
        grid.IndexAt(0, 0).ShouldBe(0);
        grid.IndexAt(70, 90).ShouldBe(5);
        grid.IndexAt(64, 10).ShouldBe(-1);    // the gap between two cells
        grid.IndexAt(10, 80).ShouldBe(-1);    // the gap between two rows
        grid.IndexAt(140, 170).ShouldBe(-1);  // the last row has two cells
        grid.IndexAt(-1, 5).ShouldBe(-1);
        grid.IndexAt(290, 5).ShouldBe(-1);    // past the last column
        grid.Visible(0, 78).ShouldBe((0, 4));
        grid.Visible(90, 100).ShouldBe((4, 8));
        grid.Visible(-50, 1000).ShouldBe((0, 10));
        grid.Visible(500, 600).ShouldBe((10, 10));
    }
}
