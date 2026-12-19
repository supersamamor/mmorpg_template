using Game.Server.World.Combat;
using Game.Server.World.RiskModes;
using Game.Shared.Protocol;
using Game.Shared.RiskModes;
using Game.Shared.Vocabulary;

namespace Game.Server.World.Inventory;

// The risk mode's pouch (T-1023, ARCHITECTURE §6.17). The risk system decides the mode; the inventory, which alone moves items, fills the pouch and banks it.
// A pouch entry is an item id and a quantity, not a bag entry: it has no entry id, so nothing that takes one (use, equip, drop, sell, trade, storage, refine,
// card) can reach it.
public sealed partial class InventorySystem
{
    /// <summary>
    /// Whether a pick-up goes to the pouch: pouch loot always (the extra roll of a mode's drop bonus), and any monster's drop while the picker has a mode on.
    /// An item a player put down never does: it was in a bag already.
    /// </summary>
    private static bool GoesToPouch(Entity player, GroundItem item) => item.Pouch || (item.Loot && player.Risk is { ModeId: not null });

    /// <summary>
    /// The pick-up into the pouch: onto the stack of that item, or a new one while the pouch has room (<c>pouch_slots</c>); else <c>pouch_full</c> and the
    /// item stays on the ground. The pouch has no weight. Raises <see cref="ItemAcquired"/> like any pick-up and tells the owner (<c>risk</c>, <c>pouched</c>).
    /// </summary>
    private void TakeToPouch(TickContext context, Holder holder, Entity target, GroundItem item)
    {
        var player = holder.Entity;
        var risk = player.Risk ??= new RiskState();
        if (!RiskRules.TryAdd(risk.Pouch, item.ItemId, item.Quantity, _content.Risk.SlotsOf(risk)))
        {
            Refuse(context, holder, MessageTypes.PickUp, ItemReasons.PouchFull, target: target.Id.Value);
            return;
        }
        target.GroundItem = null;   // taken, as for the bag
        context.Despawn(target.Id);
        risk.BankTriedRevision = -1;
        context.Publish(new ItemAcquired(player.Id, item.ItemId, item.Quantity, target.Id));
        context.Publish(new RiskChanged(player.Id, _content.Risk.Message(risk, _clock.NowMilliseconds, RiskNotices.Pouched)));
    }

    /// <summary>
    /// Banks a pouch whose owner stands alive in a safe zone: each stack goes to the bag by the bag's own rule (entries and weight); of a stack that is too heavy
    /// the part that fits goes. What does not fit stays in the pouch, and the owner is told why (<c>bank_refused</c>); it is tried again when the bag or the
    /// weight limit changed, and at the next arrival in a safe zone. One tick, one <see cref="InventoryChanged"/> (<c>banked</c>): the items are in the pouch or
    /// in the bag, never both or neither, and one save holds both (hard rule 10). A dead owner banks nothing.
    /// </summary>
    private void BankPouch(TickContext context, Holder holder, RiskState risk)
    {
        var player = holder.Entity;
        var state = holder.State;
        if (player.Dead || !SafeZones.Contains(_instance!.Grid, player.Cell))
        {
            risk.BankTriedRevision = -1;   // outside: the next arrival tries afresh
            return;
        }
        if (risk.BankTriedRevision == state.Revision && risk.BankTriedLimit == state.WeightLimit) return;

        var pouch = risk.Pouch;
        string? refused = null;
        string? banked = null;
        _delta.Clear();
        for (var i = 0; i < pouch.Count;)
        {
            var stack = pouch[i];
            var reason = _rules.TryAdd(state, stack.ItemId, stack.Quantity, state.WeightLimit, _newId, _delta);
            if (reason is null)
            {
                banked ??= stack.ItemId;
                pouch.RemoveAt(i);
                continue;
            }
            if (reason == ItemReasons.TooHeavy && _content.TryGetItem(stack.ItemId, out var item) && item.Weight > 0)
            {
                var fits = (int)Math.Min(stack.Quantity - 1, Math.Max(0, state.WeightLimit - state.Weight) / item.Weight);
                if (fits > 0 && _rules.TryAdd(state, stack.ItemId, fits, state.WeightLimit, _newId, _delta) is null)
                {
                    banked ??= stack.ItemId;
                    pouch[i] = new PouchStack(stack.ItemId, stack.Quantity - fits);
                }
            }
            refused ??= reason;
            i++;
        }
        if (banked is not null) Changed(context, holder, InventoryChanges.Banked, banked);
        else _delta.Clear();
        risk.BankTriedRevision = state.Revision;
        risk.BankTriedLimit = state.WeightLimit;
        context.Publish(new RiskChanged(player.Id, _content.Risk.Message(risk, _clock.NowMilliseconds, refused is null ? RiskNotices.Banked : RiskNotices.BankRefused, refused)));
    }
}
