using System.Globalization;
using Game.Server.Chat;
using Game.Server.Net;
using Game.Server.World;
using Game.Server.World.Vending;
using Game.Shared.Items;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Server.Vending;

/// <summary>
/// The stall gate's settings (T-1024): how often an account may open stalls, and look at and buy from them. Server configuration, not game content: it protects the
/// server from floods and makes a stall a poor tool for moving currency quickly; who may open one, what it may list and at what price are game rules, in
/// <c>balance.yaml</c> <c>vending</c>. Each has a default here and can be set with <c>GAME_VENDING_&lt;NAME&gt;</c>.
/// </summary>
public sealed record StallGateOptions
{
    /// <summary>The environment-variable prefix.</summary>
    public const string EnvPrefix = "GAME_VENDING_";

    /// <summary>Stall openings an account gets back per minute (the bucket's refill).</summary>
    public double OpensPerMinute { get; init; } = 4;

    /// <summary>Stall openings an account may send at once (the bucket's size).</summary>
    public int OpenBurst { get; init; } = 2;

    /// <summary>Looks and purchases (together) an account gets back per minute.</summary>
    public double BuysPerMinute { get; init; } = 60;

    /// <summary>Looks and purchases an account may send at once.</summary>
    public int BuyBurst { get; init; } = 20;

    /// <summary>The defaults with whatever the environment sets (<c>GAME_VENDING_OPENS_PER_MINUTE</c>, <c>_OPEN_BURST</c>, <c>_BUYS_PER_MINUTE</c>, <c>_BUY_BURST</c>); null with an error for a value that does not parse.</summary>
    public static StallGateOptions? FromEnvironment(Func<string, string?> environment, out string? error)
    {
        error = null;
        var options = new StallGateOptions();
        try
        {
            if (environment(EnvPrefix + "OPENS_PER_MINUTE") is { Length: > 0 } a) options = options with { OpensPerMinute = Number(a, "OPENS_PER_MINUTE") };
            if (environment(EnvPrefix + "OPEN_BURST") is { Length: > 0 } b) options = options with { OpenBurst = Whole(b, "OPEN_BURST") };
            if (environment(EnvPrefix + "BUYS_PER_MINUTE") is { Length: > 0 } c) options = options with { BuysPerMinute = Number(c, "BUYS_PER_MINUTE") };
            if (environment(EnvPrefix + "BUY_BURST") is { Length: > 0 } d) options = options with { BuyBurst = Whole(d, "BUY_BURST") };
        }
        catch (FormatException e)
        {
            error = e.Message;
            return null;
        }
        if (options.Problems() is { Count: > 0 } problems)
        {
            error = problems[0];
            return null;
        }
        return options;

        static double Number(string text, string name) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : throw new FormatException($"'{text}' is not a valid {EnvPrefix}{name}");

        static int Whole(string text, string name) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : throw new FormatException($"'{text}' is not a valid {EnvPrefix}{name}");
    }

    /// <summary>Problems that make these settings unusable (the server refuses to start), or none.</summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (!(OpensPerMinute > 0) || OpenBurst < 1) problems.Add("vending: opens per minute and the open burst must be above 0");
        if (!(BuysPerMinute > 0) || BuyBurst < 1) problems.Add("vending: buys per minute and the buy burst must be above 0");
        return problems;
    }
}

/// <summary>
/// What a stall intent goes through before it reaches the tick (T-1024): the per-account rate limits (<see cref="StallGateOptions"/>), and for a look or a purchase
/// the block lists (T-901), both ways: the seller's account blocking the buyer's character or the buyer's the seller's refuses it (<c>blocked</c>). The seller may be
/// away: its account's list is kept while its stall stands. Everything else (the zone, the listings, the range, the money, the bag) is the inventory's, on the tick.
/// Thread-safe.
/// </summary>
public sealed class StallGate(StallGateOptions options, Func<ChatPeer, EntityId, bool> blocked, Action<IIntent> enqueue, TimeProvider time)
{
    private readonly ChatLimits _opens = new(new ChatOptions { LinesPerMinute = options.OpensPerMinute, Burst = options.OpenBurst }, time);
    private readonly ChatLimits _buys = new(new ChatOptions { LinesPerMinute = options.BuysPerMinute, Burst = options.BuyBurst }, time);

    /// <summary>Handles <c>stall_open</c> of <paramref name="seller"/> (a character that plays now).</summary>
    public void Open(ChatPeer seller, StallOpenMessage open)
    {
        if (!_opens.TryTake(Key(seller), out _))
        {
            Refuse(seller, MessageTypes.StallOpen, StallReasons.RateLimited, null);
            return;
        }
        var offers = new StallOffer[open.Items.Count];
        for (var i = 0; i < offers.Length; i++) offers[i] = new StallOffer(open.Items[i].Entry, open.Items[i].Quantity, open.Items[i].Price);
        enqueue(new OpenStall(seller.Character, open.Sign, offers));
    }

    /// <summary>Handles <c>stall_view</c> of <paramref name="buyer"/>.</summary>
    public void View(ChatPeer buyer, StallViewMessage view)
    {
        if (Pass(buyer, MessageTypes.StallView, view.Target)) enqueue(new ViewStall(buyer.Character, new EntityId(view.Target)));
    }

    /// <summary>Handles <c>stall_buy</c> of <paramref name="buyer"/>.</summary>
    public void Buy(ChatPeer buyer, StallBuyMessage buy)
    {
        if (Pass(buyer, MessageTypes.StallBuy, buy.Target)) enqueue(new BuyFromStall(buyer.Character, new EntityId(buy.Target), buy.Stall, buy.Entry, buy.Quantity));
    }

    private bool Pass(ChatPeer buyer, string intent, long target)
    {
        if (!_buys.TryTake(Key(buyer), out _))
        {
            Refuse(buyer, intent, StallReasons.RateLimited, target);
            return false;
        }
        if (target == buyer.Character.Value)
        {
            Refuse(buyer, intent, StallReasons.OwnStall, target);
            return false;
        }
        if (blocked(buyer, new EntityId(target)))
        {
            Refuse(buyer, intent, StallReasons.Blocked, target);
            return false;
        }
        return true;
    }

    private static string Key(ChatPeer peer) => peer.AccountId is { } account ? ChatLimits.Of(account) : ChatLimits.Of(peer.Character);

    private static void Refuse(ChatPeer to, string intent, string reason, long? target)
    {
        var message = new RejectedMessage(intent, reason, null, target);
        to.Sink.Post(message, ProtocolJson.ToBytes(message));
    }
}
