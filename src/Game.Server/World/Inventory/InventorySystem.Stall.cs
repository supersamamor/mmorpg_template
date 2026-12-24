using System.Globalization;
using System.Text;
using System.Text.Json;
using Game.Server.World.Vending;
using Game.Shared.Items;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Inventory;

// Vending stalls (T-1024, ARCHITECTURE §6.18). The inventory owns them, as it owns the shops: a stall is items and currency, and those move in one step on one tick
// (hard rule 10). A listed item never leaves its seller's bag before it is sold: the stall only says what of the bag is for sale and for how much. So nothing is "in"
// a stall that a close, a crash or a restart could lose or double; the one thing a stall holds is the proceeds, a number saved with the character.
public sealed partial class InventorySystem
{
    private static long _lastStall;
    private readonly List<StallListing> _planned = new();
    private readonly List<(EntityId Player, long Stall)> _stallsGone = new();   // owners that left the instance with a stall open: said on the next tick
    private readonly List<long> _stallArrivals = new();                         // players that arrived with something of a stall to settle
    private int _openStalls;
    private bool _stallBoardDirty;   // T-1050: a stall opened, closed, sold or its owner went or came back: the board is made again at the end of the tick

    /// <summary>Open stalls on this instance.</summary>
    public int StallCount => _openStalls;

    /// <summary>Whether <paramref name="cell"/> of <paramref name="grid"/> is in a <c>stall</c> zone.</summary>
    public static bool InStallZone(MapGrid grid, GridCell cell)
    {
        var zones = grid.Zones;
        for (var i = 0; i < zones.Count; i++)
            if (zones[i].Kind == ZoneKinds.Stall && zones[i].Area.Contains(cell.X, cell.Y)) return true;
        return false;
    }

    /// <summary>
    /// While a character's stall is open its bag is held: nothing is picked up, used, worn, taken off, dropped, socketed, refined, bought from or sold to a shop,
    /// founded with or stored (<c>stall_open</c>). So nothing that is listed can leave the bag but through a sale. Returns true when <paramref name="intent"/> was refused.
    /// </summary>
    private bool HeldByStall(TickContext context, Holder holder, IIntent intent)
    {
        if (holder.Entity.Stall is not { Open: true }) return false;
        switch (intent)
        {
            case PickUp pick: Refuse(context, holder, MessageTypes.PickUp, ItemReasons.StallOpen, target: pick.Target.Value); return true;
            case UseItem use: Refuse(context, holder, MessageTypes.UseItem, ItemReasons.StallOpen, entryId: use.EntryId); return true;
            case Equip equip: Refuse(context, holder, MessageTypes.Equip, ItemReasons.StallOpen, entryId: equip.EntryId); return true;
            case Unequip off: Refuse(context, holder, MessageTypes.Unequip, ItemReasons.StallOpen, slot: off.Slot); return true;
            case DropItem drop: Refuse(context, holder, MessageTypes.DropItem, ItemReasons.StallOpen, entryId: drop.EntryId); return true;
            case InsertCard card: Refuse(context, holder, MessageTypes.InsertCard, ItemReasons.StallOpen, entryId: card.EntryId); return true;
            case RefineItem refine: Refuse(context, holder, MessageTypes.Refine, ItemReasons.StallOpen, entryId: refine.EntryId); return true;
            case ShopBuy buy: Refuse(context, holder, MessageTypes.ShopBuy, ItemReasons.StallOpen, itemId: buy.ItemId); return true;
            case ShopSell sell: Refuse(context, holder, MessageTypes.ShopSell, ItemReasons.StallOpen, entryId: sell.EntryId); return true;
            case Guild.GuildFoundingPayment pay:
                if (pay.TryStart()) pay.Refuse(GuildReasons.Unavailable);
                return true;
            case Guild.GuildStorageTransfer transfer:
                if (transfer.TryStart()) transfer.Refuse(GuildReasons.Unavailable);
                return true;
            case Storage.StorageTransfer personal:
                if (personal.TryStart()) personal.Refuse(StorageReasons.ServiceRequired);
                return true;
            default: return false;   // staff fixes go through: a listing they empty is taken off the stall (KeepStall)
        }
    }

