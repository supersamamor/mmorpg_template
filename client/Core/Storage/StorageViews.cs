using System;
using Game.Client.Core.Ui.Kit;
using Game.Shared.Vocabulary;

namespace Game.Client.Core.Storage;

/// <summary>Which side of the storage window an item was picked on (T-1046).</summary>
public enum StorageSide
{
    /// <summary>Nothing is picked.</summary>
    None,

    /// <summary>An entry of the storage: it can go to the bag.</summary>
    Storage,

    /// <summary>An entry of the bag: it can go to the storage.</summary>
    Bag,
}

/// <summary>
/// The item picked in the storage window and how many units of it to move (T-1046): from either grid, 1 to the stack's count, starting at the whole stack as
/// the old picker did. When the stack changes under it (another guild member's move, T-810) it takes the new count; when the stack is gone it lets go.
/// Display state only: the move is an intent and the server decides.
/// </summary>
public sealed class StorageSelection
{
    /// <summary>The side the entry is on.</summary>
    public StorageSide Side { get; private set; }

    /// <summary>The entry's id; 0 when nothing is picked.</summary>
    public long Entry { get; private set; }

    /// <summary>The stack's count.</summary>
    public int Max { get; private set; }

    /// <summary>How many units to move: 1 to <see cref="Max"/>.</summary>
    public int Chosen { get; private set; }

    /// <summary>Moves on every change.</summary>
    public int Version { get; private set; }

    /// <summary>True while something is picked.</summary>
    public bool Any => Side != StorageSide.None;

    /// <summary>Picks an entry; picking the picked one again lets go of it.</summary>
    public void Pick(StorageSide side, long entry, int quantity)
    {
        if (side == StorageSide.None || (side == Side && entry == Entry))
        {
            Clear();
            return;
        }
        Side = side;
        Entry = entry;
        Max = Math.Max(1, quantity);
        Chosen = Max;
        Version++;
    }

    /// <summary>Sets how many units to move, held between 1 and the stack's count.</summary>
    public void Choose(int quantity)
    {
        var next = Math.Max(1, Math.Min(quantity, Math.Max(1, Max)));
        if (next == Chosen) return;
        Chosen = next;
        Version++;
    }

    /// <summary>The picked stack as it is now: null when it is gone (the selection lets go), else its count (the stepper keeps inside it).</summary>
    public void Follow(int? quantityNow)
    {
        if (!Any) return;
        if (quantityNow is not { } now || now <= 0)
        {
            Clear();
            return;
        }
        if (now == Max) return;
        Max = now;
        Chosen = Math.Min(Chosen, now);
        Version++;
    }

    /// <summary>Lets go.</summary>
    public void Clear()
    {
        if (!Any) return;
        Side = StorageSide.None;
        Entry = 0;
        Max = 0;
        Chosen = 0;
        Version++;
    }
}

/// <summary>The storage window's rules of display (T-1046). The server decides every move.</summary>
public static class StorageRules
{
    /// <summary>
    /// Which move button is lit: "to storage" for an entry picked in the bag, "to bag" for one picked in the storage, and only when the player may (a guild
    /// rank without <c>storage_deposit</c> or <c>storage_items</c> keeps the button off, with the reason in words). Never both.
    /// </summary>
    public static (bool ToStorage, bool ToBag) Lit(StorageSide side, bool mayPut, bool mayTake) => (side == StorageSide.Bag && mayPut, side == StorageSide.Storage && mayTake);

    /// <summary>
    /// True when both grids show side by side with the move controls between them; false falls back to one grid at a time behind a Storage / Bag switch. Both need
    /// room for three cells across each grid, the move controls between, and two rows of cells under the tabs and over the coins row.
    /// </summary>
    public static bool BothGrids(double bodyWidthDp, double bodyHeightDp, bool shortScreen)
    {
        var cell = UiSizes.Cell.For(shortScreen) + UiSizes.CellGap.For(shortScreen);
        var grid = 3 * cell + 34;   // three cells, the room for the tick, the well's padding and the scroll bar
        var between = MoveColumnDp(shortScreen);
        var gap = UiSizes.PanelGap.For(shortScreen);
        var rows = UiSizes.Tab.For(shortScreen) + UiSizes.Button.For(shortScreen) + MoveColumnHeightDp(shortScreen) + 3 * gap;
        return bodyWidthDp >= 2 * grid + between + 2 * gap && bodyHeightDp >= rows;
    }

    /// <summary>How wide the move controls between the grids are, in dp: the stepper's width.</summary>
    public static double MoveColumnDp(bool shortScreen) => shortScreen ? 184 : 236;

    /// <summary>How high the move controls between the grids are, in dp: the name, the stepper and the two buttons.</summary>
    public static double MoveColumnHeightDp(bool shortScreen) => shortScreen ? 170 : 260;

    /// <summary>The amount typed into the coins field: a whole number above 0, or null (nothing is sent).</summary>
    public static long? Amount(string? text) =>
        long.TryParse((text ?? string.Empty).Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var amount) && amount > 0 ? amount : null;

    /// <summary>Why a move button is off for a guild rank, in words; empty when the rank may.</summary>
    public static string RankReason(bool may, string permission) => may ? string.Empty : UiText.StorageRankNeeded(permission);

    /// <summary>The permissions the window asks about, in the order put, take, coins out, log.</summary>
    public static readonly string[] Permissions = { GuildPermissions.StorageDeposit, GuildPermissions.StorageItems, GuildPermissions.StorageCurrency, GuildPermissions.StorageLog };
}
