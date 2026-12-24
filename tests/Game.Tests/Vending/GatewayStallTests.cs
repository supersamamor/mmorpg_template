using Game.Server.Chat;
using Game.Server.Net;
using Game.Server.Party;
using Game.Server.Vending;
using Game.Server.World;
using Game.Server.World.Vending;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Accounts;
using Game.Tests.Chat;
using Game.Tests.Network;

namespace Game.Tests.Vending;

/// <summary>
/// T-1024 over a real gateway, on the game's own content: the skill opens the vending service, a stall opens in the plaza's stall zone and shows to the others, its
/// owner logs out and the stall stands on (counted as nobody), a buyer buys from it, and the owner's next login is back at the stall with the proceeds. Also a dropped
/// connection, the time limit, another character of the account, deleting the character or the account, and the gate (rate limits and blocks).
/// </summary>
[Collection(TimingCollection.Name)]   // real connections and real waits (a grace period, the time a stall stands alone): never beside the other timing tests
public class GatewayStallTests
{
    private const string Skill = "skill.plaza_vending_stall";
    private const string Draught = "item.healing_draught";

    /// <summary>The character at the level the stall needs, knowing the skill, with coins, walks into the stall zone, casts the skill and opens a stall with its draughts.</summary>
    /// <remarks>Also T-1050's admin tests; <paramref name="cell"/> is another cell of the stall zone for a second stall.</remarks>
    internal static async Task<(StallMessage Stall, long Entry)> OpenAsync(GatewayRig rig, TestClient seller, long price = 40, int quantity = 2, GridCell? cell = null)
    {
        var id = new EntityId(seller.Id);
        var limits = rig.Content.Balance.Vending;
        Poll.Until(() => rig.Progressions.TryGet(id, out _) && rig.Inventories.TryGet(id, out _), ok => ok, "the character's state");
        rig.Progressions.TryGet(id, out var progress).ShouldBeTrue();
        progress!.BaseLevel = Math.Max(progress.BaseLevel, limits.MinBaseLevel);
        progress.Skills[Skill] = 1;
        rig.Inventories.TryGet(id, out var bag).ShouldBeTrue();
        bag!.Currency += 1_000;
        cell ??= StallKit.Cells(rig.Content).Stall;
        await seller.SendAsync(new MoveMessage(cell.Value));
        Poll.Until(() => rig.World.TryGetInstanceOf(id, out var instance) && instance.TryGetEntity(id, out var e) && e.Cell.Equals(cell.Value) ? 1 : 0, at => at == 1, "the walk into the stall zone");
        await seller.SendAsync(new UseSkillMessage(Skill));
        (await seller.WaitForAsync<ServiceOpenedMessage>(s => s.Service == ServiceIds.Vending)).Npc.ShouldBe(0, "the skill opened it: no NPC");
        var entry = bag.Entries.First(e => e.ItemId == Draught && e.Slot is null).Id;
        await seller.SendAsync(new StallOpenMessage(StallSigns.Supplies, [new StallOfferRecord(entry, quantity, price)]));
        return (await seller.WaitForAsync<StallMessage>(m => m.Notice == StallNotices.Opened), entry);
    }

