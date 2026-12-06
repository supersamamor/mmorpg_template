using Game.Shared.Definitions;
using Game.Shared.Shop;

namespace Game.Content.Validation.Rules;

/// <summary>
/// Shops (T-603): every shop sells at least one item, lists no item twice, and prices every item it lists from 1 to <see cref="ShopRules.MaxUnitPrice"/> (the stock's own
/// <c>price</c>, else the item's <c>buy_price</c>). Unknown items are the reference rule's. A dialogue's <c>shop_id</c> is checked by the dialogue and reference rules.
/// <para><b>The arbitrage guard</b> (T-1009). The stats <c>shop_buy_mod</c> and <c>shop_sell_mod</c> change what a character pays and is paid, within the bounds of
/// <c>balance.yaml</c> <c>shop</c>. For every item a shop sells, the lowest price anyone can pay for it (at <c>buy_mod_min</c>, rounded up) must not be below the highest
/// price a shop pays for it (the item's <c>sell_price</c> at <c>sell_mod_max</c>, rounded down): otherwise buying and selling it back would make currency. Reported on the
/// stock row, naming the item and the shop. With both bounds at 0 this is the plain rule that a shop does not sell below the sell price.</para>
/// </summary>
public sealed class ShopRule : IValidationRule
{
    /// <inheritdoc />
    public string Name => "shops";

    /// <inheritdoc />
    public void Validate(ValidationContext context)
    {
        var db = context.Database;
        foreach (var shop in db.Shops.All)
        {
            if (shop.Stock.Count == 0) context.Error(shop.Id, "stock", ValidationCodes.ShopInvalid, $"{shop.Id} sells nothing");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < shop.Stock.Count; i++)
            {
                var row = shop.Stock[i];
                var path = $"stock[{i}]";
                if (!seen.Add(row.ItemId)) context.Error(shop.Id, path + ".item_id", ValidationCodes.ShopInvalid, $"{shop.Id} lists {row.ItemId} twice");
                Arbitrage(context, shop, row, path);
                if (row.Price is { } own)
                {
                    if (own < 1 || own > ShopRules.MaxUnitPrice)
                        context.Error(shop.Id, path + ".price", ValidationCodes.ShopInvalid, $"price must be from 1 to {ShopRules.MaxUnitPrice}");
                }
                else if (db.Items.TryGet(row.ItemId, out var item) && (item.BuyPrice < 1 || item.BuyPrice > ShopRules.MaxUnitPrice))
                    context.Error(shop.Id, path + ".price", ValidationCodes.ShopInvalid,
                        $"{row.ItemId} has no usable buy_price ({item.BuyPrice}); give the stock row a price from 1 to {ShopRules.MaxUnitPrice}");
            }
        }
    }

    private static void Arbitrage(ValidationContext context, ShopDef shop, ShopStockDef row, string path)
    {
        var db = context.Database;
        var bounds = db.Balance.Shop;
        if (!BoundsUsable(bounds) || !db.Items.TryGet(row.ItemId, out var item) || item.Kind == ItemKind.Quest || item.SellPrice < 1) return;
        var price = row.Price ?? item.BuyPrice;
        if (price < 1 || price > ShopRules.MaxUnitPrice || ShopRules.ArbitrageFree(price, item.SellPrice, bounds)) return;
        context.Error(shop.Id, path + (row.Price is null ? ".item_id" : ".price"), ValidationCodes.ShopInvalid,
            $"{shop.Id} sells {row.ItemId} at {price}, which the strongest discount (balance.yaml shop.buy_mod_min {bounds.BuyModMin}) makes {ShopRules.LowestBuyPrice(price, bounds)}: "
            + $"below the {ShopRules.HighestSellPrice(item.SellPrice, bounds)} a shop pays for it at the best sell bonus (sell_price {item.SellPrice}, shop.sell_mod_max {bounds.SellModMax}). "
            + "Buying it and selling it back would make currency: raise the price, lower the sell_price, or narrow the bounds");
    }

    /// <summary>Bounds the balance rule reports are not used to price anything here (one error for one mistake).</summary>
    private static bool BoundsUsable(ShopBalanceDef s) =>
        s.BuyModMin is >= ShopRules.MinModPercent and <= 0 && s.SellModMin is >= ShopRules.MinModPercent and <= 0
        && s.BuyModMax is >= 0 and <= ShopRules.MaxModPercent && s.SellModMax is >= 0 and <= ShopRules.MaxModPercent;
}
