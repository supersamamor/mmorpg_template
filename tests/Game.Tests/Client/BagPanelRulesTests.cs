using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Items;
using Game.Client.Core.Storage;
using Game.Client.Core.Ui.Kit;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Tests.Client;

/// <summary>
/// The pure rules of the bag and the storage window (T-1046, design D-1045 "Bag and storage"): the kind tabs and their counts, the cells and the doll's slots
/// from the server's entries, the item sheet's facts, which actions an entry offers and when a press asks first, the footer's words, and for the storage which
/// move button is lit, the stepper's bounds, when both grids show, how long a refusal stays and what a guild rank greys.
/// </summary>
public class BagPanelRulesTests
{
    private static readonly Dictionary<string, ItemDisplay> Items = new()
    {
        ["hammer"] = new ItemDisplay("hammer", "Hammer", ItemKinds.Equip, "icon.hammer", [EquipSlots.Weapon], WeaponTypes.Sword2h, null)
        {
            CardSlots = 2, Refinable = true, WeaponAttack = 36, Weight = 100,
            Modifiers = [new ItemModifierLine("str", "flat", [1]), new ItemModifierLine("def", "flat", [0, 0, 2, 3]), new ItemModifierLine("max_hp", "percent", [0])],
        },
        ["opener"] = new ItemDisplay("opener", "Opener", ItemKinds.Equip, "icon.opener", [EquipSlots.Weapon], WeaponTypes.Sword2h, null) { Refinable = true, WeaponAttack = 12 },
        ["hat"] = new ItemDisplay("hat", "Hat", ItemKinds.Equip, "icon.hat", [EquipSlots.HeadTop], null, null),
        ["bread"] = new ItemDisplay("bread", "Bread", ItemKinds.Consumable, "icon.bread", [], null, null) { Weight = 5 },
        ["tea"] = new ItemDisplay("tea", "Tea", ItemKinds.Consumable, null, [], null, null) { ConfirmUse = true },
        ["arrow"] = new ItemDisplay("arrow", "Arrow", ItemKinds.Ammo, null, [], null, null),
        ["chip"] = new ItemDisplay("chip", "Chip", ItemKinds.Material, null, [], null, null),
        ["badge"] = new ItemDisplay("badge", "Badge", ItemKinds.Material, null, [], null, null) { Tradeable = false },
        ["letter"] = new ItemDisplay("letter", "Letter", ItemKinds.Quest, null, [], null, null),
        ["card"] = new ItemDisplay("card", "Card", ItemKinds.Card, null, [EquipSlots.Weapon], null, null) { Modifiers = [new ItemModifierLine("max_hp", "percent", [5])] },
    };

    private static ItemDisplay? Item(string id) => Items.TryGetValue(id, out var item) ? item : null;

    private static InventoryView Bag(string load = WeightStates.Normal, params InventoryEntryRecord[] entries)
    {
        var view = new InventoryView();
        view.Apply(new InventoryMessage(1, 100, 1870, 4046, load, entries, 1240));
        return view;
    }

    private static InventoryEntryRecord[] Mixed() =>
    [
        new(1, "opener", 1, EquipSlots.Weapon, null, 2),
        new(2, "hammer", 1, null, ["card"], 4, "Kiko"),
        new(3, "bread", 12),
        new(4, "arrow", 40),
        new(5, "chip", 14),
        new(6, "badge", 1),
        new(7, "letter", 1),
        new(8, "card", 1),
        new(9, "unknown_to_the_bundle", 3),
    ];

    // ---- tabs ----

