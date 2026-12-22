using Game.Server.World;
using Game.Server.World.Channels;
using Game.Server.World.Combat;
using Game.Server.World.Duo;
using Game.Server.World.Trade;
using Game.Server.World.Vending;
using Game.Shared.Items;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Tests.Channels;

/// <summary>
/// T-1025, channels on the tick, through the real pipeline (<see cref="ChannelRig"/>: two characters a channel, three channels): where an arrival goes, the
/// list, the switch and each of its refusals, how a channel opens and closes, and what belongs to a channel (monsters, stalls).
/// </summary>
public sealed class ChannelTests
{
    // ---- arrival -------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_channeled_map_starts_with_channel_1_alone_and_other_maps_have_none()
    {
        var rig = new ChannelRig();

        rig.World.IsChanneled(ChannelKit.Hub).ShouldBeTrue();
        rig.World.IsChanneled(ChannelKit.Field).ShouldBeFalse();
        rig.World.IsChanneled(ChannelKit.Dungeon).ShouldBeFalse();
        rig.Loads().ShouldBe("1:0");
        rig.World.GetInstance(ChannelKit.Hub).Channel.ShouldNotBeNull().Number.ShouldBe(1, "the map's instance is its channel 1");
        rig.World.GetInstance(ChannelKit.Hub).Private.ShouldBeNull("a channel is a shared instance in every other respect");
        rig.World.GetInstance(ChannelKit.Field).Channel.ShouldBeNull();
        rig.World.ChannelsOf(ChannelKit.Field).ShouldBeEmpty();
        rig.World.Instances.Count.ShouldBe(2, "the hub and the field; the dungeon is private");
    }

    [Fact]
    public void Arrivals_fill_a_channel_before_the_next_opens_and_past_the_most_channels_the_least_full_takes_them()
    {
        var rig = new ChannelRig();

        var players = rig.Join(6);

        players.Select(rig.Channel).ShouldBe([1, 1, 2, 2, 3, 3]);
        rig.Loads().ShouldBe("1:2 2:2 3:2");
        rig.World.Instances.Count(i => i.MapId == ChannelKit.Hub).ShouldBe(3);
        // Every channel is full and no more may open: nobody is refused entry to a hub. The least full takes it, the lowest number among equals.
        rig.Channel(rig.Join()).ShouldBe(1);
        rig.Channel(rig.Join()).ShouldBe(2);
        rig.Loads().ShouldBe("1:3 2:3 3:2");
        rig.Channel(rig.Join()).ShouldBe(3);
        rig.Loads().ShouldBe("1:3 2:3 3:3");
    }

    [Fact]
    public void An_arrival_takes_the_fullest_channel_that_still_has_room()
    {
        var rig = new ChannelRig(ChannelKit.Build(players: 3));
        var players = rig.Join(7);   // 1:3 2:3 3:1
        rig.Leave(players[0]);
        rig.Leave(players[1]);       // 1:1 2:3 3:1
        rig.Leave(players[3]);       // 1:1 2:2 3:1
        rig.Loads().ShouldBe("1:1 2:2 3:1");

        rig.Channel(rig.Join()).ShouldBe(2, "the fullest with room");
        rig.Channel(rig.Join()).ShouldBe(1, "then the lower number of two equally full");
    }

    [Fact]
    public void A_party_member_lands_on_its_leaders_channel_while_that_has_room()
    {
        var rig = new ChannelRig(ChannelKit.Build(players: 3));
        var crowd = rig.Join(4);                 // 1:3 2:1
        var leader = crowd[3];
        var member = rig.Join();                 // 1:3 2:2
        rig.ToField(member);                     // 1:3 2:1
        rig.Leave(crowd[0]);                     // 1:2 2:1: the fill rule would say channel 1
        rig.Rig.Party(1, leader, member);

        rig.ToHub(member);

        rig.Channel(member).ShouldBe(2, "where its leader stands");
        rig.Rig.InstanceOf(member).ShouldBeSameAs(rig.Rig.InstanceOf(leader));
        rig.Rig.Get(member).Cell.ShouldBe(ChannelKit.Exit);
        // The leader itself follows nobody.
        rig.ToField(leader);
        rig.ToHub(leader);
        rig.Channel(leader).ShouldBe(2, "back where it was");
    }

