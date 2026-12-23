using System;
using System.Collections.Generic;
using Game.Client.Core.Bundle;
using Game.Client.Core.Ui.Kit;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Client.Core.Items;

/// <summary>The kind tabs of the bag and the storage window (T-1046), from the bundle's item kind.</summary>
public enum BagTab
{
    /// <summary>Everything.</summary>
    All,

    /// <summary>Equipment.</summary>
    Gear,

    /// <summary>Consumables and ammunition.</summary>
    Supplies,

    /// <summary>Materials, quest items and every kind without a tab of its own.</summary>
    Materials,

    /// <summary>Cards.</summary>
    Cards,
}

/// <summary>Which tab lists which item kind, and how many entries each tab holds (T-1046). Display only.</summary>
public static class BagTabs
{
    /// <summary>The tabs, in order.</summary>
    public static readonly IReadOnlyList<BagTab> All = new[] { BagTab.All, BagTab.Gear, BagTab.Supplies, BagTab.Materials, BagTab.Cards };

    /// <summary>The tab an item of <paramref name="kind"/> is listed under (besides All). A kind without a tab of its own is with the materials, so nothing is ever hidden.</summary>
    public static BagTab Of(string? kind) => kind switch
    {
        ItemKinds.Equip => BagTab.Gear,
        ItemKinds.Consumable or ItemKinds.Ammo => BagTab.Supplies,
        ItemKinds.Card => BagTab.Cards,
        _ => BagTab.Materials,
    };

    /// <summary>True when an item of <paramref name="kind"/> shows under <paramref name="tab"/>.</summary>
    public static bool Shows(BagTab tab, string? kind) => tab == BagTab.All || Of(kind) == tab;

    /// <summary>
    /// Counts the entries that are not worn into <paramref name="into"/> (one number per tab, in <see cref="All"/>'s order). <paramref name="add"/> keeps what
    /// is there (a second list: the storage and the bag together); <paramref name="offeredOnly"/> leaves out what cannot be traded.
    /// </summary>
    public static void Count(IReadOnlyList<InventoryEntryRecord> entries, Func<string, ItemDisplay?> items, int[] into, bool add = false, bool offeredOnly = false)
    {
        if (!add) Array.Clear(into, 0, into.Length);
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry.Slot is not null) continue;
            var item = items(entry.Item);
            if (offeredOnly && item is { Tradeable: false }) continue;
            into[(int)BagTab.All]++;
            into[(int)Of(item?.Kind)]++;
        }
    }
}

/// <summary>The cells of the bag's grid and the storage's two grids (T-1046), from the server's entries and the bundle.</summary>
public static class BagCells
{
    /// <summary>One entry as a cell: its count (a stack), its refine level, the cannot-trade mark from the bundle, and whether it is the picked one.</summary>
    public static ItemCellView Cell(InventoryEntryRecord entry, ItemDisplay? item, bool selected, string? name = null) => new ItemCellView
    {
        IconKey = item?.Icon, Name = name ?? item?.Name ?? entry.Item, Count = entry.Quantity, Refine = entry.Refine, Worn = entry.Slot is not null,
        NoTrade = item is { Tradeable: false }, Selected = selected,
    };

    /// <summary>
    /// Fills <paramref name="cells"/> and <paramref name="ids"/> (both cleared first) with the entries that are not worn and that <paramref name="tab"/> shows, in
    /// the server's order. <paramref name="offeredOnly"/> leaves out what cannot be traded (the bag's side of a storage: the server would refuse it).
    /// </summary>
    public static void Fill(IReadOnlyList<InventoryEntryRecord> entries, Func<string, ItemDisplay?> items, BagTab tab, long? selected, List<ItemCellView> cells, List<long> ids,
        bool offeredOnly = false)
    {
        cells.Clear();
        ids.Clear();
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry.Slot is not null) continue;
            var item = items(entry.Item);
            if (offeredOnly && item is { Tradeable: false }) continue;
            if (!BagTabs.Shows(tab, item?.Kind)) continue;
            cells.Add(Cell(entry, item, selected == entry.Id));
            ids.Add(entry.Id);
        }
    }
}