    /// <summary>What happened to stalls since the last tick, before any intent: owners that left, and owners that arrived with proceeds or news.</summary>
    private void RunStallNews(TickContext context)
    {
        if (_stallsGone.Count > 0)
        {
            foreach (var (player, stall) in _stallsGone) context.Publish(new StallClosed(player, stall, StallEnds.Left));
            _stallsGone.Clear();
        }
        if (_stallArrivals.Count == 0) return;
        foreach (var id in _stallArrivals)
            if (_holders.TryGetValue(id, out var holder) && holder.Entity.Stall is { Settle: true } stall) SettleStall(context, holder, stall);
        _stallArrivals.Clear();
    }

    /// <summary>A tracked player that carries a stall's proceeds or the news of how it ended (a login after a restart, an arrival after leaving a map) is settled next tick.</summary>
    private void TrackStall(Entity entity)
    {
        if (entity.Stall is not { } stall) return;
        if (stall.Open) EndStallQuietly(entity, stall, StallEnds.Left);   // it cannot arrive open: a stall stands on one cell of one instance
        if (stall.IsIdle) return;
        stall.Settle = true;
        _stallArrivals.Add(entity.Id.Value);
    }

    /// <summary>The owner left this instance with its stall open: the stall is over (its items never left the bag); the instance says so on its next tick.</summary>
    private void LeaveStall(Entity entity)
    {
        if (entity.Stall is not { Open: true } stall) return;
        _stallsGone.Add((entity.Id, stall.Id));
        EndStallQuietly(entity, stall, StallEnds.Left);
    }

    private void EndStallQuietly(Entity entity, StallState stall, string reason)
    {
        stall.Open = false;
        stall.Listings.Clear();
        stall.Ended = reason;
        stall.AwaySinceMs = -1;
        entity.StallLook = null;
        _openStalls = Math.Max(0, _openStalls - 1);
        _stallBoardDirty = true;
    }

    /// <summary>The owner is here to be told: the held proceeds go to its bag (what the bag's currency can hold; the rest stays held) and it hears how its stall ended, if it did.</summary>
    private void SettleStall(TickContext context, Holder holder, StallState stall)
    {
        stall.Settle = false;
        var ended = stall.Ended;
        stall.Ended = null;
        var moved = CollectProceeds(context, holder, stall);
        if (ended is not null) context.Publish(new StallChanged(holder.Entity.Id, SnapshotOf(stall), StallNotices.Closed, ended, moved));
        else if (moved > 0) context.Publish(new StallChanged(holder.Entity.Id, SnapshotOf(stall), StallNotices.Collected, null, moved));
    }

    /// <summary>Moves the held proceeds into the bag in one step (<see cref="StallRules.Collect"/>); the owner sees one <c>stall_collected</c> change. Returns what moved.</summary>
    private long CollectProceeds(TickContext context, Holder holder, StallState stall)
    {
        var moved = StallRules.Collect(holder.State, ref stall.Proceeds);
        if (moved <= 0) return 0;
        _delta.Clear();
        Changed(context, holder, InventoryChanges.StallCollected, null);
        return moved;
    }

    // ---- opening and closing ---------------------------------------------------------------------------------------------------------------