    [Fact]
    public void A_member_whose_leaders_channel_is_full_arrives_by_the_fill_rule()
    {
        var rig = new ChannelRig();
        var crowd = rig.Join(3);                 // 1:2 2:1
        var member = rig.Join();                 // 1:2 2:2
        rig.ToField(member);                     // 1:2 2:1
        rig.Rig.Party(1, crowd[0], member);      // the leader is on channel 1, which is full

        rig.ToHub(member);

        rig.Channel(member).ShouldBe(2);
        rig.Loads().ShouldBe("1:2 2:2");
    }

    [Fact]
    public void A_bonded_player_lands_on_its_duo_partners_channel_and_the_party_leader_comes_first()
    {
        var rig = new ChannelRig(ChannelKit.Build(players: 3, max: 4));
        var crowd = rig.Join(7);                 // 1:3 2:3 3:1
        var (leader, partner, mover) = (crowd[3], crowd[6], crowd[0]);
        rig.ToField(mover);                      // 1:2 2:3 3:1
        rig.Leave(crowd[4]);                     // 1:2 2:2 3:1
        rig.Rig.Duos.Set(mover, new DuoView(7, Guid.NewGuid(), partner, 1));

        rig.ToHub(mover);
        rig.Channel(mover).ShouldBe(3, "the partner's channel, though it came from channel 1 and channels 1 and 2 are fuller");

        rig.ToField(mover);
        rig.Rig.Party(1, leader, mover);
        rig.ToHub(mover);
        rig.Channel(mover).ShouldBe(2, "the party leader's channel before the duo partner's");
    }

    [Fact]
    public void A_player_who_leaves_for_another_map_or_a_dungeon_comes_back_to_its_channel()
    {
        var rig = new ChannelRig(ChannelKit.Build(players: 3));
        var crowd = rig.Join(5);                 // 1:3 2:2
        var player = crowd[4];
        rig.Leave(crowd[0]);                     // 1:2 2:2: the fill rule would say channel 1

        rig.ToField(player);
        rig.Loads().ShouldBe("1:2 2:1", "it left its channel");
        rig.ToHub(player);
        rig.Channel(player).ShouldBe(2);

        rig.Warp(player, ChannelKit.Dungeon, ChannelKit.DungeonArrival);
        rig.Rig.InstanceOf(player).Private.ShouldNotBeNull("a dungeon door works from any channel");
        rig.ToHub(player);
        rig.Channel(player).ShouldBe(2);
    }

    [Fact]
    public void A_player_whose_channel_has_closed_or_filled_comes_back_by_the_fill_rule()
    {
        var rig = new ChannelRig();
        var crowd = rig.Join(3);                 // 1:2 2:1
        var player = crowd[2];
        rig.ToField(player);
        var late = rig.Join(2);                  // 1:2 2:2
        rig.ToHub(player);
        rig.Channel(player).ShouldBe(3, "its channel filled meanwhile: a new one");

        rig.ToField(player);
        rig.Rig.Seconds(25);                     // channel 3 closes, empty
        rig.Loads().ShouldBe("1:2 2:2");
        rig.Leave(late[0]);
        rig.ToHub(player);
        rig.Channel(player).ShouldBe(2, "the channel it was on is gone: the fullest with room");
    }

    [Fact]
    public void A_login_goes_back_to_the_channel_it_left_the_world_on_for_as_long_as_it_is_remembered()
    {
        var rig = new ChannelRig(ChannelKit.Build(players: 3, rememberSeconds: 600));
        var crowd = rig.Join(4);                 // 1:3 2:1
        var player = rig.Join("ada");            // 1:3 2:2
        rig.Channel(player).ShouldBe(2);
        rig.Leave(crowd[0]);                     // 1:2 2:2
        rig.Leave(player);                       // 1:2 2:1: the fill rule would say channel 1

        var again = rig.Join("ada");
        rig.Channel(again).ShouldBe(2, "where it logged out");

        rig.Leave(again);
        rig.Clock.Advance(601_000);
        rig.Channel(rig.Join("ada")).ShouldBe(1, "remembered for remember_seconds only");
    }

