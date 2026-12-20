using Game.Client.Core;
using Game.Client.Core.Net;
using Game.Shared.World;

namespace Game.Client.Scene;

// T-1041: worn gear end to end (run-e2e.ps1 -Run gear). Which items to wear is an argument of the run, so no item id or slot is in this code.
public sealed partial class AutoRun
{
    /// <summary>
    /// A new character that starts with the named items in its bag puts each on through the bag (select, Equip), is drawn with one more piece for each, shows its
    /// face and its back to the camera, and takes each off again through its slot (select, Take off). Windowed with <c>--screenshot</c> it takes a picture before, worn from the
    /// front, worn from the back and after. Every item must be equipment with a worn visual and a slot of its own among the ones named.
    /// </summary>
    private async Task GearRunAsync(string[] items)
    {
        await LoginAsync();
        await UntilAsync(() => Session.Inventory.Known, 10, "the own inventory after the snapshot");
        Check(items.Length > 0, "the gear run names at least one item");
        var bundle = _main.Bundle!;
        var slots = new List<string>();
        foreach (var id in items)
        {
            var item = bundle.Item(id);
            Check(item is { Visual: not null } && item.Slots.Count > 0, $"{id} is equipment with a worn visual in the bundle");
            Check(Session.Inventory.Entries.Any(e => e.Item == id && e.Slot is null), $"{id} is in the bag, not worn");
            var slot = item!.Slots.FirstOrDefault(s => !slots.Contains(s));
            Check(slot is not null, $"{id} has a slot none of the items before it takes");
            slots.Add(slot!);
        }
        await UntilAsync(() => Own().Visual is ModelVisual { Settled: true } && _main.Entities!.Dressing == 0, 20, "the own character drawn");
        var bare = ((ModelVisual)Own().Visual!).PieceCount;
        Print($"gear: {items.Length} item(s) in the bag; the own character has {bare} piece(s) before; {await RenderCostAsync()}");
        await ShotAsync("-before");

        var hud = _main.Hud!;
        Press(hud.BagButton);
        await FramesAsync(3);
        Check(hud.Bag!.Open, "the bag opens");
        for (var i = 0; i < items.Length; i++)
        {
            var (id, slot) = (items[i], slots[i]);
            var button = hud.Bag.ItemButtons.First(b => Session.Inventory.Find(b.Entry) is { Slot: null } entry && entry.Item == id);
            Press(button.Button);
            await FramesAsync(2);
            Check(hud.Bag.Actions.Equip.Visible, $"{id}: a selected piece offers Equip");
            Press(hud.Bag.Actions.Equip);
            await UntilAsync(() => Session.Inventory.InSlot(slot)?.Item == id, 10, $"{id} in {slot}");
            await FramesAsync(2);
            Print($"gear: {bundle.NameOf(id)} is in {slot}; slot button \"{hud.Bag.SlotButtons[slot].Text}\"");
        }
        Press(hud.BagButton);
        await FramesAsync(2);
        await UntilAsync(() => items.All(id => Own().Worn.Contains(id)), 10, "the own record lists every piece");
        await UntilAsync(() => Own().Visual is ModelVisual v && v.PieceCount == bare + items.Length && _main.Entities!.Dressing == 0, 20, "every piece on the own character");
        Print($"gear: wearing {string.Join(", ", Own().Worn)}: {bare + items.Length} piece(s) at look {Own().LookVersion}; {await RenderCostAsync()}");
        // A new character stands with its back to the camera. Its face: walk toward the camera; then its back again, for the piece on the shoulders.
        var from = Own().Cell;
        await FaceShotAsync(new GridCell(from.X, from.Y + 2), "-front");
        await FaceShotAsync(from, "-back");

        Press(hud.BagButton);
        await FramesAsync(3);
        foreach (var slot in slots)
        {
            Press(hud.Bag.SlotButtons[slot]);
            await FramesAsync(2);
            Check(hud.Bag.Actions.Unequip.Visible, $"{slot}: a selected worn piece offers Take off");
            Press(hud.Bag.Actions.Unequip);
            await UntilAsync(() => Session.Inventory.InSlot(slot) is null, 10, $"{slot} empty");
            await FramesAsync(2);
        }
        Press(hud.BagButton);
        await FramesAsync(2);
        await UntilAsync(() => Own().Visual is ModelVisual v && v.PieceCount == bare && _main.Entities!.Dressing == 0, 20, "every piece off the own character");
        Check(items.All(id => !Own().Worn.Contains(id) && Session.Inventory.Entries.Any(e => e.Item == id && e.Slot is null)), "every piece is back in the bag");
        Print($"gear: all off: {bare} piece(s), {Session.Inventory.Entries.Count} entries in the bag");
        await ShotAsync("-off");

        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
    }

    /// <summary>Walks to <paramref name="cell"/> (so the character faces the way it went) and takes the picture; without a way there, says so and takes none.</summary>
    private async Task FaceShotAsync(GridCell cell, string suffix)
    {
        if (!CurrentMap().IsWalkable(cell.X, cell.Y))
        {
            Print($"gear: {cell} is not walkable; no picture {suffix}");
            return;
        }
        Session.TapGround(cell, Clocks.View());
        await UntilAsync(() => !Own().IsWalking && Own().Cell.X == cell.X && Own().Cell.Y == cell.Y, 20, $"the walk to {cell}");
        await SecondsAsync(0.5);
        await ShotAsync(suffix);
    }
}
