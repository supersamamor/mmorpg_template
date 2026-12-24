using Game.Server.Events;
using Game.Server.World.Inventory;
using Game.Shared.Definitions;
using Game.Shared.Items;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Vending;

// ---- intents (T-1024, ARCHITECTURE §6.18). The inventory owns them: a stall is items and currency, and those move in one step (hard rule 10). ----

/// <summary>A player opens a stall on its cell with <c>Sign</c> (a "Stall signs" term) and <c>Offers</c>. The gateway has done the rate limit.</summary>
public sealed record OpenStall(EntityId Entity, string Sign, IReadOnlyList<StallOffer> Offers) : IIntent;

/// <summary>A player closes its stall.</summary>
public sealed record CloseStall(EntityId Entity) : IIntent;

/// <summary>A player asks for the listings of <c>Target</c>'s stall. The gateway has done the rate limit and the block check.</summary>
public sealed record ViewStall(EntityId Entity, EntityId Target) : IIntent;

/// <summary>A player buys <c>Quantity</c> units of the listing <c>EntryId</c> of <c>Target</c>'s stall <c>Stall</c>. The gateway has done the rate limit and the block check.</summary>
public sealed record BuyFromStall(EntityId Entity, EntityId Target, long Stall, long EntryId, int Quantity) : IIntent;

/// <summary>
/// The gateway says that a stall's owner went away (its session ended: the stall stands on, for <c>vending.offline_limit_seconds</c>) or came back (a login or a
/// resume took the character over: the held proceeds are collected).
/// </summary>
public sealed record StallOwnerPresence(EntityId Entity, bool Away) : IIntent;

// ---- state ----

/// <summary>What observers see of an open stall (T-1024): a new object means a change. Display only.</summary>
public sealed record StallLook(long Id, string Sign);

/// <summary>
/// A player's vending stall and held proceeds (T-1024), on <see cref="Entity.Stall"/>: it travels with the entity and its proceeds are saved with the character. The
/// listed items stay in the owner's bag until they are sold, so a stall that ends for any reason (a close, a crash, a restart) has nothing to give back but the proceeds.
/// Touched only on the tick of the instance that holds the player, by the inventory.
/// </summary>
public sealed class StallState
{
    /// <summary>Whether the stall is open.</summary>
    public bool Open { get; internal set; }

    /// <summary>The open stall's id: new every time one opens, on this server run. A buy names the id its buyer saw.</summary>
    public long Id { get; internal set; }

    /// <summary>Its sign, a "Stall signs" term.</summary>
    public string Sign { get; internal set; } = StallSigns.General;

    /// <summary>The cell it stands on.</summary>
    public GridCell Cell { get; internal set; }

    /// <summary>Its listings, in the order the seller gave them.</summary>
    public List<StallListing> Listings { get; } = new();

    /// <summary>Currency held for the owner: what its sales brought, less the tax, until it is collected. Saved with the character.</summary>
    public long Proceeds;

    /// <summary>The server clock time at which the owner went away, or -1 while it is here.</summary>
    public long AwaySinceMs { get; internal set; } = -1;

    /// <summary>Why the stall closed while its owner was not there to be told (a "Stall ends" term), until it is told; else null. Saved with the character.</summary>
    public string? Ended { get; internal set; }

    /// <summary>The bag's revision the listings were last checked against.</summary>
    internal long SeenRevision = -1;

    /// <summary>The owner is to be told and paid when the inventory next ticks (it arrived or came back).</summary>
    internal bool Settle;

    /// <summary>Nothing worth keeping: closed, nothing held and nothing to tell.</summary>
    public bool IsIdle => !Open && Proceeds <= 0 && Ended is null;
}

/// <summary>A stall as it is told (T-1024): immutable, made on the tick; the gateway turns it into a message (<see cref="StallWire"/>).</summary>
public sealed record StallSnapshot(bool Open, long Id, string? Sign, IReadOnlyList<StallLine> Lines, long Proceeds, VendingBalanceDef Rules);

/// <summary>One listing in a <see cref="StallSnapshot"/>: the entry as carried, the units for sale and the price of one.</summary>
public sealed record StallLine(InventoryEntry Entry, int Quantity, long Price);

// ---- events ----

/// <summary><c>StallOpened</c>: <c>Player</c> opened stall <c>Stall</c> on <c>Cell</c>.</summary>
public sealed record StallOpened(EntityId Player, long Stall, GridCell Cell) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.StallOpened;
}

/// <summary><c>StallClosed</c>: the stall <c>Stall</c> of <c>Player</c> closed for a "Stall ends" term.</summary>
public sealed record StallClosed(EntityId Player, long Stall, string Reason) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.StallClosed;
}

/// <summary>
/// <c>StallChanged</c>: the owner's <c>stall</c> message: the stall as it stands, and what happened (<c>Notice</c> a "Stall notices" term, <c>Reason</c> a "Stall ends"
/// term for <c>closed</c>, <c>Amount</c> the currency it is about).
/// </summary>
public sealed record StallChanged(EntityId Player, StallSnapshot Stall, string? Notice = null, string? Reason = null, long Amount = 0) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.StallChanged;
}