    [Fact]
    public void A_login_without_a_key_or_with_remembering_off_arrives_by_the_fill_rule()
    {
        var rig = new ChannelRig(ChannelKit.Build(players: 3, rememberSeconds: 0));
        var crowd = rig.Join(4);
        var player = rig.Join("ada");
        rig.Leave(crowd[0]);
        rig.Leave(player);

        rig.Channel(rig.Join("ada")).ShouldBe(1);
    }

    // ---- the list ------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_list_names_every_open_channel_with_its_players_and_where_the_party_and_the_duo_partner_are()
    {
        var rig = new ChannelRig();
        var p = rig.Join(5);                     // 1:2 2:2 3:1
        rig.Rig.Party(1, p[0], p[1], p[2], p[4]);
        rig.Rig.Duos.Set(p[0], new DuoView(7, Guid.NewGuid(), p[3], 1));

        var list = rig.Look(p[0]);

        list.MapId.ShouldBe(ChannelKit.Hub);
        (list.Current, list.Capacity, list.CooldownSeconds).ShouldBe((1, 2, 0));
        list.Channels.ShouldBe([new ChannelRecord(1, 2, Party: 1), new ChannelRecord(2, 2, Party: 1, Duo: true), new ChannelRecord(3, 1, Party: 1)]);
        // Somebody in no party and with no bond is told the numbers alone.
        rig.Look(p[3]).Channels.ShouldBe([new ChannelRecord(1, 2), new ChannelRecord(2, 2), new ChannelRecord(3, 1)]);
        rig.Look(p[3]).Current.ShouldBe(2);
    }

    [Fact]
    public void A_map_without_channels_refuses_the_list_and_the_switch()
    {
        var rig = new ChannelRig();
        var player = rig.Join();
        rig.ToField(player);

        rig.Rig.Send(new LookChannels(player));
        rig.Switch(player, 2).ShouldBe(ChannelReasons.NotChanneled);

        rig.Rig.Of<ChannelRefused>().ShouldBe([
            new ChannelRefused(player, MessageTypes.ChannelList, ChannelReasons.NotChanneled),
            new ChannelRefused(player, MessageTypes.ChannelSwitch, ChannelReasons.NotChanneled)]);
        rig.Rig.Of<ChannelsShown>().ShouldBeEmpty();
        rig.Rig.InstanceOf(player).ChannelView.MessageFor(player).ShouldBeNull("and a fresh view there brings no list");
    }

    // ---- the switch ----------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_switch_moves_the_player_to_the_same_cell_of_the_other_channel_and_starts_the_cooldown()
    {
        var rig = new ChannelRig();
        var p = rig.Join(3);                     // 1:2 2:1
        var player = p[0];
        rig.Rig.Get(player).Cell = new GridCell(7, 7);
        rig.Clock.NowMilliseconds = 1_000_000;

        rig.Switch(player, 2).ShouldBeNull();

        rig.Channel(player).ShouldBe(2);
        rig.Rig.InstanceOf(player).ShouldBeSameAs(rig.ChannelInstance(2));
        rig.Rig.Get(player).Cell.ShouldBe(new GridCell(7, 7));
        rig.Rig.Get(player).MapId.ShouldBe(ChannelKit.Hub, "the client is told the map; the channel is in the list");
        rig.Loads().ShouldBe("1:1 2:2");
        rig.Rig.Of<ChannelSwitched>().ShouldHaveSingleItem().ShouldBe(new ChannelSwitched(player, ChannelKit.Hub, 1, 2));
        // A map change like any other: the old channel says it left, the new one that it entered.
        rig.Rig.Events.Any(e => ReferenceEquals(e.Instance, rig.ChannelInstance(1)) && e.Event is EntityLeftMap { Reason: MapChangeReason.Warp } left && left.Entity == player).ShouldBeTrue();
        rig.Rig.Events.Any(e => ReferenceEquals(e.Instance, rig.ChannelInstance(2)) && e.Event is EntityEnteredMap { Reason: MapChangeReason.Warp } entered && entered.Entity == player).ShouldBeTrue();
        rig.Rig.Get(player).ChannelReadyAtMs.ShouldBe(1_030_000);
        var list = rig.Look(player);
        (list.Current, list.CooldownSeconds).ShouldBe((2, 30));
    }