    [Theory]
    [InlineData(ItemKinds.Equip, BagTab.Gear)]
    [InlineData(ItemKinds.Consumable, BagTab.Supplies)]
    [InlineData(ItemKinds.Ammo, BagTab.Supplies)]
    [InlineData(ItemKinds.Material, BagTab.Materials)]
    [InlineData(ItemKinds.Quest, BagTab.Materials)]
    [InlineData(ItemKinds.Card, BagTab.Cards)]
    [InlineData("a_kind_added_later", BagTab.Materials)]
    [InlineData(null, BagTab.Materials)]
    public void Each_item_kind_has_its_tab_and_nothing_is_ever_hidden(string? kind, BagTab tab)
    {
        BagTabs.Of(kind).ShouldBe(tab);
        BagTabs.Shows(BagTab.All, kind).ShouldBeTrue();
        BagTabs.Shows(tab, kind).ShouldBeTrue();
        foreach (var other in BagTabs.All.Where(t => t != BagTab.All && t != tab)) BagTabs.Shows(other, kind).ShouldBeFalse();
    }

    [Fact]
    public void The_tabs_count_what_is_carried_and_never_what_is_worn()
    {
        var counts = new int[BagTabs.All.Count];
        BagTabs.Count(Mixed(), Item, counts);
        counts.ShouldBe([8, 1, 2, 4, 1]);   // All, Gear, Supplies, Materials (chip, badge, letter, the unknown), Cards
        counts.Skip(1).Sum().ShouldBe(counts[0]);
        // The storage's tabs count both sides, and on the bag's side only what may go in.
        BagTabs.Count(Mixed(), Item, counts, add: true, offeredOnly: true);
        counts.ShouldBe([15, 2, 4, 7, 2]);
        UiText.BagTabName(BagTab.Gear, 5).ShouldBe("Gear 5");
        UiText.BagTabName(BagTab.All, 1480).ShouldBe("All 1,480");
        BagTabs.All.Select(UiText.BagTabWord).Distinct().Count().ShouldBe(BagTabs.All.Count);
    }

    // ---- cells ----

    [Fact]
    public void The_grid_lists_the_carried_entries_of_the_tab_in_the_servers_order_with_their_marks()
    {
        var cells = new List<ItemCellView>();
        var ids = new List<long>();
        BagCells.Fill(Mixed(), Item, BagTab.All, 3, cells, ids);
        ids.ShouldBe([2, 3, 4, 5, 6, 7, 8, 9]);   // the worn opener is on the doll, not in the grid
        cells[0].Refine.ShouldBe(4);
        cells[0].Count.ShouldBe(1);
        cells[0].IconKey.ShouldBe("icon.hammer");
        cells[1].Count.ShouldBe(12);
        cells[1].Selected.ShouldBeTrue();
        cells[4].NoTrade.ShouldBeTrue();
        cells[7].Name.ShouldBe("unknown_to_the_bundle");
        cells.Count(c => c.Selected).ShouldBe(1);
        cells.ShouldAllBe(c => !c.Worn);
        BagCells.Fill(Mixed(), Item, BagTab.Materials, null, cells, ids);
        ids.ShouldBe([5, 6, 7, 9]);
        BagCells.Fill(Mixed(), Item, BagTab.All, null, cells, ids, offeredOnly: true);
        ids.ShouldNotContain(6);   // what cannot be traded is not offered to a storage
    }

    [Fact]
    public void Every_state_of_a_cell_that_is_not_the_plain_one_has_a_mark_that_is_not_a_colour()
    {
        var states = new[]
        {
            BagCells.Cell(new InventoryEntryRecord(1, "bread", 12), Item("bread"), false),
            BagCells.Cell(new InventoryEntryRecord(2, "hammer", 1, null, null, 4), Item("hammer"), false),
            BagCells.Cell(new InventoryEntryRecord(3, "badge", 1), Item("badge"), false),
            BagCells.Cell(new InventoryEntryRecord(4, "opener", 1, EquipSlots.Weapon), Item("opener"), false),
            BagCells.Cell(new InventoryEntryRecord(5, "chip", 1), Item("chip"), true),
        };
        foreach (var cell in states) KitMarks.Of(cell).ShouldContain(mark => KitMarks.IsNotColourOnly(mark));
        KitMarks.Of(states[0]).ShouldBe([KitMark.CountNumber]);
        KitMarks.Of(states[1]).ShouldBe([KitMark.RefineNumber]);
        KitMarks.Of(states[2]).ShouldBe([KitMark.NoTradeGlyph]);
        KitMarks.Of(states[3]).ShouldBe([KitMark.WornWord]);
        KitMarks.Of(states[4]).ShouldBe([KitMark.Ring, KitMark.Tick]);
        KitMarks.Of(BagCells.Cell(new InventoryEntryRecord(6, "chip", 1), Item("chip"), false)).ShouldBeEmpty();
    }

