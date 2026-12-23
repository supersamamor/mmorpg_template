using System;
using System.Collections.Generic;
using Game.Client.Core.Bundle;
using Game.Shared.Protocol;
using Game.Shared.Shop;
using Game.Shared.Vocabulary;

namespace Game.Client.Core.Shop;

/// <summary>The Buy tab's filter chips (T-1046).</summary>
public enum ShopFilter
{
    /// <summary>Everything the shop sells.</summary>
    All,

    /// <summary>What is used up: consumables and ammunition.</summary>
    Supplies,

    /// <summary>What is worn: equipment.</summary>
    Gear,

    /// <summary>The rest: materials, cards and anything else.</summary>
    Other,
}

/// <summary>
/// The Buy tab's filters (T-1046): a client display rule from the item kind the bundle carries (an "Item kinds" term), never from an item id. It only chooses
/// which rows show.
/// </summary>
public static class ShopFilters
{
    /// <summary>The chips, in order.</summary>
    public static readonly IReadOnlyList<ShopFilter> All = new[] { ShopFilter.All, ShopFilter.Supplies, ShopFilter.Gear, ShopFilter.Other };

    /// <summary>The chip an item of <paramref name="kind"/> is listed under (besides All).</summary>
    public static ShopFilter Of(string? kind) => kind switch
    {
        ItemKinds.Consumable or ItemKinds.Ammo => ShopFilter.Supplies,
        ItemKinds.Equip => ShopFilter.Gear,
        _ => ShopFilter.Other,
    };

    /// <summary>True when an item of <paramref name="kind"/> shows under <paramref name="filter"/>.</summary>
    public static bool Shows(ShopFilter filter, string? kind) => filter == ShopFilter.All || Of(kind) == filter;

    /// <summary>Fills <paramref name="into"/> (cleared first) with the stock <paramref name="filter"/> shows, in the shop's order.</summary>
    public static void Fill(IReadOnlyList<ShopStockRecord> stock, DisplayBundle bundle, ShopFilter filter, List<ShopStockRecord> into)
    {
        into.Clear();
        for (var i = 0; i < stock.Count; i++)
            if (Shows(filter, bundle.Item(stock[i].Item)?.Kind)) into.Add(stock[i]);
    }
}

/// <summary>What the sheet says before the press when the client can tell a purchase would be refused (T-1046).</summary>
public enum ShopHint
{
    /// <summary>Nothing stands in the way that the client knows of.</summary>
    None,

    /// <summary>The balance does not cover the total: Buy is off.</summary>
    CannotAfford,

    /// <summary>The bag has no free entry and holds no stack the item would join: Buy is off.</summary>
    BagFull,

    /// <summary>The purchase may weigh more than the bag carries. A hint only: Buy stays on and the server decides.</summary>
    TooHeavy,
}

/// <summary>
/// The shop sheet's previews (T-1046): what the stepper may go up to, whether a card's price is out of reach, and the hints shown before the press. Display
/// only: the totals are <see cref="ShopRules"/>' (the server's own guard), every trade is the server's to price and to refuse, and nothing here is sent.
/// </summary>
public static class ShopPreview
{
    /// <summary>True when the balance does not cover one unit: the card gets its "Short" tag.</summary>
    public static bool IsShort(long price, long balance) => price > balance;

    /// <summary>
    /// The most the Buy stepper goes to: the shop's limit for one purchase, and never more than the balance covers. 0 when it does not cover one (the stepper
    /// stays at 1 and Buy is off).
    /// </summary>
    public static int MaxBuy(int shopLimit, long price, long balance)
    {
        var limit = Math.Max(1, shopLimit);
        if (price <= 0) return limit;
        var affordable = balance / price;
        return (int)Math.Max(0, Math.Min(limit, affordable));
    }

    /// <summary>The most the Sell stepper goes to: the carried count of the picked entry.</summary>
    public static int MaxSell(int carried) => Math.Max(0, carried);

    /// <summary>What is left after buying, or null when the total does not fit a number or the balance does not cover it.</summary>
    public static long? AfterBuy(long balance, long? total) => total is { } sum && sum <= balance ? balance - sum : null;

    /// <summary>The balance after selling, or null when the total does not fit a number.</summary>
    public static long? AfterSell(long balance, long? total) => total is { } sum && balance <= long.MaxValue - sum ? balance + sum : null;

    /// <summary>How much the balance is short of the total (0 when it covers it).</summary>
    public static long ShortBy(long balance, long? total) => total is { } sum && sum > balance ? sum - balance : 0;

    /// <summary>
    /// True when a purchase needs a new entry and the bag has none free: the bag's entry count against its size, unless the item stacks (every kind but
    /// equipment does, the rule the bag shows) and the bag already carries some of it.
    /// </summary>
    public static bool BagFull(int entries, int slots, string? kind, int carried) =>
        slots > 0 && entries >= slots && !(kind != ItemKinds.Equip && carried > 0);

    /// <summary>
    /// True when the purchase would weigh more than the bag carries, by the weights the bundle shows. The client's weight view is the server's last message and
    /// the bundle's base weights, so this is a hint: Buy stays on. An item with no weight stated never hints.
    /// </summary>
    public static bool TooHeavy(int itemWeight, int quantity, int bagWeight, int weightLimit) =>
        itemWeight > 0 && weightLimit > 0 && (long)bagWeight + (long)itemWeight * Math.Max(1, quantity) > weightLimit;

    /// <summary>The hint for a purchase: cannot afford first, then a full bag, then too heavy.</summary>
    public static ShopHint BuyHint(long balance, long? total, int entries, int slots, string? kind, int carried, int itemWeight, int quantity, int bagWeight, int weightLimit)
    {
        if (total is null || ShortBy(balance, total) > 0) return ShopHint.CannotAfford;
        if (BagFull(entries, slots, kind, carried)) return ShopHint.BagFull;
        return TooHeavy(itemWeight, quantity, bagWeight, weightLimit) ? ShopHint.TooHeavy : ShopHint.None;
    }

    /// <summary>True when the hint turns the Buy button off. Too heavy does not: the client's weights may be out of date.</summary>
    public static bool BlocksBuy(ShopHint hint) => hint is ShopHint.CannotAfford or ShopHint.BagFull;
}
