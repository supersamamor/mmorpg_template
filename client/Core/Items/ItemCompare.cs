using System;
using System.Collections.Generic;
using Game.Client.Core.Bundle;
using Game.Client.Core.Ui.Kit;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Client.Core.Items;

/// <summary>One line of "Compared with what you wear" (T-1046).</summary>
/// <param name="Label">What is compared: a stat's short name, "Card slots", "Refine".</param>
/// <param name="Value">The offered item's value as written (<c>36</c>, <c>+1</c>, <c>+5%</c>, <c>+0</c>).</param>
/// <param name="Kind">More than worn, less, or the same.</param>
/// <param name="Words">The difference in words (<c>24 more</c>, <c>yours is +2</c>, <c>same</c>).</param>
public readonly record struct ItemCompareLine(string Label, string Value, CompareKind Kind, string Words);

/// <summary>The comparison of an offered piece of equipment with the piece worn in the slot it would take (T-1046).</summary>
public sealed class ItemComparison
{
    /// <summary>True for equipment: only then is there a comparison.</summary>
    public bool Applies { get; internal set; }

    /// <summary>The slot compared with: the first slot the item takes.</summary>
    public string? Slot { get; internal set; }

    /// <summary>True when the item's kind has more than one slot (accessories): the heading says which one was compared.</summary>
    public bool NamesSlot { get; internal set; }

    /// <summary>The worn entry, or null when the slot is empty.</summary>
    public InventoryEntryRecord? Worn { get; internal set; }

    /// <summary>The lines: one per stat that either piece has, then card slots, then the refine level.</summary>
    public List<ItemCompareLine> Lines { get; } = new();
}

/// <summary>
/// "Compared with what you wear" (T-1046, ARCHITECTURE §7.4 "Shop"): pure, from the display bundle's lines for the two items (weapon attack, modifiers at each
/// refine level, card slots) and the worn entry's refine level. It computes display differences only: nothing is decided by it, and what the server applies may
/// differ by what the bundle does not carry (cards, set bonuses, job limits).
/// </summary>
public static class ItemCompare
{
    /// <summary>
    /// Compares <paramref name="offered"/> (as sold: refine level <paramref name="offeredRefine"/>, usually 0) with what <paramref name="inventory"/> wears in the
    /// first slot the item takes. Fills and returns <paramref name="into"/>; for an item that is not equipment <see cref="ItemComparison.Applies"/> is false.
    /// </summary>
    public static ItemComparison Compare(ItemDisplay? offered, int offeredRefine, InventoryView inventory, Func<string, ItemDisplay?> items, ItemComparison into)
    {
        into.Lines.Clear();
        into.Applies = offered is { Kind: ItemKinds.Equip } && offered.Slots.Count > 0;
        into.Slot = null;
        into.Worn = null;
        into.NamesSlot = false;
        if (!into.Applies || offered is null) return into;
        into.Slot = offered.Slots[0];
        into.NamesSlot = offered.Slots.Count > 1;
        into.Worn = inventory.InSlot(into.Slot);
        var worn = into.Worn is null ? null : items(into.Worn.Item);
        var wornRefine = into.Worn?.Refine ?? 0;
        Fill(offered, offeredRefine, worn, wornRefine, into.Lines);
        return into;
    }

    /// <summary>The lines for two pieces; <paramref name="worn"/> null compares with nothing (every number the offered piece has is "more").</summary>
    public static void Fill(ItemDisplay offered, int offeredRefine, ItemDisplay? worn, int wornRefine, List<ItemCompareLine> into)
    {
        into.Clear();
        if (offered.WeaponAttack != 0 || (worn?.WeaponAttack ?? 0) != 0)
            into.Add(Line(UiText.StatName("atk"), UiText.Grouped(offered.WeaponAttack), offered.WeaponAttack, worn?.WeaponAttack ?? 0, false));
        // One line per stat and kind of change that either piece has, the offered piece's first, in the bundle's order.
        foreach (var line in offered.Modifiers)
        {
            var mine = line.AmountAt(offeredRefine);
            var theirs = Amount(worn, line.Stat, line.Op, wornRefine);
            if (mine == 0 && theirs == 0) continue;
            into.Add(Line(UiText.StatName(line.Stat), UiText.ModifierValue(line.Op, mine), mine, theirs, line.Op == "percent"));
        }
        if (worn is not null)
            foreach (var line in worn.Modifiers)
            {
                if (Has(offered, line.Stat, line.Op)) continue;
                var theirs = line.AmountAt(wornRefine);
                if (theirs == 0) continue;
                into.Add(Line(UiText.StatName(line.Stat), UiText.ModifierValue(line.Op, 0), 0, theirs, line.Op == "percent"));
            }
        if (offered.CardSlots != 0 || (worn?.CardSlots ?? 0) != 0)
            into.Add(Line(UiText.CompareCardSlots, UiText.Grouped(offered.CardSlots), offered.CardSlots, worn?.CardSlots ?? 0, false));
        if (offered.Refinable || offeredRefine != 0 || wornRefine != 0)
        {
            var kind = KindOf(offeredRefine, wornRefine);
            into.Add(new ItemCompareLine(UiText.CompareRefine, UiText.RefineMark(offeredRefine), kind, UiText.CompareWords(kind, offeredRefine - wornRefine, false, true, wornRefine)));
        }
    }

    private static ItemCompareLine Line(string label, string value, long mine, long theirs, bool percent)
    {
        var kind = KindOf(mine, theirs);
        return new ItemCompareLine(label, value, kind, UiText.CompareWords(kind, mine - theirs, percent, false, 0));
    }

    private static CompareKind KindOf(long mine, long theirs) => mine > theirs ? CompareKind.Better : mine < theirs ? CompareKind.Worse : CompareKind.Same;

    private static bool Has(ItemDisplay item, string stat, string op)
    {
        foreach (var line in item.Modifiers)
            if (line.Stat == stat && line.Op == op) return true;
        return false;
    }

    private static long Amount(ItemDisplay? item, string stat, string op, int refine)
    {
        if (item is null) return 0;
        foreach (var line in item.Modifiers)
            if (line.Stat == stat && line.Op == op) return line.AmountAt(refine);
        return 0;
    }
}