    private void OpenStallFor(TickContext context, Holder holder, OpenStall open)
    {
        var player = holder.Entity;
        var limits = _content.Balance.Vending;
        string? reason = null;
        if (player.Dead) reason = StallReasons.Dead;
        else if (player.Stall is { Open: true }) reason = StallReasons.AlreadyOpen;
        else if (!string.Equals(player.OpenService, ServiceIds.Vending, StringComparison.Ordinal)) reason = StallReasons.ServiceRequired;
        else if (_progressions is not null && _progressions.TryGet(player.Id, out var progression) && progression.BaseLevel < limits.MinBaseLevel) reason = StallReasons.LevelTooLow;
        else if (player.InCombatUntilMs > _nowMs) reason = StallReasons.InCombat;
        else if (player.Risk is { ModeId: not null }) reason = StallReasons.RiskOn;
        else if (!StallSigns.All.Contains(open.Sign)) reason = StallReasons.InvalidSign;
        else if (!InStallZone(_instance!.Grid, player.Cell)) reason = StallReasons.NotInStallZone;
        else if (StallOn(player.Cell)) reason = StallReasons.CellTaken;
        reason ??= StallRules.Plan(_rules, limits, holder.State, open.Offers, _planned);
        if (reason is null && !Game.Shared.Shop.ShopRules.CanAfford(holder.State.Currency, limits.OpenFee)) reason = StallReasons.CannotAfford;
        if (reason is not null)
        {
            _planned.Clear();
            context.Publish(new StallRefused(player.Id, MessageTypes.StallOpen, reason));
            return;
        }

        var pending = FindPending(player.Id.Value);
        if (pending >= 0) _pending.RemoveAt(pending);   // a walk to a ground item ends: the bag is held from here
        if (limits.OpenFee > 0)
        {
            holder.State.Currency -= limits.OpenFee;   // the sink: paid once per opening, whatever sells
            _delta.Clear();
            Changed(context, holder, InventoryChanges.StallFee, null);
        }
        var stall = player.Stall ??= new StallState();
        stall.Open = true;
        stall.Id = Interlocked.Increment(ref _lastStall);
        stall.Sign = open.Sign;
        stall.Cell = player.Cell;
        stall.Listings.Clear();
        stall.Listings.AddRange(_planned);
        _planned.Clear();
        stall.AwaySinceMs = -1;
        stall.Ended = null;
        stall.SeenRevision = holder.State.Revision;
        player.StallLook = new StallLook(stall.Id, stall.Sign);
        _openStalls++;
        _stallBoardDirty = true;
        context.Publish(new StallOpened(player.Id, stall.Id, player.Cell));
        context.Publish(new StallChanged(player.Id, SnapshotOf(stall), StallNotices.Opened, null, limits.OpenFee));
    }

    private bool StallOn(GridCell cell)
    {
        if (_openStalls == 0) return false;
        foreach (var other in _holders.Values)
            if (other.Entity.Stall is { Open: true } stall && stall.Cell.X == cell.X && stall.Cell.Y == cell.Y) return true;
        return false;
    }

    private void CloseStallFor(TickContext context, Holder holder)
    {
        if (holder.Entity.Stall is not { Open: true } stall)
        {
            context.Publish(new StallRefused(holder.Entity.Id, MessageTypes.StallClose, StallReasons.NotOpen));
            return;
        }
        EndStall(context, holder, stall, StallEnds.Closed);
    }

    /// <summary>
    /// Ends an open stall: nothing moves but the proceeds (the listed items were in the bag all along). An owner who is here is paid and told now; one who is away is
    /// told and paid when it is back (<see cref="StallState.Ended"/>, saved with it).
    /// </summary>
    private void EndStall(TickContext context, Holder holder, StallState stall, string reason)
    {
        var away = stall.AwaySinceMs >= 0;
        var id = stall.Id;
        EndStallQuietly(holder.Entity, stall, reason);
        context.Publish(new StallClosed(holder.Entity.Id, id, reason));
        if (away) return;
        stall.Ended = null;
        var moved = CollectProceeds(context, holder, stall);
        context.Publish(new StallChanged(holder.Entity.Id, SnapshotOf(stall), StallNotices.Closed, reason, moved));
    }

