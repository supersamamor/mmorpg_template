using Game.Content.Registry;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Shop;

namespace Game.Server.World.Inventory;

/// <summary>
/// The shops the inventory system trades with (T-603): each shop's stock with its prices resolved (the stock's own price, else the item's <c>buy_price</c>), the buy limit
/// and the talking range. Immutable after construction, so shared by every instance. Prices exist only here: the client is told them in the <c>shop</c> message and never
/// sends one. T-1009: a character's <c>shop_buy_mod</c> and <c>shop_sell_mod</c> change what it pays and is paid, within the bounds of <c>balance.yaml</c> <c>shop</c>
/// (<see cref="ShopRules.BuyPrice"/>, <see cref="ShopRules.SellPrice"/>); the prices here are the ones at 0.
/// </summary>
public sealed class ShopContent
{
    private readonly Dictionary<string, Shop> _shops = new(StringComparer.Ordinal);

    /// <summary>
    /// Creates shop content. Throws <see cref="ArgumentException"/> for a shop that lists an unknown item, lists one twice or has a price outside 1 to
    /// <see cref="ShopRules.MaxUnitPrice"/> or, when <c>shop.buy_mod_min</c> or <c>shop.sell_mod_max</c> is not 0, sells an item for less at the strongest discount than shops pay for it at the best sell bonus (T-1009,
    /// the arbitrage guard),
    /// and <see cref="ArgumentOutOfRangeException"/> for a buy limit below 1 or price bounds out of range (the validator reports these first; this is the boot backstop).
    /// </summary>
    public ShopContent(IEnumerable<ShopDef> shops, IReadOnlyDictionary<string, ItemDef> items, ShopBalanceDef balance, int talkRange)
    {
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(balance);
        if (balance.MaxBuyQuantity < 1) throw new ArgumentOutOfRangeException(nameof(balance), "shop.max_buy_quantity must be at least 1.");
        if (balance.BuyModMin is < ShopRules.MinModPercent or > 0 || balance.SellModMin is < ShopRules.MinModPercent or > 0
            || balance.BuyModMax is < 0 or > ShopRules.MaxModPercent || balance.SellModMax is < 0 or > ShopRules.MaxModPercent)
            throw new ArgumentOutOfRangeException(nameof(balance), $"shop.*_mod_min must be from {ShopRules.MinModPercent} to 0 and shop.*_mod_max from 0 to {ShopRules.MaxModPercent}.");
        Bounds = balance;
        MaxBuyQuantity = balance.MaxBuyQuantity;
        SellPrices = items.Values.Where(i => i.Kind != ItemKind.Quest && i.SellPrice >= 1).OrderBy(i => i.Id, StringComparer.Ordinal)
            .Select(i => new ShopStockRecord(i.Id, i.SellPrice)).ToList();
        TalkRange = talkRange;
        foreach (var def in shops)
        {
            var stock = new List<ShopStockRecord>(def.Stock.Count);
            var prices = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var row in def.Stock)
            {
                if (!items.TryGetValue(row.ItemId, out var item)) throw new ArgumentException($"{def.Id} sells unknown item '{row.ItemId}'.", nameof(shops));
                var price = row.Price ?? item.BuyPrice;
                if (price < 1 || price > ShopRules.MaxUnitPrice) throw new ArgumentException($"{def.Id}: the price of {row.ItemId} must be from 1 to {ShopRules.MaxUnitPrice}.", nameof(shops));
                if (!prices.TryAdd(row.ItemId, price)) throw new ArgumentException($"{def.Id} lists {row.ItemId} twice.", nameof(shops));
                // T-1009: only where the two stats can move a price at all. With both bounds at 0 nothing here changed, and what a shop may sell at is the validator's rule alone.
                if ((balance.BuyModMin != 0 || balance.SellModMax != 0) && item.Kind != ItemKind.Quest && !ShopRules.ArbitrageFree(price, item.SellPrice, balance))
                    throw new ArgumentException($"{def.Id} sells {row.ItemId} for as little as {ShopRules.LowestBuyPrice(price, balance)}, below the {ShopRules.HighestSellPrice(item.SellPrice, balance)} a shop pays for it at most.", nameof(shops));
                stock.Add(new ShopStockRecord(row.ItemId, price));
            }
            _shops.Add(def.Id, new Shop(def.Id, stock, prices));
        }
    }

    /// <summary>The shops of a loaded database.</summary>
    public static ShopContent From(ContentDatabase content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new ShopContent(content.Shops.All, content.Items.All.ToDictionary(i => i.Id, StringComparer.Ordinal), content.Balance.Shop, content.Balance.Dialogue.TalkRange);
    }

    /// <summary>The <c>shop</c> section of <c>balance.yaml</c>: the bounds of <c>shop_buy_mod</c> and <c>shop_sell_mod</c> (T-1009).</summary>
    public ShopBalanceDef Bounds { get; }

    /// <summary>
    /// <paramref name="shop"/>'s stock as a character with <paramref name="buyMod"/> (<c>shop_buy_mod</c>) is charged for it (T-1009): the shared list at 0, else a
    /// new one with every price through <see cref="ShopRules.BuyPrice"/>.
    /// </summary>
    public IReadOnlyList<ShopStockRecord> StockFor(Shop shop, double buyMod)
    {
        ArgumentNullException.ThrowIfNull(shop);
        if (buyMod == 0) return shop.Stock;
        var list = new List<ShopStockRecord>(shop.Stock.Count);
        foreach (var row in shop.Stock) list.Add(new ShopStockRecord(row.Item, ShopRules.BuyPrice(row.Price, buyMod, Bounds)));
        return list;
    }

    /// <summary>
    /// What a shop pays a character with <paramref name="sellMod"/> (<c>shop_sell_mod</c>) per unit (T-1009): <see cref="SellPrices"/> at 0, else a new list with
    /// every price through <see cref="ShopRules.SellPrice"/>.
    /// </summary>
    public IReadOnlyList<ShopStockRecord> SellPricesFor(double sellMod)
    {
        if (sellMod == 0) return SellPrices;
        var list = new List<ShopStockRecord>(SellPrices.Count);
        foreach (var row in SellPrices) list.Add(new ShopStockRecord(row.Item, ShopRules.SellPrice(row.Price, sellMod, Bounds)));
        return list;
    }

    /// <summary>Most units one <c>shop_buy</c> may ask for (<c>shop.max_buy_quantity</c>).</summary>
    public int MaxBuyQuantity { get; }

    /// <summary>What a shop pays per unit for every item it buys, by item id: items with a sell price, quest items excluded. The same for every shop.</summary>
    public IReadOnlyList<ShopStockRecord> SellPrices { get; }

    /// <summary>How close the player must stay to the shop's NPC (<c>dialogue.talk_range</c>, Chebyshev).</summary>
    public int TalkRange { get; }

    /// <summary>Finds a shop.</summary>
    public bool TryGet(string id, out Shop shop) => _shops.TryGetValue(id, out shop!);

    /// <summary>A shop with its stock priced.</summary>
    /// <param name="Id">Shop id.</param>
    /// <param name="Stock">What it sells, in display order, with the price per unit.</param>
    /// <param name="Prices">Price per unit by item id.</param>
    public sealed record Shop(string Id, IReadOnlyList<ShopStockRecord> Stock, IReadOnlyDictionary<string, long> Prices);
}
