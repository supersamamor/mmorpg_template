using Game.Content.Registry;
using Game.Server.Channels;
using Game.Server.Chat;
using Game.Server.World;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Network;
using Game.Tests.Vending;
using Game.Tests.World;

namespace Game.Tests.Channels;

/// <summary>
/// T-1025 over a real gateway, on the game's own content with small channels on the plaza: what a player is told and may ask. The list comes with every
/// fresh view of a channeled map, two players on two channels do not see or hear each other, a switch is a fresh view of the same map, a refusal reaches its
/// owner as <c>rejected</c> with its reason, the gate limits the rate, and a stall that stands without its owner keeps its channel for the owner's next login.
/// </summary>
[Collection(TimingCollection.Name)]   // real connections and instances on their own threads
public sealed class GatewayChannelTests
{
    /// <summary>The sample content with the plaza's channels set to these numbers.</summary>
    internal static ContentDatabase Content(int players, int max = 3, int cooldownSeconds = 0, int emptyCloseSeconds = 300)
    {
        var db = TestGrids.SampleContent;
        var plaza = db.Balance.NewCharacter.StartMapId;
        var maps = new Registry<MapDef>(db.Maps.All.Select(m => m.Id == plaza ? m with { Channels = new MapChannelsDef { Players = players, Max = max } } : m));
        var balance = db.Balance with
        {
            Channels = db.Balance.Channels with { SwitchCooldownSeconds = cooldownSeconds, EmptyCloseSeconds = emptyCloseSeconds },
            Dialogue = db.Balance.Dialogue with { RefineNeedsService = false },
        };
        return new ContentDatabase(db.Jobs, db.Skills, db.Items, db.Monsters, db.Statuses, db.Quests, db.Npcs, db.Dialogue, db.Drops, maps, db.ExpTables, db.Formulas,
            db.Elements, balance, db.Appearance, grids: db.Grids, refine: db.Refine, shops: db.Shops, outfits: db.Outfits, schedules: db.Schedules, liveEvents: db.LiveEvents,
            tracks: db.Tracks, riskModes: db.RiskModes);
    }

    private static int ChannelOf(GatewayRig rig, TestClient client) => rig.World.ChannelOf(new EntityId(client.Id));

    [Fact]
    public async Task Players_are_spread_over_channels_told_which_one_they_are_on_and_do_not_see_each_other_across_them()
    {
        await using var rig = await GatewayRig.StartAsync(content: Content(players: 1));
        using var a = await rig.JoinAsync("ada");
        using var b = await rig.JoinAsync("bo");

        (ChannelOf(rig, a), ChannelOf(rig, b)).ShouldBe((1, 2));
        var mine = await a.WaitForAsync<ChannelsMessage>();
        (mine.MapId, mine.Current, mine.Capacity).ShouldBe((rig.Start.MapId, 1, 1));
        var theirs = await b.WaitForAsync<ChannelsMessage>();
        theirs.Current.ShouldBe(2);
        theirs.Channels.ShouldBe([new ChannelRecord(1, 1), new ChannelRecord(2, 1)]);
        // Each has the map's NPCs and monsters around it, and not the other player.
        rig.World.TryGetChannel(rig.Start.MapId, 2, out var second).ShouldBeTrue();
        var first = rig.World.GetInstance(rig.Start.MapId);
        await Poll.UntilAsync(() => second!.Entities.Count(e => e.Kind == EntityKind.Npc), n => n > 0 && n == first.Entities.Count(e => e.Kind == EntityKind.Npc), "the second channel's NPCs");
        await Poll.UntilAsync(() => second!.Entities.Count(e => e.Kind == EntityKind.Monster), n => n > 0, "the second channel's monsters");
        await Poll.UntilAsync(() => b.SeenIds.Count, n => n > 1, "the second channel's view");
        a.SeenIds.ShouldNotContain(b.Id);
        b.SeenIds.ShouldNotContain(a.Id);
        rig.Gateway.SlotsInUse.ShouldBe(2, "the world's population is counted as before");

        // The list on request, as it stands.
        await a.SendAsync(new ChannelListMessage());
        (await a.WaitForAsync<ChannelsMessage>(m => m.Channels.Count == 2)).Current.ShouldBe(1);
    }