    /// <summary>
    /// T-1050: staff close the stall (<see cref="Admin.StaffStallClose"/>), in turn with this tick's purchases, exactly as its owner's own close: nothing moves but the held
    /// proceeds, paid now to an owner who plays, kept for one who is away (with the news of the close) until it is back. The step answers what the stall was and where its
    /// proceeds went (ids and numbers only: it goes into the audit row).
    /// </summary>
    private void StaffCloseStall(TickContext context, Holder holder, Admin.StaffStallClose staff)
    {
        if (!staff.TryStart()) return;   // the caller gave up: nothing changes
        try
        {
            if (holder.Entity.Stall is not { Open: true } stall)
            {
                staff.Complete(Admin.AdminStepResult.Refused(AdminErrors.NoStall));
                return;
            }
            var (id, sign, listings, held, online) = (stall.Id, stall.Sign, stall.Listings.Count, stall.Proceeds, stall.AwaySinceMs < 0);
            EndStall(context, holder, stall, StallEnds.Closed);
            staff.Complete(Admin.AdminStepResult.Ok(new Dictionary<string, object?>
            {
                ["stall"] = id, ["sign"] = sign, ["listings"] = listings, ["owner_online"] = online, ["map"] = _instance!.MapId, ["channel"] = _instance.Channel?.Number ?? 0,
                ["proceeds_paid"] = held - stall.Proceeds, ["proceeds_held"] = stall.Proceeds,
            }));
        }
        catch (Exception e)
        {
            staff.Fail(e);
            throw;
        }
    }

    /// <summary>T-1050: the open stalls of this instance, by stall number, for <see cref="InstanceStalls.Board"/>.</summary>
    private void PublishStallBoard()
    {
        _stallBoardDirty = false;
        var rows = new List<StallBoardRow>(_openStalls);
        if (_openStalls > 0)
            foreach (var holder in _holders.Values)
                if (holder.Entity.Stall is { Open: true } stall)
                    rows.Add(new StallBoardRow(holder.Entity.Id, stall.Id, stall.Sign, stall.Listings.Count, stall.AwaySinceMs >= 0));
        rows.Sort((a, b) => a.Stall.CompareTo(b.Stall));
        _instance!.Stalls.Board = rows;
    }

    private void SetStallPresence(TickContext context, Holder holder, bool away)
    {
        if (holder.Entity.Stall is not { } stall) return;
        _stallBoardDirty |= stall.Open;
        if (away)
        {
            if (stall.Open && stall.AwaySinceMs < 0) stall.AwaySinceMs = _clock.NowMilliseconds;
            return;
        }
        stall.AwaySinceMs = -1;
        SettleStall(context, holder, stall);
    }

    /// <summary>
    /// Every tick, for a player with an open stall: it ends when its owner died, no longer stands on its cell or in a stall zone, or has been away for
    /// <c>vending.offline_limit_seconds</c>; and when the bag changed (a staff fix, a reward) the listings the bag no longer backs are taken off.
    /// </summary>
    private void KeepStall(TickContext context, Holder holder, StallState stall)
    {
        var player = holder.Entity;
        string? end = null;
        if (player.Dead) end = StallEnds.Dead;
        else if (player.Cell.X != stall.Cell.X || player.Cell.Y != stall.Cell.Y || !InStallZone(_instance!.Grid, player.Cell)) end = StallEnds.Zone;
        else if (stall.AwaySinceMs >= 0 && _clock.NowMilliseconds - stall.AwaySinceMs >= _content.Balance.Vending.OfflineLimitSeconds * 1000L) end = StallEnds.Expired;
        else if (stall.SeenRevision != holder.State.Revision)
        {
            stall.SeenRevision = holder.State.Revision;
            var before = stall.Listings.Count;
            stall.Listings.RemoveAll(l => !StallRules.Backed(_rules, holder.State, l));
            _stallBoardDirty |= stall.Listings.Count != before;
            if (stall.Listings.Count == 0) end = StallEnds.SoldOut;
            else if (stall.Listings.Count != before && stall.AwaySinceMs < 0) context.Publish(new StallChanged(player.Id, SnapshotOf(stall)));
        }
        if (end is not null) EndStall(context, holder, stall, end);
    }