    [Fact]
    public async Task A_stall_stands_on_after_its_owner_logs_out_sells_to_a_buyer_and_the_owner_logs_in_to_it_and_collects()
    {
        await using var rig = await GatewayRig.StartAsync();
        using var buyer = await rig.JoinAsync("bo");
        var seller = await rig.JoinAsync("ada");
        var rules = (await seller.WaitForAsync<StallMessage>()).Rules;   // with the first view: the rules, nothing open
        var limits = rig.Content.Balance.Vending;
        rules.ShouldBe(new StallRulesRecord(limits.MinBaseLevel, limits.MaxListings, limits.MaxUnitPrice, limits.MaxStallValue, limits.OpenFee, limits.TaxPercent, limits.OfflineLimitSeconds));

        var (opened, entry) = await OpenAsync(rig, seller);
        (opened.Open, opened.Sign, opened.Amount, opened.Proceeds).ShouldBe((true, StallSigns.Supplies, limits.OpenFee, 0));
        opened.Items.ShouldHaveSingleItem().ShouldBe(new StallItemRecord(entry, Draught, 2, 40));
        // The others see the sign on the character, and nothing else of the stall.
        Poll.Until(() => buyer.Seen(seller.Id)?.Stall, sign => sign == StallSigns.Supplies, "the stall in the buyer's view");
        var sellerId = seller.Id;

        // The owner logs out: the stall stays, and counts as nobody.
        await seller.SendAsync(new LogoutMessage());
        (await seller.WaitForByeAsync()).ShouldBe(ByeReasons.Logout);
        seller.Dispose();
        Poll.Until(() => rig.Gateway.OfflineStalls, n => n == 1, "the stall without its owner");
        rig.World.LocationOf(new EntityId(sellerId)).ShouldNotBeNull("the character is still in the world");
        rig.Gateway.SlotsInUse.ShouldBe(1, "it holds no player slot: only the buyer counts");
        rig.Gateway.CharactersInGrace.ShouldBe(0, "no grace period runs for it");
        var directory = new GatewayPartyDirectory(rig.Gateway, null);
        directory.Holds(new EntityId(sellerId)).ShouldBeFalse("not a party, duo or queue member");
        directory.Holds(new EntityId(buyer.Id)).ShouldBeTrue();
        directory.Playing(new EntityId(sellerId)).ShouldBeNull("nobody to invite, ask or whisper");
        ((IChatDirectory)rig.Gateway).Online(ChatNames.Key("ada")!).ShouldBeNull();
        ((IChatDirectory)rig.Gateway).OnMap(rig.Start.MapId).Select(p => p.Name).ShouldBe(["bo"]);
        buyer.Seen(sellerId)!.Stall.ShouldBe(StallSigns.Supplies, "still standing there");

        // A buyer looks and buys: the server's price, the seller's name, never the proceeds.
        await buyer.SendAsync(new StallViewMessage(sellerId));
        var shown = await buyer.WaitForAsync<StallShownMessage>();
        (shown.Target, shown.Name, shown.Stall, shown.Sign, shown.Open).ShouldBe((sellerId, "ada", opened.Stall, StallSigns.Supplies, true));
        shown.Items.ShouldHaveSingleItem().ShouldBe(new StallItemRecord(entry, Draught, 2, 40));
        rig.Inventories.TryGet(new EntityId(buyer.Id), out var buyerBag).ShouldBeTrue();
        buyerBag!.Currency.ShouldBe(0, "a new character has nothing");
        await buyer.SendAsync(new StallBuyMessage(sellerId, shown.Stall, entry, 1));
        (await buyer.WaitForAsync<RejectedMessage>(r => r.Intent == MessageTypes.StallBuy)).ShouldBe(new RejectedMessage(MessageTypes.StallBuy, StallReasons.CannotAfford, null, sellerId, entry));
        buyerBag.Currency = 100;
        await buyer.SendAsync(new StallBuyMessage(sellerId, shown.Stall, entry, 1));
        var bought = await buyer.WaitForAsync<InventoryChangedMessage>(c => c.Cause == InventoryChanges.StallBought);
        bought.Currency.ShouldBe(60);
        bought.Entries.ShouldContain(e => e.Item == Draught);
        (await buyer.WaitForAsync<StallShownMessage>(s => s.Items.Count == 1 && s.Items[0].Quantity == 1)).Open.ShouldBeTrue();

        // The owner logs in again (a development login finds its stall by its name): the same character, at its stall, still open, and the proceeds are collected.
        using var back = await rig.JoinAsync("ada");
        back.Id.ShouldBe(sellerId, "the character that stood there, not a new one");
        var collected = await back.WaitForAsync<StallMessage>(m => m.Notice == StallNotices.Collected);
        (collected.Amount, collected.Open, collected.Proceeds).ShouldBe((38, true, 0), "40 less 5% tax");
        collected.Items.ShouldHaveSingleItem().Quantity.ShouldBe(1);
        (await back.WaitForAsync<InventoryChangedMessage>(c => c.Cause == InventoryChanges.StallCollected)).Currency.ShouldBe(1_000 - limits.OpenFee + 38);
        rig.Gateway.OfflineStalls.ShouldBe(0);
        rig.Gateway.SlotsInUse.ShouldBe(2);
        directory.Holds(new EntityId(sellerId)).ShouldBeTrue();

        await back.SendAsync(new StallCloseMessage());
        var closed = await back.WaitForAsync<StallMessage>(m => m.Notice == StallNotices.Closed);
        (closed.Open, closed.Reason, closed.Items.Count).ShouldBe((false, StallEnds.Closed, 0));
        Poll.Until(() => buyer.Seen(sellerId)?.Stall, sign => sign is null, "the sign is gone from the buyer's view");
        // Closed, a logout is a logout again.
        await back.SendAsync(new LogoutMessage());
        (await back.WaitForByeAsync()).ShouldBe(ByeReasons.Logout);
        Poll.Until(() => rig.World.LocationOf(new EntityId(sellerId)), where => where is null, "the character left");
    }