    [Fact]
    public void A_switch_is_refused_on_cooldown_and_taken_again_when_it_is_over()
    {
        var rig = new ChannelRig();
        var p = rig.Join(3);
        rig.Switch(p[0], 2).ShouldBeNull();
        rig.Clock.Advance(29_000);
        var shown = rig.Rig.Of<ChannelsShown>().Count;

        rig.Switch(p[0], 1).ShouldBe(ChannelReasons.OnCooldown);

        rig.Channel(p[0]).ShouldBe(2);
        rig.Rig.Of<ChannelsShown>().Skip(shown).ShouldHaveSingleItem().Message.CooldownSeconds.ShouldBe(1, "a refused switch is followed by the list, with the time left");
        rig.Clock.Advance(1_000);
        rig.Switch(p[0], 1).ShouldBeNull();
        rig.Channel(p[0]).ShouldBe(1);
    }

    [Fact]
    public void A_switch_to_a_channel_that_is_not_open_or_is_its_own_or_is_full_is_refused_and_starts_no_cooldown()
    {
        var rig = new ChannelRig();
        var p = rig.Join(5);                     // 1:2 2:2 3:1

        rig.Switch(p[4], 4).ShouldBe(ChannelReasons.UnknownChannel);
        rig.Switch(p[4], 0).ShouldBe(ChannelReasons.UnknownChannel);
        rig.Switch(p[4], 3).ShouldBe(ChannelReasons.SameChannel);
        var shown = rig.Rig.Of<ChannelsShown>().Count;
        rig.Switch(p[4], 1).ShouldBe(ChannelReasons.ChannelFull);

        rig.Rig.Of<ChannelsShown>().Skip(shown).ShouldHaveSingleItem().Player.ShouldBe(p[4], "the list the player chose from was stale: it gets it again");
        rig.Channel(p[4]).ShouldBe(3);
        rig.Rig.Get(p[4]).ChannelReadyAtMs.ShouldBe(0);
        rig.Loads().ShouldBe("1:2 2:2 3:1");
        rig.Leave(p[0]);
        rig.Switch(p[4], 1).ShouldBeNull("a place came free");
    }

    [Fact]
    public void Two_players_who_ask_for_the_last_place_in_one_tick_do_not_both_get_it()
    {
        var rig = new ChannelRig(ChannelKit.Build(players: 2, max: 3));
        var p = rig.Join(5);                     // 1:2 2:2 3:1
        rig.Leave(p[2]);                         // 1:2 2:1 3:1: one place on channel 2

        rig.Rig.Send(new SwitchChannel(p[0], 2));
        rig.Rig.Send(new SwitchChannel(p[4], 2));
        rig.Rig.Ticks(3);

        rig.Loads().ShouldBe("1:1 2:2 3:1");
        rig.Rig.Of<ChannelRefused>().ShouldHaveSingleItem().ShouldBe(new ChannelRefused(p[4], MessageTypes.ChannelSwitch, ChannelReasons.ChannelFull));
        rig.Channel(p[0]).ShouldBe(2);
        rig.Channel(p[4]).ShouldBe(3);
    }