    // ---- looking and buying --------------------------------------------------------------------------------------------------------------

    /// <summary>The open stall of <paramref name="target"/> as <paramref name="buyer"/> may deal with it, or a "Stall reasons" term.</summary>
    private string? StallFor(Holder buyer, EntityId target, out Holder? seller, out StallState? stall)
    {
        stall = null;
        if (!_holders.TryGetValue(target.Value, out seller) || seller.Entity.Stall is not { Open: true } open) return StallReasons.StallClosed;
        if (ReferenceEquals(seller, buyer)) return StallReasons.OwnStall;
        if (GridDistance.Chebyshev(buyer.Entity.Cell, seller.Entity.Cell) > _content.Balance.Vending.Range) return StallReasons.TooFar;
        stall = open;
        return null;
    }

    private void ShowStall(TickContext context, Holder holder, ViewStall view)
    {
        StallState? stall = null;
        var reason = holder.Entity.Dead ? StallReasons.Dead : StallFor(holder, view.Target, out _, out stall);
        if (reason is not null)
        {
            context.Publish(new StallRefused(holder.Entity.Id, MessageTypes.StallView, reason, view.Target.Value));
            return;
        }
        context.Publish(new StallShown(holder.Entity.Id, view.Target, SnapshotOf(stall, forBuyer: true)));
    }

    /// <summary>
    /// A purchase, in one step on this tick for both characters (hard rule 10): <see cref="StallRules.TrySell"/> checks the listing against the seller's bag as it is
    /// now, the buyer's currency, room and weight, and the room in the proceeds, then moves the units (the trade's swap), takes the price from the buyer and adds it,
    /// less the tax, to the seller's held proceeds, or changes nothing. Two buyers of one listing in one tick: the intent that arrived first buys, the second finds
    /// what is left. Their saves are linked both ways (T-702), so the two land in one transaction or not at all.
    /// </summary>
    private void BuyAtStall(TickContext context, Holder holder, BuyFromStall buy)
    {
        var buyer = holder.Entity;
        Holder? seller = null;
        StallState? stall = null;
        string? reason = null;
        if (buyer.Dead) reason = StallReasons.Dead;
        else if (buy.Target == buyer.Id) reason = StallReasons.OwnStall;
        else if (buyer.Stall is { Open: true }) reason = StallReasons.AlreadyOpen;
        else reason = StallFor(holder, buy.Target, out seller, out stall);
        if (reason is null && stall!.Id != buy.Stall)
        {
            reason = StallReasons.Stale;   // opened again since the buyer looked: another stall, maybe other prices
            context.Publish(new StallShown(buyer.Id, buy.Target, SnapshotOf(stall, forBuyer: true)));
        }
        if (reason is null && (seller!.Entity.Save is null) != (buyer.Save is null)) reason = StallReasons.CannotTrade;
        if (reason is null && (seller!.Entity.Save is { IsLost: true } || buyer.Save is { IsLost: true })) reason = StallReasons.StallClosed;
        StallListing? listing = null;
        if (reason is null && (listing = stall!.Listings.Find(l => l.Entry.Id == buy.EntryId)) is null) reason = StallReasons.ItemGone;
        var sale = default(StallSale);
        if (reason is null)
        {
            SyncLimit(null, holder, publish: false);
            reason = StallRules.TrySell(_rules, seller!.State, listing!, buy.Quantity, holder.State, holder.State.WeightLimit, ref stall!.Proceeds,
                _content.Balance.Vending.TaxPercent, _newId, _delta, _otherDelta, out sale);
        }
        if (reason is not null)
        {
            _delta.Clear();
            _otherDelta.Clear();
            context.Publish(new StallRefused(buyer.Id, MessageTypes.StallBuy, reason, buy.Target.Value, buy.EntryId));
            return;
        }

        // T-702: the seller gave an item and the buyer currency in this tick: each one's next save waits for the other's, or takes it along (one transaction).
        if (seller!.Entity.Save is { } ts && buyer.Save is { } tb)
        {
            var (fromSeller, fromBuyer) = (ts.PutDown(), tb.PutDown());
            tb.DependOn(fromSeller);
            ts.DependOn(fromBuyer);
        }
        var itemId = listing!.Entry.ItemId;
        Changed(context, seller, InventoryChanges.StallSold, itemId);   // takes _delta (the seller's changes)
        _delta.Upserted.AddRange(_otherDelta.Upserted);
        _delta.Removed.AddRange(_otherDelta.Removed);
        _otherDelta.Clear();
        Changed(context, holder, InventoryChanges.StallBought, itemId);
        stall!.SeenRevision = seller.State.Revision;
        if (listing.Quantity <= 0) stall.Listings.Remove(listing);
        _stallBoardDirty = true;

        var sold = new StallSold(stall.Id, seller.Entity.Id, buyer.Id, seller.Entity.Save?.CharacterId, buyer.Save?.CharacterId, buy.EntryId, sale.ToEntryId, itemId,
            buy.Quantity, listing.Price, sale.Total, sale.Tax, _clock.NowMilliseconds);
        context.Publish(sold);
        _instance!.Log.Info(StallLogLine(sold));
        if (stall.AwaySinceMs < 0) context.Publish(new StallChanged(seller.Entity.Id, SnapshotOf(stall), StallNotices.Sold, null, sale.Net));
        if (stall.Listings.Count == 0)
        {
            var closed = new StallSnapshot(false, stall.Id, stall.Sign, [], 0, _content.Balance.Vending);
            EndStall(context, seller, stall, StallEnds.SoldOut);
            context.Publish(new StallShown(buyer.Id, buy.Target, closed));
        }
        else context.Publish(new StallShown(buyer.Id, buy.Target, SnapshotOf(stall, forBuyer: true)));
    }