    // ---- the doll ----

    [Fact]
    public void The_doll_has_one_slot_for_each_equipment_slot_term_worn_or_empty_and_marks_the_picked_one()
    {
        var bag = Bag(WeightStates.Normal, Mixed());
        var slots = new List<DollSlotView>();
        BagDoll.Fill(bag, Item, slots).ShouldBe(1);
        slots.Select(s => s.Slot).ShouldBe(EquipSlots.All.Ordered);
        slots.Count.ShouldBe(10);
        var weapon = slots.Single(s => s.Slot == EquipSlots.Weapon);
        weapon.Worn.ShouldBeTrue();
        weapon.Entry.ShouldBe(1);
        weapon.Refine.ShouldBe(2);
        weapon.IconKey.ShouldBe("icon.opener");
        weapon.Selected.ShouldBeFalse();
        BagDoll.Marks(weapon).ShouldBe([KitMark.RefineNumber]);
        foreach (var empty in slots.Where(s => s.Slot != EquipSlots.Weapon))
        {
            empty.Worn.ShouldBeFalse();
            BagDoll.Marks(empty).ShouldBe([KitMark.DashedFrame]);   // empty is a shape, not a colour
        }
        bag.Select(1);
        BagDoll.Fill(bag, Item, slots);
        BagDoll.Marks(slots.Single(s => s.Slot == EquipSlots.Weapon)).ShouldBe([KitMark.RefineNumber, KitMark.Ring, KitMark.Tick]);
        UiText.BagWornHeading(8, 10).ShouldBe("WORN · 8 of 10 slots");
        UiText.BagPageWorn(8, 10).ShouldBe("Worn 8/10");
        foreach (var slot in EquipSlots.All.Ordered) UiText.SlotName(slot).ShouldNotBe(slot);
    }

    // ---- actions ----

    [Fact]
    public void The_actions_follow_the_kind_and_whether_it_is_worn()
    {
        ItemActions Of(InventoryEntryRecord entry) => BagRules.Actions(entry, Item(entry.Item));
        Of(new InventoryEntryRecord(1, "bread", 12)).ShouldBe(ItemActions.Use | ItemActions.Drop);
        Of(new InventoryEntryRecord(2, "hammer", 1)).ShouldBe(ItemActions.Equip | ItemActions.Drop | ItemActions.Refine);
        Of(new InventoryEntryRecord(3, "hat", 1)).ShouldBe(ItemActions.Equip | ItemActions.Drop);   // not refinable: no Upgrade
        Of(new InventoryEntryRecord(4, "opener", 1, EquipSlots.Weapon)).ShouldBe(ItemActions.Unequip | ItemActions.Refine);   // worn: Take off, never Drop
        Of(new InventoryEntryRecord(5, "hat", 1, EquipSlots.HeadTop)).ShouldBe(ItemActions.Unequip);
        Of(new InventoryEntryRecord(6, "card", 1)).ShouldBe(ItemActions.InsertCard | ItemActions.Drop);
        Of(new InventoryEntryRecord(7, "chip", 3)).ShouldBe(ItemActions.Drop);
        Of(new InventoryEntryRecord(8, "unknown_to_the_bundle", 1)).ShouldBe(ItemActions.Drop);
        BagRules.Has(ItemActions.Use | ItemActions.Drop, ItemActions.Drop).ShouldBeTrue();
        BagRules.Has(ItemActions.Use | ItemActions.Drop, ItemActions.Equip).ShouldBeFalse();
    }