/// <summary><c>StallShown</c>: <c>Player</c> is shown the stall of <c>Seller</c> (its <c>stall_shown</c> message).</summary>
public sealed record StallShown(EntityId Player, EntityId Seller, StallSnapshot Stall) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.StallShown;
}

/// <summary><c>StallRefused</c>: <c>Intent</c> (a <c>stall_*</c> message type) of <c>Player</c> was refused for a "Stall reasons" term; nothing changed.</summary>
public sealed record StallRefused(EntityId Player, string Intent, string Reason, long? Target = null, long? EntryId = null) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.StallRefused;
}

/// <summary>
/// <c>StallSold</c>: <c>Buyer</c> bought <c>Quantity</c> units of <c>ItemId</c> from the stall <c>Stall</c> of <c>Seller</c> at <c>AtMs</c> (server clock): the units left the
/// seller's entry <c>FromEntryId</c> and are the buyer's <c>ToEntryId</c>; the buyer paid <c>Total</c>, of which <c>Tax</c> was destroyed. <c>SellerCharacter</c> and
/// <c>BuyerCharacter</c> are the permanent character ids (null for a development login). For quests, logs and dupe audits.
/// </summary>
public sealed record StallSold(long Stall, EntityId Seller, EntityId Buyer, Guid? SellerCharacter, Guid? BuyerCharacter, long FromEntryId, long ToEntryId, string ItemId,
    int Quantity, long UnitPrice, long Total, long Tax, long AtMs) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.StallSold;
}

/// <summary>
/// One open stall as staff list it (T-1050): made on the tick, read on any thread. <c>Listings</c> is how many lines it has; <c>Away</c> true while it stands with
/// nobody playing its owner. Who the owner is (its permanent id and name) is the gateway's.
/// </summary>
public sealed record StallBoardRow(EntityId Owner, long Stall, string Sign, int Listings, bool Away);

/// <summary>What an instance answers about its players' stalls outside a tick system (T-1024): the gateway's <c>stall</c> message with every fresh view. Set by the inventory.</summary>
public sealed class InstanceStalls
{
    private static readonly IReadOnlyList<StallBoardRow> NoStalls = [];
    private IReadOnlyList<StallBoardRow> _board = NoStalls;

    internal Func<EntityId, StallSnapshot?>? Source { get; set; }

    /// <summary>The player's stall as it stands, or null when the player is not here.</summary>
    public StallSnapshot? For(EntityId player) => Source?.Invoke(player);

    /// <summary>
    /// T-1050: the stalls open on this instance, by stall number, as of the end of its last tick that changed one (an opening, a close, a sale, an owner gone or back). A
    /// copy that never changes under its reader: any thread. What staff list, without asking the tick or the database.
    /// </summary>
    public IReadOnlyList<StallBoardRow> Board
    {
        get => Volatile.Read(ref _board);
        internal set => Volatile.Write(ref _board, value.Count == 0 ? NoStalls : value);
    }
}

/// <summary>Turns a <see cref="StallSnapshot"/> into the wire's records (T-1024): display data only; the crafter's name as a trade shows it.</summary>
public static class StallWire
{
    private static readonly StallItemRecord[] NoItems = [];

    /// <summary>The rules of opening a stall, from the content.</summary>
    public static StallRulesRecord Rules(VendingBalanceDef v) => new(v.MinBaseLevel, v.MaxListings, v.MaxUnitPrice, v.MaxStallValue, v.OpenFee, v.TaxPercent, v.OfflineLimitSeconds);

    /// <summary>The listings as records.</summary>
    public static IReadOnlyList<StallItemRecord> Items(StallSnapshot stall, CrafterDirectory? crafters)
    {
        if (stall.Lines.Count == 0) return NoItems;
        var items = new StallItemRecord[stall.Lines.Count];
        for (var i = 0; i < items.Length; i++)
        {
            var (entry, quantity, price) = stall.Lines[i];
            items[i] = new StallItemRecord(entry.Id, entry.ItemId, quantity, price, entry.Cards.Count > 0 ? entry.Cards : null, entry.Refine, crafters?.NameOf(entry.Crafter));
        }
        return items;
    }

    /// <summary>The owner's <c>stall</c> message.</summary>
    public static StallMessage Own(StallSnapshot stall, CrafterDirectory? crafters, string? notice = null, string? reason = null, long amount = 0) =>
        new(stall.Open, stall.Open ? stall.Id : 0, stall.Open ? stall.Sign : null, Items(stall, crafters), stall.Proceeds, Rules(stall.Rules), notice, reason, amount);

    /// <summary>A buyer's <c>stall_shown</c> message; never the proceeds.</summary>
    public static StallShownMessage Shown(EntityId seller, string name, StallSnapshot stall, CrafterDirectory? crafters) =>
        new(seller.Value, name, stall.Id, stall.Sign ?? StallSigns.General, Items(stall, crafters), stall.Open);
}