    [Fact]
    public async Task A_dropped_connection_leaves_the_stall_and_a_resume_comes_back_to_it()
    {
        await using var rig = await GatewayRig.StartAsync(o => o with { GracePeriodMs = 200 });
        var seller = await rig.JoinAsync("ada");
        var (opened, _) = await OpenAsync(rig, seller);
        var (id, token) = (seller.Id, seller.Token);
        await seller.CloseAsync();
        Poll.Until(() => rig.Gateway.OfflineStalls, n => n == 1, "the stall without its owner");
        await Task.Delay(600);   // three grace periods
        rig.World.LocationOf(new EntityId(id)).ShouldNotBeNull("no grace period ends an open stall");
        rig.Gateway.SlotsInUse.ShouldBe(0);

        using var resumed = await rig.ResumeAsync(token);
        (await resumed.WaitForAsync<WelcomeMessage>()).Id.ShouldBe(id);
        var stall = await resumed.WaitForAsync<StallMessage>(m => m.Open);
        stall.Stall.ShouldBe(opened.Stall, "the same stall, still open");
        rig.Gateway.OfflineStalls.ShouldBe(0);
        rig.Gateway.SlotsInUse.ShouldBe(1);
    }

    [Fact]
    public async Task A_stall_left_alone_past_the_limit_closes_and_the_character_leaves_the_world()
    {
        await using var rig = await GatewayRig.StartAsync(content: StallKit.Content(v => v with { OfflineLimitSeconds = 4 }));   // long enough to see the stall standing alone first, on a busy machine too
        using var watcher = await rig.JoinAsync("bo");
        var seller = await rig.JoinAsync("ada");
        await OpenAsync(rig, seller);
        var id = seller.Id;
        Poll.Until(() => watcher.Seen(id)?.Stall, sign => sign is not null, "the stall in view");
        await seller.SendAsync(new LogoutMessage());
        await seller.WaitForByeAsync();
        seller.Dispose();
        Poll.Until(() => rig.Gateway.OfflineStalls, n => n == 1, "the stall without its owner");
        Poll.Until(() => rig.World.LocationOf(new EntityId(id)), where => where is null, "the stall expired and the character left", 20_000);
        rig.Gateway.OfflineStalls.ShouldBe(0);
        rig.Gateway.CharacterCount.ShouldBe(1);
        // The same name logs in as a new character now: nothing of the old stall is found.
        using var again = await rig.JoinAsync("ada");
        again.Id.ShouldNotBe(id);
    }

    // ---- accounts ------------------------------------------------------------------------------------------------------------------------

    private sealed class Accounts : IAsyncDisposable
    {
        public required GatewayRig Rig { get; init; }
        public required string Ada { get; init; }
        public required string Lyra { get; init; }
        public required string Mira { get; init; }

        public static async Task<Accounts> StartAsync()
        {
            var rig = await GatewayRig.StartAsync(accounts: new AccountRigOptions(new MemoryAccountStore(), new FakeHasher(), new Game.Server.Accounts.AccountLimits(), new FakeTime()));
            var ada = (await rig.Accounts!.RegisterAsync("ada", ServiceRig.Password, "a", default)).Value!.Token;
            return new Accounts
            {
                Rig = rig, Ada = ada,
                Lyra = (await rig.Accounts.CreateAsync(ada, "Lyra", default)).Value!.Id,
                Mira = (await rig.Accounts.CreateAsync(ada, "Mira", default)).Value!.Id,
            };
        }

        public async Task<TestClient> JoinAsync(string character)
        {
            var client = await Rig.PlayAsync(Ada, character);
            await client.WaitForAsync<WelcomeMessage>();
            await client.WaitForAsync<SnapshotMessage>();
            return client;
        }

        /// <summary>Lyra opens a stall and logs out: it stands without her.</summary>
        public async Task<long> LeaveStallAsync()
        {
            var lyra = await JoinAsync(Lyra);
            await OpenAsync(Rig, lyra);
            var id = lyra.Id;
            await lyra.SendAsync(new LogoutMessage());
            (await lyra.WaitForByeAsync()).ShouldBe(ByeReasons.Logout);
            lyra.Dispose();
            Poll.Until(() => Rig.Gateway.OfflineStalls, n => n == 1, "the stall without its owner");
            return id;
        }