    [Fact]
    public void Upgrade_is_the_lit_button_only_while_a_refine_service_is_open()
    {
        BagRules.UpgradeLit(ServiceIds.Refine).ShouldBeTrue();
        BagRules.UpgradeLit(ServiceIds.Shop).ShouldBeFalse();
        BagRules.UpgradeLit(ServiceIds.Storage).ShouldBeFalse();
        BagRules.UpgradeLit(null).ShouldBeFalse();
        // The line that says where it works names no place, person or skill: those are content.
        UiText.UpgradeHint.ShouldContain("refine service");
    }

    [Fact]
    public void A_reset_item_asks_before_it_is_used_and_drop_asks_once_for_a_stack_or_a_refined_piece()
    {
        BagRules.UseAsks(Item("tea")).ShouldBeTrue();
        BagRules.UseAsks(Item("bread")).ShouldBeFalse();
        BagRules.UseAsks(null).ShouldBeFalse();
        BagRules.DropAsks(new InventoryEntryRecord(1, "bread", 12)).ShouldBeTrue();
        BagRules.DropAsks(new InventoryEntryRecord(2, "hammer", 1, null, null, 4)).ShouldBeTrue();
        BagRules.DropAsks(new InventoryEntryRecord(3, "hammer", 1)).ShouldBeFalse();   // one plain item is dropped at once
        BagRules.DropAsks(new InventoryEntryRecord(4, "chip", 1)).ShouldBeFalse();
        UiText.DropAsk(UiText.RefinedName("Hammer", 4), 1).ShouldBe("Drop +4 Hammer?");
        UiText.DropAsk("Bread", 12).ShouldBe("Drop Bread x12?");
    }

    // ---- the sheet ----

    [Fact]
    public void The_sheet_says_the_kind_the_weight_the_refine_level_out_of_the_tables_highest_and_who_refined_it()
    {
        var hammer = Item("hammer")!;
        UiText.ItemWeight(UiText.ItemKindLine(hammer.Kind, hammer.WeaponType, hammer.Slots[0]), hammer.Weight).ShouldBe("Weapon · Sword 2h · weight 100");
        UiText.ItemWeight("Material", 0).ShouldBe("Material");   // the bundle gives no weight: nothing is made up
        UiText.ItemWornLine("Weapon · Dagger").ShouldBe("Weapon · Dagger · worn");
        BagSheet.RefinePips(hammer, 4, 7).ShouldBe((true, 7, 4));
        BagSheet.RefinePips(hammer, 0, 7).ShouldBe((true, 7, 0));    // refinable and not refined yet: seven empty pips
        BagSheet.RefinePips(hammer, 9, 7).ShouldBe((true, 7, 7));    // never more pips filled than there are
        BagSheet.RefinePips(hammer, 4, 0).ShouldBe((true, 0, 0));   // no highest level known: the level alone
        BagSheet.RefinePips(Item("hat"), 0, 7).Show.ShouldBeFalse();
        BagSheet.RefinePips(Item("bread"), 0, 7).Show.ShouldBeFalse();
        BagSheet.RefinePips(null, 0, 7).Show.ShouldBeFalse();
        UiText.RefineOf(4, 7).ShouldBe("Refine +4 of 7");
        UiText.RefineOf(4, 0).ShouldBe("Refine +4");
        UiText.RefinedBy("Kiko").ShouldBe("Refined by Kiko");
        UiText.RefinedName("Hammer", 4).ShouldBe("+4 Hammer");
        UiText.RefinedName("Hammer", 0).ShouldBe("Hammer");
    }