/// <summary>One equipment slot of the bag's doll (T-1046): what is worn there, or nothing (drawn as a dashed cell: a shape, not a colour).</summary>
public struct DollSlotView : IEquatable<DollSlotView>
{
    /// <summary>The "Equipment slots" term.</summary>
    public string Slot;

    /// <summary>The worn entry's id; 0 for an empty slot.</summary>
    public long Entry;

    /// <summary>The worn item's icon key, or null.</summary>
    public string? IconKey;

    /// <summary>The worn item's name (the icon's letter fallback), or null.</summary>
    public string? Name;

    /// <summary>The worn item's refine level.</summary>
    public int Refine;

    /// <summary>True when something is worn there.</summary>
    public bool Worn;

    /// <summary>True for the picked slot: a ring and a tick.</summary>
    public bool Selected;

    /// <inheritdoc />
    public bool Equals(DollSlotView other) =>
        Slot == other.Slot && Entry == other.Entry && IconKey == other.IconKey && Name == other.Name && Refine == other.Refine && Worn == other.Worn && Selected == other.Selected;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is DollSlotView other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => (Slot, Entry, IconKey, Name, Refine, Worn, Selected).GetHashCode();
}

/// <summary>The bag's doll (T-1046): the equipment slots in the vocabulary's order, each with what is worn there.</summary>
public static class BagDoll
{
    /// <summary>Fills <paramref name="into"/> (cleared first) with one view per "Equipment slots" term and returns how many are worn.</summary>
    public static int Fill(InventoryView inventory, Func<string, ItemDisplay?> items, List<DollSlotView> into)
    {
        into.Clear();
        var worn = 0;
        var slots = EquipSlots.All.Ordered;
        for (var i = 0; i < slots.Count; i++)
        {
            var entry = inventory.InSlot(slots[i]);
            if (entry is null)
            {
                into.Add(new DollSlotView { Slot = slots[i] });
                continue;
            }
            var item = items(entry.Item);
            worn++;
            into.Add(new DollSlotView
            {
                Slot = slots[i], Entry = entry.Id, IconKey = item?.Icon, Name = item?.Name ?? entry.Item, Refine = entry.Refine, Worn = true, Selected = inventory.Selected == entry.Id,
            });
        }
        return worn;
    }

    /// <summary>The marks of a slot: every state that is not the plain worn one has a mark that is not a colour.</summary>
    public static IReadOnlyList<KitMark> Marks(DollSlotView slot)
    {
        var marks = new List<KitMark>();
        if (!slot.Worn) marks.Add(KitMark.DashedFrame);
        if (slot.Refine > 0) marks.Add(KitMark.RefineNumber);
        if (slot.Selected)
        {
            marks.Add(KitMark.Ring);
            marks.Add(KitMark.Tick);
        }
        return marks;
    }
}

/// <summary>What the bag's item sheet says about the picked entry (T-1046): facts from the bundle and the entry. Display only.</summary>
public static class BagSheet
{
    /// <summary>
    /// The refine line's pips: how many (the table's highest level) and how many are filled. <c>Count</c> is 0 when the bundle gives no highest level: the line
    /// then says the level alone. Nothing is shown for an item that cannot be refined and has no level.
    /// </summary>
    public static (bool Show, int Count, int On) RefinePips(ItemDisplay? item, int refine, int maxLevel)
    {
        var show = refine > 0 || item is { Kind: ItemKinds.Equip, Refinable: true };
        if (!show) return (false, 0, 0);
        var count = Math.Max(0, maxLevel);
        return (true, count, Math.Min(Math.Max(refine, 0), count));
    }