        public ValueTask DisposeAsync() => Rig.DisposeAsync();
    }

    [Fact]
    public async Task An_account_that_logs_in_with_the_same_character_is_back_at_its_stall()
    {
        await using var s = await Accounts.StartAsync();
        var id = await s.LeaveStallAsync();
        using var back = await s.JoinAsync(s.Lyra);
        back.Id.ShouldBe(id);
        (await back.WaitForAsync<StallMessage>(m => m.Open)).Items.ShouldHaveSingleItem();
        s.Rig.Gateway.OfflineStalls.ShouldBe(0);
    }

    [Fact]
    public async Task Playing_another_character_of_the_account_closes_the_stall_and_takes_its_character_out_of_the_world()
    {
        await using var s = await Accounts.StartAsync();
        var id = await s.LeaveStallAsync();
        using var mira = await s.JoinAsync(s.Mira);
        mira.Id.ShouldNotBe(id);
        Poll.Until(() => s.Rig.World.LocationOf(new EntityId(id)), where => where is null, "Lyra left the world");
        s.Rig.Gateway.OfflineStalls.ShouldBe(0);
        s.Rig.Gateway.CharacterCount.ShouldBe(1, "an account plays one character at a time, a stall included");
    }

    [Fact]
    public async Task Deleting_the_character_closes_the_stall_it_left_standing_first()
    {
        await using var s = await Accounts.StartAsync();
        var id = await s.LeaveStallAsync();
        s.Rig.Gateway.HoldsCharacter(Guid.Parse(s.Lyra)).ShouldBeTrue();
        (await s.Rig.Accounts!.DeleteAsync(s.Ada, Guid.Parse(s.Lyra), default)).Ok.ShouldBeTrue("the stall is closed for the deletion, which is not refused as in use");
        Poll.Until(() => s.Rig.World.LocationOf(new EntityId(id)), where => where is null, "the stall's character left the world");
        s.Rig.Gateway.OfflineStalls.ShouldBe(0);
        (await (await s.Rig.PlayAsync(s.Ada, s.Lyra)).WaitForByeAsync()).ShouldBe(ByeReasons.LoginRefused, "the character is gone");
    }

    [Fact]
    public async Task Deleting_the_account_ends_the_stall_it_left_standing()
    {
        await using var s = await Accounts.StartAsync();
        var id = await s.LeaveStallAsync();
        (await s.Rig.Accounts!.DeleteAccountAsync(s.Ada, ServiceRig.Password, "a", default)).Ok.ShouldBeTrue();
        Poll.Until(() => s.Rig.World.LocationOf(new EntityId(id)), where => where is null, "the stall's character left the world");
        s.Rig.Gateway.OfflineStalls.ShouldBe(0);
        s.Rig.Gateway.CharacterCount.ShouldBe(0);
    }

    // ---- the gate ------------------------------------------------------------------------------------------------------------------------