    [Fact]
    public void A_dead_player_and_a_player_in_combat_do_not_switch()
    {
        var rig = new ChannelRig();
        var p = rig.Join(3);
        var player = p[0];

        rig.Rig.Get(player).InCombatUntilMs = rig.ChannelInstance(1).TickNumber * 100 + 5_000;
        rig.Switch(player, 2).ShouldBe(ChannelReasons.InCombat);
        rig.Rig.Seconds(6);
        rig.Rig.Get(player).Dead = true;
        rig.Switch(player, 2).ShouldBe(ChannelReasons.Dead, "a dead player is answered, not dropped");
        rig.Channel(player).ShouldBe(1);
        rig.Rig.Get(player).Dead = false;
        rig.Switch(player, 2).ShouldBeNull();
    }

    [Fact]
    public void A_player_with_a_trade_open_does_not_switch()
    {
        var rig = new ChannelRig();
        var p = rig.Join(3);
        rig.Rig.Send(new TradeAsk(p[0], p[1]));
        rig.Rig.Ticks(2);
        rig.Switch(p[0], 2).ShouldBeNull("an ask that has not been answered is no trade");
        rig.Clock.Advance(60_000);
        rig.Switch(p[0], 1).ShouldBeNull();
        rig.Clock.Advance(60_000);

        rig.Rig.Send(new TradeAsk(p[0], p[1]));
        rig.Rig.Ticks(2);
        rig.Rig.Send(new TradeAnswer(p[1], true));
        rig.Rig.Ticks(2);
        rig.Rig.Of<TradeChanged>().ShouldNotBeEmpty("the trade is open");

        rig.Switch(p[0], 2).ShouldBe(ChannelReasons.Trading);
        rig.Switch(p[1], 2).ShouldBe(ChannelReasons.Trading);

        rig.Rig.Send(new TradeCancel(p[0], TradeEnds.Cancelled));
        rig.Rig.Ticks(2);
        rig.Switch(p[0], 2).ShouldBeNull();
    }

    // ---- what belongs to a channel ---------------------------------------------------------------------------------------------------------------

    private static StallState OpenStall(ChannelRig rig, EntityId seller, GridCell cell)
    {
        rig.Rig.Get(seller).Cell = cell;
        rig.Rig.Get(seller).OpenService = ServiceIds.Vending;
        rig.Rig.Get(seller).ServiceBySkill = true;
        var entry = rig.Put(seller, ChannelKit.Blade);
        rig.Rig.Send(new OpenStall(seller, StallSigns.General, [new StallOffer(entry, 1, 50)]));
        rig.Rig.Ticks(2);
        rig.Rig.Of<StallRefused>().Where(r => r.Player == seller).ShouldBeEmpty();
        return rig.Rig.Get(seller).Stall.ShouldNotBeNull();
    }

    [Fact]
    public void A_stall_belongs_to_its_channel_its_owner_does_not_switch_and_the_same_cell_is_free_on_the_next_channel()
    {
        var rig = new ChannelRig();
        var p = rig.Join(4);                     // 1:2 2:2
        var (seller, neighbour, other, buyer) = (p[0], p[1], p[2], p[3]);
        var stall = OpenStall(rig, seller, ChannelKit.StallCell);
        stall.Open.ShouldBeTrue();

        rig.Leave(buyer);                        // room on channel 2
        rig.Switch(seller, 2).ShouldBe(ChannelReasons.StallOpen);
        rig.Channel(seller).ShouldBe(1);

        // The same stall cell on channel 2 is another place: a stall opens there, and channel 1's stall is not to be seen or bought from.
        OpenStall(rig, other, ChannelKit.StallCell).Open.ShouldBeTrue();
        rig.ChannelInstance(1).Players.Count(e => e.IsVending).ShouldBe(1);
        rig.ChannelInstance(2).Players.Count(e => e.IsVending).ShouldBe(1);
        var late = rig.Join();                   // channel 2
        rig.Channel(late).ShouldBe(2);
        rig.Rig.Get(late).Cell = new GridCell(ChannelKit.StallCell.X, ChannelKit.StallCell.Y + 1);
        rig.Bag(late).Currency = 1_000;
        var blade = rig.Bag(seller).Entries.Single(e => e.ItemId == ChannelKit.Blade).Id;
        rig.Rig.Send(new BuyFromStall(late, seller, stall.Id, blade, 1));
        rig.Rig.Ticks(3);
        rig.Bag(seller).Entries.ShouldContain(e => e.Id == blade, "nobody on channel 2 buys from a stall on channel 1");
        rig.Rig.Of<StallRefused>().ShouldContain(r => r.Player == late);
        // On its own channel the stall sells.
        rig.Rig.Get(neighbour).Cell = new GridCell(ChannelKit.StallCell.X, ChannelKit.StallCell.Y + 1);
        rig.Bag(neighbour).Currency = 1_000;
        rig.Rig.Send(new BuyFromStall(neighbour, seller, stall.Id, blade, 1));
        rig.Rig.Ticks(3);
        rig.Bag(neighbour).Entries.ShouldContain(e => e.ItemId == ChannelKit.Blade);
    }

