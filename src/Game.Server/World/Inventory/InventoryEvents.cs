using Game.Server.Events;
using Game.Shared.Items;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Inventory;

/// <summary>
/// <c>ItemAcquired</c>: <c>Player</c> put <c>Quantity</c> × <c>ItemId</c> in its inventory (picked up from the ground item <c>Source</c>). T-1023: also when the
/// pick-up went to a risk mode's pouch, which is not the bag: no <c>InventoryChanged</c> follows that one until the pouch is banked.
/// </summary>
public sealed record ItemAcquired(EntityId Player, string ItemId, int Quantity, EntityId Source) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ItemAcquired;
}

/// <summary><c>ItemUsed</c>: <c>Player</c> used one <c>ItemId</c> (a consumable; it was used up when <c>Consumed</c>).</summary>
public sealed record ItemUsed(EntityId Player, string ItemId, bool Consumed) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ItemUsed;
}

/// <summary><c>ItemEquipped</c>: <c>Player</c> put on entry <c>EntryId</c> (<c>ItemId</c>) in <c>Slot</c>.</summary>
public sealed record ItemEquipped(EntityId Player, string ItemId, long EntryId, string Slot) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ItemEquipped;
}

/// <summary><c>ItemUnequipped</c>: <c>Player</c> took entry <c>EntryId</c> (<c>ItemId</c>) off <c>Slot</c>, itself or because another item displaced it.</summary>
public sealed record ItemUnequipped(EntityId Player, string ItemId, long EntryId, string Slot) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ItemUnequipped;
}

/// <summary><c>ItemDiscarded</c>: <c>Player</c> put <c>Quantity</c> × <c>ItemId</c> on <c>Cell</c>, now the ground item <c>Item</c> (no owner).</summary>
public sealed record ItemDiscarded(EntityId Player, EntityId Item, string ItemId, int Quantity, GridCell Cell, long ExpiresAtMs) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ItemDiscarded;
}

/// <summary><c>CardInserted</c>: <c>Player</c> socketed <c>CardId</c> into socket <c>Socket</c> (0-based) of entry <c>EntryId</c> (<c>ItemId</c>), for good.</summary>
public sealed record CardInserted(EntityId Player, long EntryId, string ItemId, string CardId, int Socket) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.CardInserted;
}

/// <summary>
/// <c>ItemRefined</c>: <c>Player</c> tried to refine entry <c>EntryId</c> (<c>ItemId</c>); <c>Result</c> is a <see cref="RefineResults"/> term and
/// <c>Level</c> its refine level now (the level it had when it broke). The material was used up whatever the result.
/// </summary>
public sealed record ItemRefined(EntityId Player, long EntryId, string ItemId, string Result, int Level) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ItemRefined;
}

/// <summary>
/// <c>ItemRefused</c>: the inventory refused <c>Intent</c> (a <c>MessageTypes</c> item intent: <c>pick_up</c>, <c>use_item</c>, ...) for an
/// <see cref="ItemReasons"/> term; nothing changed. <c>Target</c> (pick-up), <c>EntryId</c> and <c>Slot</c> say what it was about.
/// </summary>
public sealed record ItemRefused(EntityId Player, string Intent, string Reason, long? Target = null, long? EntryId = null, string? Slot = null, string? ItemId = null) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ItemRefused;
}

/// <summary>
/// <c>ShopOpened</c> (T-603): the <c>shop</c> service of the NPC entity <c>Npc</c> opened shop <c>ShopId</c> for <c>Player</c>; <c>Stock</c> is what it sells with the prices it sells at
/// <c>Sell</c> what it pays per unit for each item it buys, and <c>MaxQuantity</c> the most one buy may ask for. The owner is sent exactly this as the <c>shop</c> message. T-1009: the prices are this player's (its <c>shop_buy_mod</c> and
/// <c>shop_sell_mod</c> within their bounds), and the event is raised again, with the new prices, when they change while the shop is open.
/// </summary>
public sealed record ShopOpened(EntityId Player, EntityId Npc, string ShopId, int MaxQuantity, IReadOnlyList<ShopStockRecord> Stock, IReadOnlyList<ShopStockRecord> Sell) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ShopOpened;
}

/// <summary>
/// <c>InventoryChanged</c>: <c>Player</c>'s inventory changed, for an <see cref="InventoryChanges"/> term (<c>Cause</c>) about <c>ItemId</c>. The
/// owner is sent exactly this: <c>Revision</c> (one more than before), the entries added or changed (<c>Upserted</c>, immutable), the ids removed,
/// and the weight, limit and weight state after it, and the currency (T-602).
/// </summary>
public sealed record InventoryChanged(EntityId Player, long Revision, string Cause, string? ItemId, IReadOnlyList<InventoryEntry> Upserted,
    IReadOnlyList<long> Removed, int Weight, int WeightLimit, string Load, long Currency = 0) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.InventoryChanged;
}

/// <summary>
/// <c>CurrencyRewardRequested</c> (T-1021): add <c>Amount</c> of currency to <c>Player</c>'s bag (a cleared dungeon's reward). The inventory applies it on its next
/// tick if the player is still on the instance, stopping at the largest amount a bag holds; it answers with the usual <c>InventoryChanged</c> (<c>reward</c>).
/// </summary>
public sealed record CurrencyRewardRequested(EntityId Player, long Amount) : Game.Server.Events.IGameEvent
{
    /// <inheritdoc />
    public string Name => Game.Shared.Vocabulary.EventNames.CurrencyRewardRequested;
}