    [Fact]
    public void The_stat_lines_are_the_bundles_at_the_entrys_refine_level()
    {
        var lines = new List<ItemCompareLine>();
        BagSheet.StatLines(Item("hammer"), 0, lines);
        lines.Select(l => l.Label + " " + l.Value).ShouldBe([UiText.StatName("atk") + " 36", UiText.StatName("str") + " +1"]);   // DEF is 0 at +0 and max HP is 0: left out
        BagSheet.StatLines(Item("hammer"), 2, lines);
        lines.Select(l => l.Label + " " + l.Value).ShouldBe([UiText.StatName("atk") + " 36", UiText.StatName("str") + " +1", UiText.StatName("def") + " +2"]);
        BagSheet.StatLines(Item("hammer"), 9, lines);
        lines[^1].Value.ShouldBe("+3");   // past the list: the last entry
        lines.ShouldAllBe(l => l.Kind == CompareKind.Same && l.Words.Length == 0);
        BagSheet.StatLines(Item("card"), 0, lines);
        lines.Single().Value.ShouldBe("+5%");
        BagSheet.StatLines(Item("bread"), 0, lines);
        lines.ShouldBeEmpty();
        BagSheet.StatLines(null, 0, lines);
        lines.ShouldBeEmpty();
        // A carried piece is compared with what is worn in its slot.
        var bag = Bag(WeightStates.Normal, Mixed());
        var comparison = ItemCompare.Compare(Item("hammer"), 4, bag, Item, new ItemComparison());
        comparison.Applies.ShouldBeTrue();
        comparison.Worn!.Item.ShouldBe("opener");
        comparison.Lines[0].ShouldBe(new ItemCompareLine(UiText.StatName("atk"), "36", CompareKind.Better, "24 more"));
    }

    [Fact]
    public void The_card_slots_name_the_cards_in_them_and_say_what_fits_an_empty_one()
    {
        string Name(string id) => Item(id)?.Name ?? id;
        var lines = new List<string>();
        BagSheet.CardLines(new InventoryEntryRecord(2, "hammer", 1, null, ["card"]), Item("hammer"), Name, lines);
        lines.ShouldBe(["Card", UiText.CardSlotEmpty(EquipSlots.Weapon)]);
        lines[1].ShouldContain(UiText.SlotName(EquipSlots.Weapon));
        BagSheet.CardLines(new InventoryEntryRecord(2, "hammer", 1), Item("hammer"), Name, lines);
        lines.Count.ShouldBe(2);
        lines.ShouldAllBe(l => l.StartsWith("Empty."));
        BagSheet.CardLines(new InventoryEntryRecord(3, "hat", 1), Item("hat"), Name, lines);
        lines.ShouldBeEmpty();   // no card slot: no block
        BagSheet.CardLines(new InventoryEntryRecord(4, "bread", 1), Item("bread"), Name, lines);
        lines.ShouldBeEmpty();
        UiText.CardSlotEmpty(null).ShouldBe("Empty.");
        UiText.CardSlotsHeading(2).ShouldBe("CARD SLOTS · 2");
        UiText.CardSlotLine(0, "Card").ShouldBe("1. Card");
    }

    // ---- the footer, the layout ----

    [Fact]
    public void The_footer_says_full_in_a_word_and_the_weight_state_in_words()
    {
        BagRules.IsFull(100, 100).ShouldBeTrue();
        BagRules.IsFull(99, 100).ShouldBeFalse();
        BagRules.IsFull(0, 0).ShouldBeFalse();
        UiText.BagCount(19, 100, false).ShouldBe("Bag 19 / 100");
        UiText.BagCount(100, 100, true).ShouldBe("Bag 100 / 100 · Full");
        BagRules.IsHeavy(WeightStates.Normal).ShouldBeFalse();
        BagRules.IsHeavy(WeightStates.Burdened).ShouldBeTrue();
        BagRules.IsHeavy(WeightStates.Overweight).ShouldBeTrue();
        UiText.LoadWords(WeightStates.Normal).ShouldBeEmpty();
        UiText.LoadWords(WeightStates.Burdened).ShouldBe("Heavy: no regeneration");
        UiText.LoadWords(WeightStates.Overweight).ShouldBe("Too heavy to fight");
        foreach (var state in WeightStates.All.Ordered) (BagRules.IsHeavy(state) == (UiText.LoadWords(state).Length > 0)).ShouldBeTrue(state);   // the striped bar never stands without words
        UiText.OutOf(1870, 4046).ShouldBe("1,870 / 4,046");
    }