    [Fact]
    public void A_stall_whose_owner_is_away_keeps_its_channel_open_and_the_channel_closes_once_the_stall_is_gone()
    {
        var rig = new ChannelRig();
        var p = rig.Join(3);                     // 1:2 2:1
        var seller = p[2];
        OpenStall(rig, seller, ChannelKit.StallCell);
        rig.Rig.Send(new StallOwnerPresence(seller, Away: true));   // its session ended: the character stands on as its stall

        rig.Rig.Seconds(60);

        rig.Loads().ShouldBe("1:2 2:1", "three times the empty time later the channel still stands: the stall is in it");
        rig.ChannelInstance(2).Dropped.ShouldBeFalse();
        rig.Rig.Get(seller).IsVending.ShouldBeTrue();
        // The owner's next login takes the character over where it stands (the gateway's part); once the character has left, the channel is empty.
        rig.Leave(seller);
        rig.Rig.Seconds(21);
        rig.Loads().ShouldBe("1:2");
    }

    [Fact]
    public void Every_channel_has_the_maps_monsters_and_a_kill_on_one_changes_nothing_on_another()
    {
        var rig = new ChannelRig();
        var p = rig.Join(3);                     // 1:2 2:1
        rig.Rig.Ticks(5);
        int Alive(int channel) => rig.ChannelInstance(channel).Entities.Count(e => e.Kind == EntityKind.Monster && !e.Dead);
        (Alive(1), Alive(2)).ShouldBe((2, 2), "the new channel's own spawner filled it");

        rig.Rig.Boost(p[2]);
        rig.Rig.Kill(p[2], ChannelKit.Rat);

        (Alive(1), Alive(2)).ShouldBe((2, 1));
        rig.ChannelInstance(2).Random.ShouldNotBeSameAs(rig.ChannelInstance(1).Random, "a random stream of its own");
    }

    // ---- opening and closing -------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void An_empty_extra_channel_closes_after_the_empty_time_and_its_number_is_given_again()
    {
        var rig = new ChannelRig(ChannelKit.Build(emptyCloseSeconds: 20));
        var p = rig.Join(5);                     // 1:2 2:2 3:1
        var (second, third) = (rig.ChannelInstance(2), rig.ChannelInstance(3));
        rig.Leave(p[2]);
        rig.Leave(p[3]);                         // channel 2 is empty; channel 3 is not
        rig.Rig.Seconds(19);
        rig.Loads().ShouldBe("1:2 2:0 3:1", "not yet");

        rig.Rig.Seconds(2);

        rig.Loads().ShouldBe("1:2 3:1");
        second.Dropped.ShouldBeTrue();
        third.Dropped.ShouldBeFalse();
        rig.Rig.Dropped.ShouldBe([second]);
        rig.World.Instances.ShouldNotContain(second);
        rig.World.TryGetChannel(ChannelKit.Hub, 2, out _).ShouldBeFalse();
        second.Entities.ShouldAllBe(e => rig.World.LocationOf(e.Id) == null, "its monsters are nowhere any more");
        // Channel 3 has room for one; then the next arrival opens a channel, which gets the free number.
        rig.Channel(rig.Join()).ShouldBe(3);
        var newcomer = rig.Join();
        rig.Channel(newcomer).ShouldBe(2);
        rig.ChannelInstance(2).ShouldNotBeSameAs(second);
        rig.ChannelInstance(2).Channel!.Serial.ShouldNotBe(second.Channel!.Serial, "another channel under the same number");
    }