    /// <summary>
    /// The stat lines of a piece that is not compared with another (a worn piece, a card): the weapon's attack, then every modifier at the entry's refine level.
    /// A line that is 0 is left out. Each is "the same": no arrow and no words.
    /// </summary>
    public static void StatLines(ItemDisplay? item, int refine, List<ItemCompareLine> into)
    {
        into.Clear();
        if (item is null) return;
        if (item.WeaponAttack != 0) into.Add(new ItemCompareLine(UiText.StatName("atk"), UiText.Grouped(item.WeaponAttack), CompareKind.Same, string.Empty));
        foreach (var line in item.Modifiers)
        {
            var amount = line.AmountAt(refine);
            if (amount == 0) continue;
            into.Add(new ItemCompareLine(UiText.StatName(line.Stat), UiText.ModifierValue(line.Op, amount), CompareKind.Same, string.Empty));
        }
    }

    /// <summary>
    /// The card slots of a piece of equipment, one line each: the card in it by name, or that it is empty and what fits (a card for the slot the piece takes, as
    /// far as the bundle says). Empty for an item with no card slot.
    /// </summary>
    public static void CardLines(InventoryEntryRecord entry, ItemDisplay? item, Func<string, string> nameOf, List<string> into)
    {
        into.Clear();
        if (item is not { Kind: ItemKinds.Equip } || item.CardSlots <= 0) return;
        var fits = item.Slots.Count > 0 ? item.Slots[0] : null;
        for (var i = 0; i < Math.Max(item.CardSlots, entry.CardCount); i++)
            into.Add(i < entry.CardCount ? nameOf(entry.Cards![i]) : UiText.CardSlotEmpty(fits));
    }
}

/// <summary>The bag's rules of display (T-1046): which actions an entry offers, when a press asks first, and how the panel is laid out. The server decides every action.</summary>
public static class BagRules
{
    /// <summary>The actions of an entry: <see cref="InventoryView.ActionsFor"/>, by kind and whether it is worn.</summary>
    public static ItemActions Actions(InventoryEntryRecord entry, ItemDisplay? item) => InventoryView.ActionsFor(entry, item);

    /// <summary>True when <paramref name="actions"/> has <paramref name="action"/>.</summary>
    public static bool Has(ItemActions actions, ItemActions action) => (actions & action) != 0;

    /// <summary>Drop asks once for a stack or a refined piece; one plain item is dropped at once.</summary>
    public static bool DropAsks(InventoryEntryRecord entry) => entry.Quantity > 1 || entry.Refine > 0;

    /// <summary>Use asks first for an item the bundle marks <c>confirm_use</c> (a reset).</summary>
    public static bool UseAsks(ItemDisplay? item) => item is { ConfirmUse: true };

    /// <summary>
    /// True while a refine service is open: Upgrade is the lit button then. Without one the button stays (the server may allow it: whether a service is needed is
    /// its own setting) and a line says where upgrading works.
    /// </summary>
    public static bool UpgradeLit(string? openService) => string.Equals(openService, ServiceIds.Refine, StringComparison.Ordinal);

    /// <summary>The word "Full" shows beside the count when no entry is free.</summary>
    public static bool IsFull(int count, int slots) => slots > 0 && count >= slots;

    /// <summary>The weight bar is the striped one while the server's weight state limits anything.</summary>
    public static bool IsHeavy(string load) => load == WeightStates.Burdened || load == WeightStates.Overweight;

    /// <summary>
    /// How the bag is laid out: 3 is the doll, the grid and the sheet side by side; 2 is the grid or the doll (two pages, switched in the title bar) beside the
    /// sheet; 1 is one page with the sheet lying over it while something is picked. A short screen never has three: the doll has no height there.
    /// </summary>
    public static int Columns(double bodyWidthDp, bool shortScreen) => Math.Min(KitRules.Columns(bodyWidthDp, 3), shortScreen ? 2 : 3);
}