    [Theory]
    [InlineData(1170, false, 3)]   // 1280x720 at 100%: the doll, the grid and the sheet
    [InlineData(900, false, 3)]
    [InlineData(899, false, 2)]    // a larger scale: the doll becomes a page
    [InlineData(814, true, 2)]     // 844x390: never three on a short screen
    [InlineData(1400, true, 2)]
    [InlineData(599, false, 1)]    // the sheet lies over the page
    [InlineData(349, true, 1)]
    public void The_bag_has_three_columns_two_pages_or_one(double bodyDp, bool shortScreen, int columns) => BagRules.Columns(bodyDp, shortScreen).ShouldBe(columns);

    // ---- the storage ----

    [Fact]
    public void Only_the_move_button_of_the_picked_side_is_lit_and_a_rank_that_may_not_keeps_it_off()
    {
        StorageRules.Lit(StorageSide.None, true, true).ShouldBe((false, false));
        StorageRules.Lit(StorageSide.Bag, true, true).ShouldBe((true, false));
        StorageRules.Lit(StorageSide.Storage, true, true).ShouldBe((false, true));
        StorageRules.Lit(StorageSide.Bag, false, true).ShouldBe((false, false));       // without storage_deposit
        StorageRules.Lit(StorageSide.Storage, true, false).ShouldBe((false, false));   // without storage_items
        foreach (var side in Enum.GetValues<StorageSide>())
            foreach (var put in new[] { false, true })
                foreach (var take in new[] { false, true })
                {
                    var (toStorage, toBag) = StorageRules.Lit(side, put, take);
                    (toStorage && toBag).ShouldBeFalse();
                }
        // Each permission the window greys says why in words, and no two say the same.
        StorageRules.Permissions.Select(UiText.StorageRankNeeded).Distinct().Count().ShouldBe(StorageRules.Permissions.Length);
        StorageRules.RankReason(true, GuildPermissions.StorageItems).ShouldBeEmpty();
        StorageRules.RankReason(false, GuildPermissions.StorageItems).ShouldBe(UiText.StorageRankNeeded(GuildPermissions.StorageItems));
        UiText.StorageMoveIn(14, false).ShouldBe("Move 14 to storage");
        UiText.StorageMoveIn(null, false).ShouldBe("Move to storage");
        UiText.StorageMoveOut(3, false).ShouldBe("Move 3 to bag");
        UiText.StorageMoveIn(14, true).ShouldBe("To storage");
        UiText.StorageMoveOut(null, true).ShouldBe("To bag");
    }

    [Fact]
    public void The_stepper_starts_at_the_whole_stack_stays_inside_it_and_follows_it_when_it_changes()
    {
        var pick = new StorageSelection();
        pick.Any.ShouldBeFalse();
        pick.Pick(StorageSide.Bag, 5, 14);
        (pick.Side, pick.Entry, pick.Max, pick.Chosen).ShouldBe((StorageSide.Bag, 5L, 14, 14));
        pick.Choose(0);
        pick.Chosen.ShouldBe(1);
        pick.Choose(99);
        pick.Chosen.ShouldBe(14);
        pick.Choose(9);
        var version = pick.Version;
        pick.Choose(9);
        pick.Version.ShouldBe(version);   // nothing changed: nothing is redrawn
        pick.Follow(14);
        pick.Version.ShouldBe(version);
        pick.Follow(6);   // another member took some (T-810): the stepper keeps inside the stack
        (pick.Max, pick.Chosen).ShouldBe((6, 6));
        pick.Follow(20);
        (pick.Max, pick.Chosen).ShouldBe((20, 6));
        pick.Follow(null);   // the stack went: the selection lets go
        pick.Any.ShouldBeFalse();
        pick.Pick(StorageSide.Storage, 7, 1);
        (pick.Max, pick.Chosen).ShouldBe((1, 1));
        pick.Pick(StorageSide.Storage, 7, 1);   // a second tap puts it down
        pick.Any.ShouldBeFalse();
        pick.Pick(StorageSide.Storage, 7, 3);
        pick.Pick(StorageSide.Bag, 7, 2);   // the same id on the other side is another entry
        (pick.Side, pick.Max).ShouldBe((StorageSide.Bag, 2));
        var model = new StepperModel(pick.Max);
        model.ToMax();
        model.Value.ShouldBe(2);
    }

