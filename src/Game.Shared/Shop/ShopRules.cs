using Game.Shared.Definitions;

namespace Game.Shared.Shop
{
    /// <summary>
    /// The pure arithmetic of buying and selling (T-603): totals and balances that never wrap around. Prices come from server data only; this is the one place a
    /// quantity meets a price, so the overflow guard lives here (hard rule 10: a transaction that cannot be exact does not happen).
    /// </summary>
    public static class ShopRules
    {
        /// <summary>The highest unit price content may set (one thousand million); a validated price times <c>max_buy_quantity</c> then stays far inside <see cref="long"/>.</summary>
        public const long MaxUnitPrice = 1_000_000_000L;

        /// <summary>The highest bound <c>shop.buy_mod_max</c> and <c>shop.sell_mod_max</c> may have, in percent points: ten times the price.</summary>
        public const int MaxModPercent = 900;

        /// <summary>The lowest bound <c>shop.buy_mod_min</c> and <c>shop.sell_mod_min</c> may have, in percent points: a hundredth of the price.</summary>
        public const int MinModPercent = -99;

        private const decimal Whole = 100m;

        /// <summary>
        /// What a character with <paramref name="buyMod"/> (the stat <c>shop_buy_mod</c>, percent points) pays a shop per unit of an item
        /// priced <paramref name="unitPrice"/> (T-1009): the price × (100 + the stat within <c>buy_mod_min</c> .. <c>buy_mod_max</c>) / 100,
        /// <b>rounded up</b>, never below 1 and never above <see cref="MaxUnitPrice"/>. Exactly the price at 0. A price below 1 stays as it is
        /// (nothing is for sale at it).
        /// </summary>
        public static long BuyPrice(long unitPrice, double buyMod, ShopBalanceDef bounds)
        {
            if (bounds == null) throw new System.ArgumentNullException(nameof(bounds));
            if (unitPrice < 1) return unitPrice;
            var mod = Bounded(buyMod, bounds.BuyModMin, bounds.BuyModMax);
            if (mod == 0m) return unitPrice;
            var price = System.Math.Ceiling(System.Math.Min(unitPrice, MaxUnitPrice) * (Whole + mod) / Whole);
            return (long)System.Math.Min(System.Math.Max(price, 1m), MaxUnitPrice);
        }

        /// <summary>
        /// What a shop pays a character with <paramref name="sellMod"/> (the stat <c>shop_sell_mod</c>, percent points) per unit of an item
        /// whose <c>sell_price</c> is <paramref name="unitPrice"/> (T-1009): the price × (100 + the stat within <c>sell_mod_min</c> ..
        /// <c>sell_mod_max</c>) / 100, <b>rounded down</b>, never below 1 (an item a shop takes stays worth something) and never above
        /// <see cref="MaxUnitPrice"/>. Exactly the price at 0. A price below 1 stays as it is (the item is not sellable).
        /// </summary>
        public static long SellPrice(long unitPrice, double sellMod, ShopBalanceDef bounds)
        {
            if (bounds == null) throw new System.ArgumentNullException(nameof(bounds));
            if (unitPrice < 1) return unitPrice;
            var mod = Bounded(sellMod, bounds.SellModMin, bounds.SellModMax);
            if (mod == 0m) return unitPrice;
            var price = System.Math.Floor(System.Math.Min(unitPrice, MaxUnitPrice) * (Whole + mod) / Whole);
            return (long)System.Math.Min(System.Math.Max(price, 1m), MaxUnitPrice);
        }

        /// <summary>The least any character can pay per unit of an item priced <paramref name="unitPrice"/>: <see cref="BuyPrice"/> at <c>buy_mod_min</c>.</summary>
        public static long LowestBuyPrice(long unitPrice, ShopBalanceDef bounds) => BuyPrice(unitPrice, (bounds ?? throw new System.ArgumentNullException(nameof(bounds))).BuyModMin, bounds);

        /// <summary>The most any character can be paid per unit of an item whose <c>sell_price</c> is <paramref name="unitPrice"/>: <see cref="SellPrice"/> at <c>sell_mod_max</c>.</summary>
        public static long HighestSellPrice(long unitPrice, ShopBalanceDef bounds) => SellPrice(unitPrice, (bounds ?? throw new System.ArgumentNullException(nameof(bounds))).SellModMax, bounds);

        /// <summary>
        /// The arbitrage guard (T-1009): true when nobody can buy an item priced <paramref name="buyPrice"/> in a shop for less than a shop
        /// pays for it (<paramref name="sellPrice"/>, below 1: not sellable), whatever <c>shop_buy_mod</c> and <c>shop_sell_mod</c> the buyer
        /// has. Checked at load for every stock row; since both stats count only within their bounds, it then holds at run time.
        /// </summary>
        public static bool ArbitrageFree(long buyPrice, long sellPrice, ShopBalanceDef bounds) =>
            sellPrice < 1 || LowestBuyPrice(buyPrice, bounds) >= HighestSellPrice(sellPrice, bounds);

        /// <summary>The stat within its bounds as an exact decimal (never below <see cref="MinModPercent"/> or above <see cref="MaxModPercent"/>; not a number: 0).</summary>
        private static decimal Bounded(double stat, int min, int max)
        {
            if (double.IsNaN(stat)) return 0m;
            var low = System.Math.Max(MinModPercent, System.Math.Min(min, 0));
            var high = System.Math.Min(MaxModPercent, System.Math.Max(max, 0));
            if (stat <= low) return low;
            if (stat >= high) return high;
            return (decimal)stat;
        }

        /// <summary>
        /// <paramref name="unitPrice"/> × <paramref name="quantity"/> in <paramref name="total"/>. False (and 0) when either is below 1 or the product does not fit a
        /// <see cref="long"/>.
        /// </summary>
        public static bool TryTotal(long unitPrice, int quantity, out long total)
        {
            total = 0;
            if (unitPrice < 1 || quantity < 1) return false;
            if (unitPrice > long.MaxValue / quantity) return false;
            total = unitPrice * quantity;
            return true;
        }

        /// <summary>Whether <paramref name="balance"/> can pay <paramref name="total"/> (both non-negative).</summary>
        public static bool CanAfford(long balance, long total) => total >= 0 && balance >= total;

        /// <summary><paramref name="balance"/> + <paramref name="gain"/> in <paramref name="result"/>; false (and unchanged) when the sum does not fit a <see cref="long"/> or an input is negative.</summary>
        public static bool TryCredit(long balance, long gain, out long result)
        {
            result = balance;
            if (balance < 0 || gain < 0 || long.MaxValue - balance < gain) return false;
            result = balance + gain;
            return true;
        }
    }
}