    private readonly List<IIntent> _queued = new();
    private readonly HashSet<(EntityId Buyer, EntityId Seller)> _blocked = new();
    private readonly FakeTime _time = new() { Now = new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero) };

    private StallGate Gate(StallGateOptions? options = null) => new(options ?? new StallGateOptions(), (buyer, seller) => _blocked.Contains((buyer.Character, seller)), _queued.Add, _time);

    private static ChatPeer Peer(long id, string name) => new(new EntityId(id), name, Guid.NewGuid(), Guid.NewGuid(), "map.x", new ListSink());

    private static RejectedMessage? Refusal(ChatPeer peer) => ((ListSink)peer.Sink).Messages.OfType<RejectedMessage>().LastOrDefault();

    [Fact]
    public void A_look_or_a_purchase_goes_to_the_tick_unless_one_blocks_the_other_or_it_is_the_buyers_own_stall()
    {
        var gate = Gate();
        var bo = Peer(2, "Bo");
        gate.View(bo, new StallViewMessage(1));
        gate.Buy(bo, new StallBuyMessage(1, 7, 17, 2));
        _queued.ShouldBe([new ViewStall(new EntityId(2), new EntityId(1)), new BuyFromStall(new EntityId(2), new EntityId(1), 7, 17, 2)]);
        _blocked.Add((bo.Character, new EntityId(1)));   // either way: the gateway's answer covers both
        gate.View(bo, new StallViewMessage(1));
        Refusal(bo).ShouldBe(new RejectedMessage(MessageTypes.StallView, StallReasons.Blocked, null, 1));
        gate.Buy(bo, new StallBuyMessage(1, 7, 17, 2));
        Refusal(bo).ShouldBe(new RejectedMessage(MessageTypes.StallBuy, StallReasons.Blocked, null, 1));
        gate.Buy(bo, new StallBuyMessage(2, 7, 17, 2));
        Refusal(bo)!.Reason.ShouldBe(StallReasons.OwnStall);
        _queued.Count.ShouldBe(2, "nothing refused reaches the tick");
    }

    [Fact]
    public void Openings_and_purchases_are_limited_per_account_each_with_its_own_bucket()
    {
        var gate = Gate(new StallGateOptions { OpenBurst = 2, OpensPerMinute = 6, BuyBurst = 3, BuysPerMinute = 60 });
        var (ada, bo) = (Peer(1, "Ada"), Peer(2, "Bo"));
        var open = new StallOpenMessage(StallSigns.General, [new StallOfferRecord(17, 3, 250)]);
        gate.Open(ada, open);
        gate.Open(ada, open);
        gate.Open(ada, open);
        _queued.Count.ShouldBe(2);
        var first = _queued[0].ShouldBeOfType<OpenStall>();
        (first.Entity, first.Sign).ShouldBe((new EntityId(1), StallSigns.General));
        first.Offers.ShouldHaveSingleItem().ShouldBe(new Game.Shared.Items.StallOffer(17, 3, 250));
        Refusal(ada).ShouldBe(new RejectedMessage(MessageTypes.StallOpen, StallReasons.RateLimited, null));
        for (var i = 0; i < 4; i++) gate.Buy(bo, new StallBuyMessage(1, 7, 17, 1));
        _queued.Count.ShouldBe(5, "three purchases of the burst");
        Refusal(bo)!.Reason.ShouldBe(StallReasons.RateLimited);
        gate.View(bo, new StallViewMessage(1));
        _queued.Count.ShouldBe(5, "looks share the buyer's bucket");
        gate.View(ada, new StallViewMessage(2));
        _queued.Count.ShouldBe(6, "another account has its own, and an opening took nothing from it");
        _time.Now = _time.Now.AddSeconds(10);
        gate.Open(ada, open);
        gate.Buy(bo, new StallBuyMessage(1, 7, 17, 1));
        _queued.Count.ShouldBe(8);
    }

    [Fact]
    public void Gate_options_read_the_environment_and_refuse_unusable_values()
    {
        var options = StallGateOptions.FromEnvironment(name => name switch { "GAME_VENDING_OPEN_BURST" => "5", "GAME_VENDING_BUYS_PER_MINUTE" => "12.5", _ => null }, out var error);
        error.ShouldBeNull();
        (options!.OpenBurst, options.BuysPerMinute, options.OpensPerMinute, options.BuyBurst).ShouldBe((5, 12.5, 4, 20));
        StallGateOptions.FromEnvironment(name => name == "GAME_VENDING_BUY_BURST" ? "many" : null, out error).ShouldBeNull();
        error!.ShouldContain("GAME_VENDING_BUY_BURST");
        StallGateOptions.FromEnvironment(name => name == "GAME_VENDING_OPEN_BURST" ? "0" : null, out error).ShouldBeNull();
        error.ShouldNotBeNull();
        new StallGateOptions().Problems().ShouldBeEmpty();
    }

    [Fact]
    public async Task The_gateways_block_check_reads_both_lists_and_knows_a_seller_who_is_away()
    {
        await using var rig = await GatewayRig.StartAsync();
        using var bo = await rig.JoinAsync("bo");
        // Without chat there are no block lists: nothing is blocked. (With them, ChatService.Blocks is asked both ways: ChatServiceTests cover its answer.)
        rig.Gateway.StallBlocked(new ChatPeer(new EntityId(bo.Id), "bo", null, null, null, new ListSink()), new EntityId(bo.Id + 100)).ShouldBeFalse();
        rig.Gateway.Stalls = new StallGate(new StallGateOptions(), rig.Gateway.StallBlocked, i => rig.Gateway.Enqueue(i), TimeProvider.System);
        await bo.SendAsync(new StallViewMessage(bo.Id + 100));
        (await bo.WaitForAsync<RejectedMessage>(r => r.Intent == MessageTypes.StallView)).Reason.ShouldBe(StallReasons.StallClosed, "through the gate and on to the tick, which finds no stall");
    }
}