    [Theory]
    [InlineData(1170, 570, false, true)]    // 1280x720 at 100%
    [InlineData(814, 316, true, true)]      // 844x390 at 100%
    [InlineData(762, 286, true, true)]      // 780x360 at 100%
    [InlineData(647, 238, true, false)]     // 844x390 at 125%: no height for the move controls between the grids
    [InlineData(520, 400, true, false)]     // no width for three cells across on each side
    [InlineData(690, 570, false, false)]
    [InlineData(736, 400, false, true)]
    [InlineData(735, 400, false, false)]
    public void Both_grids_show_where_each_keeps_three_cells_across_and_one_at_a_time_where_not(double widthDp, double heightDp, bool shortScreen, bool both) =>
        StorageRules.BothGrids(widthDp, heightDp, shortScreen).ShouldBe(both);

    [Fact]
    public void A_refusal_stays_until_the_next_move_or_the_next_storage()
    {
        var book = new StorageBook();
        book.Apply(new StorageMessage(100, 0, []));
        book.Refused(UiText.StorageRefused(StorageReasons.InventoryFull));
        book.Notice.ShouldBe("Your bag is full.");
        var version = book.Version;
        book.Moving();   // the player asked for another move: the words go
        book.Notice.ShouldBeNull();
        book.Version.ShouldBeGreaterThan(version);
        version = book.Version;
        book.Moving();
        book.Version.ShouldBe(version);   // nothing to clear: nothing is redrawn
        book.Refused("x");
        book.Apply(new StorageMessage(100, 0, []));   // a move landed
        book.Notice.ShouldBeNull();
    }

    [Fact]
    public void The_coins_field_takes_whole_amounts_above_zero_up_to_the_largest_the_storage_holds()
    {
        StorageRules.Amount("500").ShouldBe(500);
        StorageRules.Amount(" 1000000000 ").ShouldBe(1_000_000_000);
        StorageRules.Amount("0").ShouldBeNull();
        StorageRules.Amount("-5").ShouldBeNull();
        StorageRules.Amount("1,000").ShouldBeNull();
        StorageRules.Amount("12a").ShouldBeNull();
        StorageRules.Amount(string.Empty).ShouldBeNull();
        StorageRules.Amount(null).ShouldBeNull();
        UiText.StorageCoinsStored(1_000_000_000, "pesos", false).ShouldBe("In storage 1,000,000,000 pesos");
        UiText.StorageCoinsStored(1_000_000_000, "pesos", true).ShouldBe("1,000,000,000 stored");
        UiText.StorageCoinsCarried(1240, "pesos", false).ShouldBe("In bag 1,240 pesos");
        UiText.StorageCaption(false, false, 14, 100).ShouldBe("Storage · shared by your characters 14 / 100");
        UiText.StorageCaption(true, false, 14, 100).ShouldStartWith("Guild storage");
        UiText.StorageCaption(true, true, 14, 100).ShouldBe("Storage 14 / 100");
        UiText.StorageWhere(true, 14).ShouldBe("in your bag: 14");
    }
}