    [Fact]
    public async Task A_switch_is_a_fresh_view_of_the_same_map_on_the_other_channel_and_map_chat_is_per_channel()
    {
        await using var rig = await GatewayRig.StartAsync(content: Content(players: 2));
        rig.Gateway.Chat = new ChatService(new ChatOptions(), rig.Gateway, null, null, TimeProvider.System, rig.Log);
        using var a = await rig.JoinAsync("ada");
        using var b = await rig.JoinAsync("bo");
        using var c = await rig.JoinAsync("cy");
        (ChannelOf(rig, a), ChannelOf(rig, b), ChannelOf(rig, c)).ShouldBe((1, 1, 2));
        await Poll.UntilAsync(() => a.Seen(b.Id), seen => seen is not null, "the two on channel 1 see each other");
        var cell = a.Seen(a.Id)!.Cell;

        await a.SendAsync(new ChatMessage(ChatChannels.Map, null, "hello channel one"));
        (await b.WaitForAsync<ChatLineMessage>(l => l.Text == "hello channel one")).Name.ShouldBe("ada");

        var snapshots = b.Messages.OfType<SnapshotMessage>().Count();
        await b.SendAsync(new ChannelSwitchMessage(2));
        var list = await b.WaitForAsync<ChannelsMessage>(m => m.Current == 2);
        list.Channels.ShouldBe([new ChannelRecord(1, 1), new ChannelRecord(2, 2)]);
        await Poll.UntilAsync(() => b.Messages.OfType<SnapshotMessage>().Count(), n => n > snapshots, "the fresh view");
        var view = b.Messages.OfType<SnapshotMessage>().Last();
        (view.MapId, view.Id).ShouldBe((rig.Start.MapId, b.Id));
        view.Entities.Single(e => e.Id == b.Id).Cell.ShouldBe(cell, "the same cell");
        view.Entities.Select(e => e.Id).ShouldContain(c.Id);
        view.Entities.Select(e => e.Id).ShouldNotContain(a.Id);
        await Poll.UntilAsync(() => a.Seen(b.Id), seen => seen is null, "gone from channel 1's view");

        // Map chat follows: channel 2 hears bo, channel 1 does not.
        await b.SendAsync(new ChatMessage(ChatChannels.Map, null, "hello channel two"));
        await c.WaitForAsync<ChatLineMessage>(l => l.Text == "hello channel two");
        await a.SendAsync(new ChatMessage(ChatChannels.Map, null, "anyone here"));
        await a.WaitForAsync<ChatLineMessage>(l => l.Text == "anyone here");
        a.Messages.OfType<ChatLineMessage>().ShouldNotContain(l => l.Text == "hello channel two");
        b.Messages.OfType<ChatLineMessage>().ShouldNotContain(l => l.Text == "anyone here");
        c.Messages.OfType<ChatLineMessage>().ShouldNotContain(l => l.Text == "hello channel one" || l.Text == "anyone here");
    }

    [Fact]
    public async Task A_refused_switch_reaches_its_owner_as_rejected_with_the_reason_and_the_list()
    {
        await using var rig = await GatewayRig.StartAsync(content: Content(players: 1, cooldownSeconds: 600));
        using var a = await rig.JoinAsync("ada");
        using var b = await rig.JoinAsync("bo");
        using var c = await rig.JoinAsync("cy");

        await c.SendAsync(new ChannelSwitchMessage(9));
        (await c.WaitForAsync<RejectedMessage>(r => r.Reason == ChannelReasons.UnknownChannel)).Intent.ShouldBe(MessageTypes.ChannelSwitch);
        await c.SendAsync(new ChannelSwitchMessage(3));
        (await c.WaitForAsync<RejectedMessage>(r => r.Reason == ChannelReasons.SameChannel)).Intent.ShouldBe(MessageTypes.ChannelSwitch);
        await c.SendAsync(new ChannelSwitchMessage(1));
        (await c.WaitForAsync<RejectedMessage>(r => r.Reason == ChannelReasons.ChannelFull)).Intent.ShouldBe(MessageTypes.ChannelSwitch);
        ChannelOf(rig, c).ShouldBe(3);

        // ada leaves; cy takes its place on channel 1, and is then held by the cooldown.
        await a.SendAsync(new LogoutMessage());
        await a.WaitForByeAsync();
        await Poll.UntilAsync(() => rig.World.ChannelsOf(rig.Start.MapId)[0].Players, n => n == 0, "channel 1 empty");
        await c.SendAsync(new ChannelSwitchMessage(1));
        (await c.WaitForAsync<ChannelsMessage>(m => m.Current == 1)).CooldownSeconds.ShouldBeInRange(590, 600);
        await c.SendAsync(new ChannelSwitchMessage(3));
        (await c.WaitForAsync<RejectedMessage>(r => r.Reason == ChannelReasons.OnCooldown)).Intent.ShouldBe(MessageTypes.ChannelSwitch);
        ChannelOf(rig, c).ShouldBe(1);
        ChannelOf(rig, b).ShouldBe(2);
    }

