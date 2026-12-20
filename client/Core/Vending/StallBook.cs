using System;
using System.Collections.Generic;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Client.Core.Vending;

/// <summary>
/// Vending stalls as the client holds them (T-1024): the own stall and the rules of opening one as the server last said (<c>stall</c>), the stall of another player
/// it is looking at (<c>stall_shown</c>), and the list the player is putting together before opening (a draft: which entries, how many, at what price). In memory
/// only, emptied at every login. The client decides nothing: what may be listed, the fee, the tax, what a purchase costs and whether it happened are the server's;
/// the draft is only what the player typed, sent as it is. Pure; the HUD redraws when <see cref="Version"/> moves.
/// </summary>
public sealed class StallBook
{
    private static readonly IReadOnlyList<string> Signs = StallSigns.All.Ordered;
    private readonly Dictionary<long, (int Quantity, long Price)> _draft = new();

    /// <summary>Moves on every change.</summary>
    public int Version { get; private set; }

    /// <summary>Moves when something happened that the stall window should open for: the vending service opened, the own stall opened, another's stall was shown.</summary>
    public int Asked { get; private set; }

    /// <summary>The own stall as the server last said it; null until its first word.</summary>
    public StallMessage? Own { get; private set; }

    /// <summary>The stall of another player being looked at, or null.</summary>
    public StallShownMessage? Shown { get; private set; }

    /// <summary>True from the moment the vending service opened until the stall opens or the player gives up: the window shows the list to put together.</summary>
    public bool SettingUp { get; private set; }

    /// <summary>The sign chosen for the stall to open, a "Stall signs" term.</summary>
    public string Sign { get; private set; } = StallSigns.General;

    /// <summary>True while the own stall is open.</summary>
    public bool IsOpen => Own is { Open: true };

    /// <summary>Entries in the draft with a quantity above 0.</summary>
    public int DraftCount
    {
        get
        {
            var count = 0;
            foreach (var line in _draft.Values)
                if (line.Quantity > 0) count++;
            return count;
        }
    }

    /// <summary>The own stall as it stands (replaces what was there). One that is open ends the setting up, and asks for the window when it has just opened or is first heard of.</summary>
    public void Apply(StallMessage stall)
    {
        if (stall == null) throw new ArgumentNullException(nameof(stall));
        var wasOpen = IsOpen;
        Own = stall;
        if (stall.Open)
        {
            SettingUp = false;
            _draft.Clear();
            if (!wasOpen) Asked++;
        }
        Version++;
    }

    /// <summary>Another player's stall as it stands; one that closed stays shown, empty, until the window is closed.</summary>
    public void Apply(StallShownMessage shown)
    {
        if (shown == null) throw new ArgumentNullException(nameof(shown));
        if (Shown is null || Shown.Target != shown.Target || Shown.Stall != shown.Stall) Asked++;
        Shown = shown;
        Version++;
    }

    /// <summary>The vending service opened (the skill): the window shows the list to put together, unless a stall is open already.</summary>
    public void BeginSetup()
    {
        Shown = null;
        SettingUp = !IsOpen;
        Asked++;
        Version++;
    }

    /// <summary>The player closed the window: nothing is being set up or looked at any more. An open stall stays open: only the server closes it.</summary>
    public void Dismiss()
    {
        if (!SettingUp && Shown is null) return;
        SettingUp = false;
        Shown = null;
        Version++;
    }

    /// <summary>The window is asked for again (the player tapped its own character while its stall is open).</summary>
    public void Ask()
    {
        Asked++;
        Version++;
    }

    /// <summary>The next sign of the list, round and round.</summary>
    public void NextSign()
    {
        var at = 0;
        for (var i = 0; i < Signs.Count; i++)
            if (Signs[i] == Sign) at = i;
        Sign = Signs[(at + 1) % Signs.Count];
        Version++;
    }

    /// <summary>The draft's units of <paramref name="entry"/> (0: not listed).</summary>
    public int QuantityOf(long entry) => _draft.TryGetValue(entry, out var line) ? line.Quantity : 0;

    /// <summary>The draft's price of one unit of <paramref name="entry"/> (0: none typed yet).</summary>
    public long PriceOf(long entry) => _draft.TryGetValue(entry, out var line) ? line.Price : 0;

    /// <summary>Sets the draft's units of <paramref name="entry"/>, from 0 to <paramref name="carried"/>.</summary>
    public void SetQuantity(long entry, int quantity, int carried)
    {
        quantity = Math.Max(0, Math.Min(quantity, carried));
        _draft.TryGetValue(entry, out var line);
        if (line.Quantity == quantity) return;
        _draft[entry] = (quantity, line.Price);
        Version++;
    }

    /// <summary>Sets the draft's price of one unit of <paramref name="entry"/> (as typed; the server checks it).</summary>
    public void SetPrice(long entry, long price)
    {
        price = Math.Max(0, price);
        _draft.TryGetValue(entry, out var line);
        if (line.Price == price) return;
        _draft[entry] = (line.Quantity, price);
        Version++;
    }

    /// <summary>What <c>stall_open</c> would send now: every drafted entry that is still carried, with a quantity and a price, in bag order.</summary>
    public List<StallOfferRecord> Offers(IReadOnlyList<InventoryEntryRecord> bag)
    {
        var offers = new List<StallOfferRecord>();
        if (bag == null) return offers;
        for (var i = 0; i < bag.Count; i++)
        {
            if (bag[i].Slot is not null || !_draft.TryGetValue(bag[i].Id, out var line) || line.Quantity < 1 || line.Price < 1) continue;
            offers.Add(new StallOfferRecord(bag[i].Id, Math.Min(line.Quantity, bag[i].Quantity), line.Price));
        }
        return offers;
    }

    /// <summary>Forgets everything (a new login, back on the login screen).</summary>
    public void Clear()
    {
        Own = null;
        Shown = null;
        SettingUp = false;
        Sign = StallSigns.General;
        _draft.Clear();
        Version++;
    }
}
