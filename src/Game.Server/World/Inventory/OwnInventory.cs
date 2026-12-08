using Game.Shared.Definitions;
using Game.Shared.Items;
using Game.Shared.Protocol;

namespace Game.Server.World.Inventory;

/// <summary>
/// Builds a player's own <c>inventory</c> and <c>inventory_changed</c> messages (ARCHITECTURE §10) from the store the inventory systems write to.
/// Call <see cref="For"/> on the tick thread of the instance that holds the player: the store's state for a character is only touched there.
/// </summary>
public sealed class OwnInventory
{
    private readonly InventoryBalanceDef _balance;
    private readonly IInventoryStore _store;

    /// <summary>
    /// Reads <paramref name="store"/>, the one the inventory systems use; <paramref name="balance"/> gives the entry count; <paramref name="crafters"/> (T-1022) resolves
    /// a crafter's stamp to a name (none: a private one that only knows who joined).
    /// </summary>
    public OwnInventory(InventoryBalanceDef balance, IInventoryStore store, CrafterDirectory? crafters = null)
    {
        _balance = balance ?? throw new ArgumentNullException(nameof(balance));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        Crafters = crafters ?? new CrafterDirectory();
    }

    /// <summary>T-1022: who the crafters' stamps name, by id.</summary>
    public CrafterDirectory Crafters { get; }

    /// <summary>The player's whole inventory, or null when the inventory has not seen it yet.</summary>
    public InventoryMessage? For(EntityId player)
    {
        if (!_store.TryGet(player, out var state)) return null;
        var entries = new InventoryEntryRecord[state.Entries.Count];
        for (var i = 0; i < entries.Length; i++) entries[i] = Record(state.Entries[i], Crafters);
        return new InventoryMessage(state.Revision, _balance.MaxEntries, state.Weight, state.WeightLimit, state.Load, entries, state.Currency);
    }

    /// <summary>The owner's <c>inventory_changed</c> for one change, with no crafters' names.</summary>
    public static InventoryChangedMessage Message(InventoryChanged e) => Message(e, null);

    /// <summary>The owner's <c>inventory_changed</c> for one change; <paramref name="crafters"/> resolves the stamps (null: no names).</summary>
    public static InventoryChangedMessage Message(InventoryChanged e, CrafterDirectory? crafters)
    {
        var entries = new InventoryEntryRecord[e.Upserted.Count];
        for (var i = 0; i < entries.Length; i++) entries[i] = Record(e.Upserted[i], crafters);
        return new InventoryChangedMessage(e.Revision, e.Cause, e.ItemId, e.Weight, e.WeightLimit, e.Load, entries, e.Removed, e.Currency);
    }

    /// <summary>One entry as its owner sees it, cards and refine level included (only the owner ever gets these), with no crafter's name.</summary>
    public static InventoryEntryRecord Record(InventoryEntry entry) => Record(entry, null);

    /// <summary>
    /// One entry as its owner sees it, cards and refine level included (only the owner ever gets these), and (T-1022) the name its crafter's stamp resolves to right
    /// now through <paramref name="crafters"/>: null without a stamp, without a directory, or when that character is gone.
    /// </summary>
    public static InventoryEntryRecord Record(InventoryEntry entry, CrafterDirectory? crafters) =>
        new(entry.Id, entry.ItemId, entry.Quantity, entry.Slot, entry.Cards.Count > 0 ? entry.Cards : null, entry.Refine, crafters?.NameOf(entry.Crafter));

    /// <summary>The owner's <c>refine_result</c>.</summary>
    public static RefineResultMessage Message(ItemRefined e) => new(e.EntryId, e.ItemId, e.Result, e.Level);
}