    [Fact]
    public async Task The_gate_limits_how_often_an_account_asks()
    {
        await using var rig = await GatewayRig.StartAsync(content: Content(players: 1));
        rig.Gateway.Channels = new ChannelGate(new ChannelGateOptions { ListBurst = 2, ListsPerMinute = 1, SwitchBurst = 1, SwitchesPerMinute = 1 }, i => rig.World.TryEnqueue(i), TimeProvider.System);
        using var a = await rig.JoinAsync("ada");
        await a.WaitForAsync<ChannelsMessage>();

        for (var i = 0; i < 3; i++) await a.SendAsync(new ChannelListMessage());
        (await a.WaitForAsync<RejectedMessage>(r => r.Intent == MessageTypes.ChannelList)).Reason.ShouldBe(ChannelReasons.RateLimited);
        await a.SendAsync(new ChannelSwitchMessage(1));
        (await a.WaitForAsync<RejectedMessage>(r => r.Intent == MessageTypes.ChannelSwitch)).Reason.ShouldBe(ChannelReasons.SameChannel, "the first one reaches the tick");
        await a.SendAsync(new ChannelSwitchMessage(1));
        await a.WaitForAsync<RejectedMessage>(r => r.Intent == MessageTypes.ChannelSwitch && r.Reason == ChannelReasons.RateLimited);
    }

    [Fact]
    public async Task A_stall_without_its_owner_keeps_its_channel_and_the_owners_login_is_back_on_it()
    {
        await using var rig = await GatewayRig.StartAsync(content: Content(players: 1, emptyCloseSeconds: 1));
        using var first = await rig.JoinAsync("bo");
        var seller = await rig.JoinAsync("ada");
        ChannelOf(rig, seller).ShouldBe(2);
        var sellerId = new EntityId(seller.Id);
        await StallAsync(rig, seller);

        await seller.SendAsync(new ChannelSwitchMessage(3));
        (await seller.WaitForAsync<RejectedMessage>(r => r.Intent == MessageTypes.ChannelSwitch)).Reason.ShouldBe(ChannelReasons.StallOpen);

        await seller.SendAsync(new LogoutMessage());
        (await seller.WaitForByeAsync()).ShouldBe(ByeReasons.Logout);
        seller.Dispose();
        Poll.Until(() => rig.Gateway.OfflineStalls, n => n == 1, "the stall without its owner");
        await Task.Delay(2_500);   // more than twice the empty time
        rig.World.ChannelOf(sellerId).ShouldBe(2, "the stall is in its channel, and the channel stands");
        rig.World.ChannelsOf(rig.Start.MapId).Select(c => (c.Number, c.Players)).ShouldBe([(1, 1), (2, 1)]);
        rig.Gateway.SlotsInUse.ShouldBe(1, "and it is still nobody for the world's count");

        using var back = await rig.JoinAsync("ada");
        back.Id.ShouldBe(sellerId.Value, "the character that stood there");
        (await back.WaitForAsync<ChannelsMessage>()).Current.ShouldBe(2);
    }

    /// <summary>As <see cref="GatewayStallTests"/> opens one: the level, the skill, the walk into the stall zone, the cast, the stall.</summary>
    private static async Task StallAsync(GatewayRig rig, TestClient seller)
    {
        const string skill = "skill.plaza_vending_stall", draught = "item.healing_draught";
        var id = new EntityId(seller.Id);
        Poll.Until(() => rig.Progressions.TryGet(id, out _) && rig.Inventories.TryGet(id, out _), ok => ok, "the character's state");
        rig.Progressions.TryGet(id, out var progress).ShouldBeTrue();
        progress!.BaseLevel = Math.Max(progress.BaseLevel, rig.Content.Balance.Vending.MinBaseLevel);
        progress.Skills[skill] = 1;
        rig.Inventories.TryGet(id, out var bag).ShouldBeTrue();
        bag!.Currency += 1_000;
        var (cell, _) = StallKit.Cells(rig.Content);
        await seller.SendAsync(new MoveMessage(cell));
        Poll.Until(() => rig.World.TryGetInstanceOf(id, out var instance) && instance.TryGetEntity(id, out var e) && e.Cell.Equals(cell) ? 1 : 0, at => at == 1, "the walk into the stall zone");
        await seller.SendAsync(new UseSkillMessage(skill));
        await seller.WaitForAsync<ServiceOpenedMessage>(s => s.Service == ServiceIds.Vending);
        var entry = bag.Entries.First(e => e.ItemId == draught && e.Slot is null).Id;
        await seller.SendAsync(new StallOpenMessage(StallSigns.Supplies, [new StallOfferRecord(entry, 1, 40)]));
        await seller.WaitForAsync<StallMessage>(m => m.Notice == StallNotices.Opened);
    }
}