    [Fact]
    public void A_channel_somebody_comes_back_to_in_time_stays_and_channel_1_never_closes()
    {
        var rig = new ChannelRig(ChannelKit.Build(emptyCloseSeconds: 20));
        var p = rig.Join(3);                     // 1:2 2:1
        rig.ToField(p[2]);
        rig.Rig.Seconds(15);
        rig.ToHub(p[2]);
        rig.Channel(p[2]).ShouldBe(2);
        rig.Rig.Seconds(15);
        rig.Loads().ShouldBe("1:2 2:1", "the empty time starts over when somebody is inside");

        foreach (var player in p) rig.Leave(player);
        rig.Rig.Seconds(25);

        rig.Loads().ShouldBe("1:0");
        rig.World.GetInstance(ChannelKit.Hub).Dropped.ShouldBeFalse();
    }

    [Fact]
    public void A_new_channel_starts_at_the_tick_of_the_instance_its_first_player_came_from()
    {
        var rig = new ChannelRig();
        rig.Join(2);
        var first = rig.ChannelInstance(1).TickNumber;

        rig.Join();

        rig.ChannelInstance(2).TickNumber.ShouldBeInRange(first, first + 3, "so the simulated times a character carries mean the same on both");
    }

    // ---- the duo teleport ----------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_duo_teleport_lands_on_the_partners_channel_while_it_has_room_and_stays_on_its_own_when_it_is_full()
    {
        var rig = new ChannelRig(ChannelKit.Build(players: 2, max: 3));
        var p = rig.Join(3);                     // 1:2 2:1
        var (caster, partner) = (p[0], p[2]);
        rig.Rig.Duos.Set(caster, new DuoView(7, Guid.NewGuid(), partner, 4));
        rig.Rig.Duos.Set(partner, new DuoView(7, Guid.NewGuid(), caster, 4));
        rig.Rig.Get(partner).Cell = new GridCell(12, 7);
        rig.Rig.Ticks(3);                        // the roster learns where the partner stands

        rig.Rig.Send(new DuoTeleport(caster));
        rig.Rig.Ticks(3);

        rig.Rig.Of<DuoRefused>().ShouldBeEmpty();
        rig.Channel(caster).ShouldBe(2);
        rig.Rig.Get(caster).Cell.ShouldBe(new GridCell(12, 7));
        rig.Rig.Of<ChannelSwitched>().ShouldHaveSingleItem().ShouldBe(new ChannelSwitched(caster, ChannelKit.Hub, 1, 2));
        rig.Rig.Get(caster).ChannelReadyAtMs.ShouldBe(0, "following the partner is not the player's own switch: no cooldown");
    }

    [Fact]
    public void The_duo_teleport_to_a_full_channel_lands_on_the_partners_cell_of_the_casters_own_channel()
    {
        var rig = new ChannelRig(ChannelKit.Build(players: 2, max: 3));
        var p = rig.Join(4);                     // 1:2 2:2
        var (caster, partner) = (p[0], p[2]);
        rig.Rig.Duos.Set(caster, new DuoView(7, Guid.NewGuid(), partner, 4));
        rig.Rig.Duos.Set(partner, new DuoView(7, Guid.NewGuid(), caster, 4));
        rig.Rig.Get(partner).Cell = new GridCell(12, 7);
        rig.Rig.Ticks(3);

        rig.Rig.Send(new DuoTeleport(caster));
        rig.Rig.Ticks(3);

        rig.Channel(caster).ShouldBe(1);
        rig.Rig.Get(caster).Cell.ShouldBe(new GridCell(12, 7));
        rig.Loads().ShouldBe("1:2 2:2");
    }
}