    // ---- what is told ----------------------------------------------------------------------------------------------------------------------

    private StallSnapshot SnapshotOf(StallState? stall, bool forBuyer = false)
    {
        var limits = _content.Balance.Vending;
        if (stall is null || !stall.Open) return new StallSnapshot(false, 0, null, [], forBuyer ? 0 : stall?.Proceeds ?? 0, limits);
        var lines = new StallLine[stall.Listings.Count];
        for (var i = 0; i < lines.Length; i++) lines[i] = new StallLine(stall.Listings[i].Entry, stall.Listings[i].Quantity, stall.Listings[i].Price);
        return new StallSnapshot(true, stall.Id, stall.Sign, lines, forBuyer ? 0 : stall.Proceeds, limits);
    }

    /// <summary>The support and audit line of one sale: both character ids, the entry ids, the item, the units, the price, the total and the tax, and when. Nothing else about the players.</summary>
    internal static string StallLogLine(StallSold e)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteNumber("stall", e.Stall);
            w.WriteString("at", TimeProvider.System.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
            w.WriteString("seller", e.SellerCharacter?.ToString() ?? "entity:" + e.Seller.Value.ToString(CultureInfo.InvariantCulture));
            w.WriteString("buyer", e.BuyerCharacter?.ToString() ?? "entity:" + e.Buyer.Value.ToString(CultureInfo.InvariantCulture));
            w.WriteNumber("from", e.FromEntryId);
            w.WriteNumber("to", e.ToEntryId);
            w.WriteString("item", e.ItemId);
            w.WriteNumber("quantity", e.Quantity);
            w.WriteNumber("unit_price", e.UnitPrice);
            w.WriteNumber("total", e.Total);
            w.WriteNumber("tax", e.Tax);
            w.WriteEndObject();
        }
        return "[stall] " + Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
