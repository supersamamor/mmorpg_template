using Game.Server.DungeonQueue;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.DungeonQueue;
using Game.Server.World.Instances;
using Game.Server.World.Inventory;
using Game.Shared.Definitions;
using Game.Shared.Progression;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.Calendar;
using Game.Tests.Instances;

namespace Game.Tests.DungeonQueue;

/// <summary>
/// T-1021's queue service with the world under it (the whole server pipeline, ticked by hand): joining and every refusal, matching in order, a party queued
/// together, the confirm, decline and timeout paths, blocks, leaving the world while queued, the lockout, the short-role rule and its bonus (fixed when the
/// character joined, paid on that run only, cut at the live events' cap), the job change rule, the way in for a character in combat, and that a run repeats.
/// </summary>
public sealed class QueueServiceTests
{
    private const string Dungeon = InstanceKit.Dungeon;

    // ---- joining, matching, entering ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_tank_and_a_damage_dealer_are_matched_confirm_and_enter_one_instance_as_one_party()
    {
        var rig = new QueueRig();
        var (tank, dealer) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"));

        rig.QueueUp(tank);
        rig.Notices(tank).ShouldBe([QueueNotices.Queued]);
        var waiting = rig.Status(tank);
        (waiting.State, waiting.Role).ShouldBe((QueueStates.Queued, JobRoles.Tank));
        var listed = waiting.Dungeons.ShouldHaveSingleItem();
        (listed.Id, listed.Name, listed.Queued, listed.MinLevel, listed.MaxLevel).ShouldBe((Dungeon, "Test Dungeon", true, 10, 50));
        listed.Needs.ShouldBe([new QueueSlotRecord(JobRoles.Tank, 1), new QueueSlotRecord(QueueSlotRoles.Any, 1)]);
        rig.Match(tank).ShouldBeNull("one tank is not a group");

        rig.QueueUp(dealer);
        var found = rig.Match(dealer)!;
        (found.Id, found.Name, found.Size).ShouldBe((Dungeon, "Test Dungeon", 2));
        found.ExpiresInSeconds.ShouldBe(30);
        rig.Status(dealer).State.ShouldBe(QueueStates.Matched);
        rig.Status(tank).State.ShouldBe(QueueStates.Matched);
        rig.MapOf(tank).ShouldBe(InstanceKit.Hub, "nobody moves before everybody confirmed");

        rig.Answer(tank);
        rig.World.Parties.Of(tank.Character).ShouldBeNull("one confirmation is not enough");
        rig.Answer(dealer);
        rig.World.TickUntil(() => rig.MapOf(tank) == Dungeon && rig.MapOf(dealer) == Dungeon, 50, "both inside");

        var party = rig.World.Parties.Of(tank.Character)!;
        party.Members.ShouldBe([tank.Character, dealer.Character]);
        party.Leader.ShouldBe(tank.Character, "who waited longest leads");
        rig.World.InstanceOf(dealer.Character).ShouldBeSameAs(rig.World.InstanceOf(tank.Character));
        rig.World.Private.Count().ShouldBe(1, "one fresh instance for the group, through the door's own admission");
        rig.Entity(tank).Cell.ShouldBe(InstanceKit.DungeonRespawn, "the arrival cell is the map's respawn cell");
        rig.Notices(dealer).ShouldContain(QueueNotices.Entering);
        rig.Said(dealer).OfType<QueueNoticeMessage>().Last(n => n.Notice == QueueNotices.Entering).Name.ShouldBe("Test Dungeon");
        rig.Said(dealer).OfType<PartyMessage>().Last().Members.Select(m => m.Name).ShouldBe(["Tess", "Dan"]);
        rig.Pulse();
        rig.Status(tank).State.ShouldBe(QueueStates.Idle);
        rig.Queue.QueuedCount.ShouldBe(0);
        rig.World.Queue.AnyTravel.ShouldBeFalse("the way in is done with once they are inside");
    }

    [Fact]
    public void Who_is_outside_the_level_range_is_refused_and_the_ends_of_the_range_are_inside()
    {
        var rig = new QueueRig();
        var (low, high, lowest, highest) = (rig.Join("Low", QueueRig.Tank, 9), rig.Join("High", QueueRig.Tank, 51), rig.Join("Ten", QueueRig.Tank, 10), rig.Join("Fifty", level: 50));

        rig.QueueUp(low, Dungeon);
        rig.QueueUp(high);
        (rig.Refusal(low)!.Intent, rig.Refusal(low)!.Reason, rig.Refusal(low)!.Name).ShouldBe((MessageTypes.QueueJoin, QueueReasons.Level, null));
        rig.Refusal(high)!.Reason.ShouldBe(QueueReasons.Level);
        rig.Queue.QueuedCount.ShouldBe(0);

        rig.QueueUp(lowest);
        rig.QueueUp(highest);
        rig.Match(lowest).ShouldNotBeNull();
        rig.Match(highest).ShouldNotBeNull();
    }

    [Fact]
    public void What_cannot_be_done_is_refused_with_its_reason()
    {
        var rig = new QueueRig();
        var tank = rig.Join("Tess", QueueRig.Tank);

        rig.Queue.Handle(tank, new QueueJoinMessage(["map.t_hub"]));
        rig.Refusal(tank)!.Reason.ShouldBe(QueueReasons.NoDungeon, "the hub has no queue");
        rig.Queue.Handle(tank, new QueueLeaveMessage());
        (rig.Refusal(tank)!.Intent, rig.Refusal(tank)!.Reason).ShouldBe((MessageTypes.QueueLeave, QueueReasons.NotQueued));
        rig.Queue.Handle(tank, new QueueAnswerMessage(true));
        (rig.Refusal(tank)!.Intent, rig.Refusal(tank)!.Reason).ShouldBe((MessageTypes.QueueAnswer, QueueReasons.NoMatch));

        rig.QueueUp(tank);
        rig.QueueUp(tank);
        rig.Refusal(tank)!.Reason.ShouldBe(QueueReasons.AlreadyQueued);
        rig.Queue.QueuedCount.ShouldBe(1);

        rig.Queue.Handle(tank, new QueueLeaveMessage());
        rig.Notices(tank).Last().ShouldBe(QueueNotices.Left);
        rig.Status(tank).State.ShouldBe(QueueStates.Idle);
        rig.World.Queue.IsQueued(tank.Character).ShouldBeFalse();
    }

    [Fact]
    public void Too_many_requests_are_refused_for_a_while()
    {
        var world = new QueueRig();
        var queue = new QueueService(world.Content, new QueueOptions { RequestBurst = 2, RequestsPerMinute = 6 }, world.World.Queue, world.World.Parties, world.Party, world.Directory,
            world.Time, world.World.Clock, world.World.Log);
        var tank = world.Join("Tess", QueueRig.Tank);
        queue.Handle(tank, new QueueLookMessage());
        queue.Handle(tank, new QueueLookMessage());
        queue.Handle(tank, new QueueJoinMessage([]));
        var refused = world.Refusal(tank)!;
        (refused.Intent, refused.Reason).ShouldBe((MessageTypes.QueueJoin, QueueReasons.RateLimited));
        refused.RetryAfterSeconds.ShouldNotBeNull();
    }

    [Fact]
    public void A_look_says_the_role_the_marks_and_why_a_dungeon_is_closed_without_queueing()
    {
        var rig = new QueueRig();
        var (tank, low) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Low", QueueRig.Healer, 3));

        rig.Queue.Handle(tank, new QueueLookMessage());
        rig.Queue.Handle(low, new QueueLookMessage());
        rig.Pulse();

        var mine = rig.Status(tank);
        (mine.State, mine.Role, mine.WaitedSeconds).ShouldBe((QueueStates.Idle, JobRoles.Tank, 0));
        mine.Dungeons.Single().Short.ShouldBe([JobRoles.Tank], "nobody waits: the role the group names is in short supply");
        mine.Dungeons.Single().Closed.ShouldBeNull();
        (mine.Offer!.Name, mine.Offer.Text).ShouldBe(("Hazard Pay", "Urgent hiring: +30% pay and loot on this run."));
        mine.Bonus.ShouldBeNull();
        var theirs = rig.Status(low);
        (theirs.Role, theirs.Dungeons.Single().Closed).ShouldBe((JobRoles.Healer, QueueReasons.Level));
        rig.Queue.QueuedCount.ShouldBe(0);

        // With a tank waiting, tanks are no longer short there.
        rig.QueueUp(tank);
        rig.Queue.Handle(low, new QueueLookMessage());
        rig.Pulse();
        rig.Status(low).Dungeons.Single().Short.ShouldBeEmpty();
    }

    // ---- parties -----------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_party_queues_through_its_leader_is_matched_whole_and_every_member_confirms()
    {
        var rig = new QueueRig();
        var (tank, dealer) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"));
        rig.MakeParty(tank, dealer);
        var before = rig.World.Parties.Of(tank.Character)!.Id;

        rig.QueueUp(dealer);
        rig.Refusal(dealer)!.Reason.ShouldBe(QueueReasons.NotLeader);

        rig.QueueUp(tank);
        rig.Status(dealer).State.ShouldBe(QueueStates.Matched, "the party fills the group by itself");
        rig.Match(dealer).ShouldNotBeNull("each member is asked");
        rig.Queue.Handle(dealer, new QueueLeaveMessage());
        rig.Refusal(dealer)!.Reason.ShouldBe(QueueReasons.NotLeader, "the leader takes the party out of the queue");

        rig.Answer(tank);
        rig.MapOf(tank).ShouldBe(InstanceKit.Hub);
        rig.Answer(dealer);
        rig.World.TickUntil(() => rig.MapOf(tank) == Dungeon && rig.MapOf(dealer) == Dungeon, 50, "both inside");
        rig.World.Parties.Of(dealer.Character)!.Id.ShouldBe(before, "the party they queued as");
        rig.World.InstanceOf(dealer.Character).ShouldBeSameAs(rig.World.InstanceOf(tank.Character));
    }

    [Fact]
    public void A_party_joins_singles_who_then_belong_to_it()
    {
        var content = QueueRig.Build(new MapQueueDef
        {
            Composition = [new QueueSlotDef { Role = JobRoles.Tank, Count = 1 }, new QueueSlotDef { Role = JobRoles.Healer, Count = 1 }, new QueueSlotDef { Role = QueueSlotRoles.Any, Count = 1 }],
            MinLevel = 1,
        });
        var rig = new QueueRig(content);
        var (healer, tank, dealer) = (rig.Join("Hana", QueueRig.Healer), rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"));
        rig.MakeParty(tank, dealer);
        var party = rig.World.Parties.Of(tank.Character)!.Id;

        rig.QueueUp(healer);   // the single waits longest
        rig.QueueUp(tank);
        foreach (var member in new[] { healer, tank, dealer }) rig.Answer(member);
        rig.World.TickUntil(() => new[] { healer, tank, dealer }.All(m => rig.MapOf(m) == Dungeon), 50, "all three inside");

        var now = rig.World.Parties.Of(healer.Character)!;
        (now.Id, now.Leader).ShouldBe((party, tank.Character), "the single joined the party that queued together; its leader leads");
        now.Members.ShouldBe([tank.Character, dealer.Character, healer.Character]);
        rig.World.Private.Count().ShouldBe(1);
    }

    [Fact]
    public void A_party_that_does_not_fit_or_has_a_member_who_may_not_enter_is_refused_and_says_who()
    {
        var rig = new QueueRig();
        var (tank, dealer, third, low) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"), rig.Join("Cy"), rig.Join("Low", level: 4));

        rig.MakeParty(tank, dealer, third);
        rig.QueueUp(tank);
        rig.Refusal(tank)!.Reason.ShouldBe(QueueReasons.PartyTooLarge, "three for a group of two");
        rig.Party.Handle(third, new PartyLeaveMessage());
        rig.Party.Handle(dealer, new PartyLeaveMessage());

        rig.MakeParty(tank, low);
        rig.QueueUp(tank);
        (rig.Refusal(tank)!.Reason, rig.Refusal(tank)!.Name).ShouldBe((QueueReasons.Level, "Low"));

        rig.Directory.Drop(low);   // its connection dropped: in its grace period, still a member
        rig.QueueUp(tank);
        rig.Refusal(tank)!.Reason.ShouldBe(QueueReasons.MemberAway);
        rig.Queue.QueuedCount.ShouldBe(0);
    }

    [Fact]
    public void A_party_that_changes_while_queued_leaves_the_queue()
    {
        var content = QueueRig.Build(new MapQueueDef
        {
            Composition = [new QueueSlotDef { Role = JobRoles.Tank, Count = 1 }, new QueueSlotDef { Role = JobRoles.Healer, Count = 1 }, new QueueSlotDef { Role = QueueSlotRoles.Any, Count = 1 }],
        });
        var rig = new QueueRig(content);
        var (tank, dealer, other) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"), rig.Join("Cy"));
        rig.MakeParty(tank, dealer);
        rig.QueueUp(tank);
        rig.Queue.QueuedCount.ShouldBe(2);

        rig.Party.Handle(dealer, new PartyLeaveMessage());
        rig.Pulse();
        rig.Queue.QueuedCount.ShouldBe(0);
        rig.Notices(tank).Last().ShouldBe(QueueNotices.PartyChanged);
        rig.Notices(dealer).Last().ShouldBe(QueueNotices.PartyChanged);

        // And a single who is taken into a party while it waits.
        rig.QueueUp(other);
        rig.MakeParty(tank, other);
        rig.Pulse();
        rig.Notices(other).Last().ShouldBe(QueueNotices.PartyChanged);
        rig.Queue.QueuedCount.ShouldBe(0);
    }

    // ---- confirm, decline, timeout ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_decline_takes_that_one_out_and_the_others_keep_their_place_and_are_matched_again_at_once()
    {
        var rig = new QueueRig();
        var (tank, first, second) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"), rig.Join("Cy"));
        rig.QueueUp(tank);
        rig.QueueUp(first);
        rig.QueueUp(second);
        rig.Match(second).ShouldBeNull("the group is the tank and the first to come");
        rig.Answer(tank);

        rig.Answer(first, accept: false);

        rig.Notices(first).Last().ShouldBe(QueueNotices.Dropped);
        rig.Status(first).State.ShouldBe(QueueStates.Idle);
        rig.World.Queue.IsQueued(first.Character).ShouldBeFalse();
        rig.Notices(tank).ShouldContain(QueueNotices.Requeued);
        rig.Match(second).ShouldNotBeNull("the tank is at the front again and the next in line fills the group");
        rig.Said(tank).OfType<QueueMatchMessage>().Count().ShouldBe(2, "a new group: the tank is asked again");
        rig.MapOf(tank).ShouldBe(InstanceKit.Hub, "an old confirmation does not count for the new group");

        rig.Answer(tank);
        rig.Answer(second);
        rig.World.TickUntil(() => rig.MapOf(tank) == Dungeon && rig.MapOf(second) == Dungeon, 50, "the new group inside");
        rig.MapOf(first).ShouldBe(InstanceKit.Hub);
        rig.World.Parties.Of(first.Character).ShouldBeNull();
    }

    [Fact]
    public void Who_does_not_answer_in_time_leaves_the_queue_and_who_confirmed_waits_on()
    {
        var rig = new QueueRig();
        var (tank, dealer) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"));
        rig.QueueUp(tank);
        rig.QueueUp(dealer);
        rig.Answer(tank);

        rig.Time.Now += TimeSpan.FromSeconds(29);
        rig.Pulse();
        rig.Status(tank).State.ShouldBe(QueueStates.Matched, "not yet");
        rig.Time.Now += TimeSpan.FromSeconds(2);
        rig.Pulse();

        rig.Notices(dealer).Last().ShouldBe(QueueNotices.Dropped);
        rig.Status(dealer).State.ShouldBe(QueueStates.Idle);
        rig.Notices(tank).Last().ShouldBe(QueueNotices.Requeued);
        var waiting = rig.Status(tank);
        waiting.State.ShouldBe(QueueStates.Queued);
        waiting.WaitedSeconds.ShouldBe(31, "its wait goes on from when it first joined");
        rig.Queue.QueuedCount.ShouldBe(1);
        rig.World.Parties.Of(tank.Character).ShouldBeNull();
        rig.Queue.Handle(dealer, new QueueAnswerMessage(true));
        rig.Refusal(dealer)!.Reason.ShouldBe(QueueReasons.NoMatch, "too late");

        // Nobody answering: both are out.
        rig.QueueUp(dealer);
        rig.Time.Now += TimeSpan.FromSeconds(31);
        rig.Pulse();
        rig.Queue.QueuedCount.ShouldBe(0);
    }

    // ---- blocks, leaving, lockout, instances ----------------------------------------------------------------------------------------------------

    [Fact]
    public void Two_players_one_of_whom_blocks_the_other_are_not_matched()
    {
        var rig = new QueueRig();
        var (tank, blocker, other) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"), rig.Join("Cy"));
        rig.Directory.BlockList.Add((blocker.Character, tank.Character));

        rig.QueueUp(tank);
        rig.QueueUp(blocker);
        rig.Match(tank).ShouldBeNull("the only other player waiting blocks the tank");
        rig.Status(blocker).State.ShouldBe(QueueStates.Queued, "it is told nothing of the block: it waits");

        rig.QueueUp(other);
        rig.Match(tank).ShouldNotBeNull();
        rig.Match(other).ShouldNotBeNull("the next in line is taken instead");
        rig.Match(blocker).ShouldBeNull();
        rig.Status(blocker).State.ShouldBe(QueueStates.Queued);
    }

    [Fact]
    public void Leaving_the_world_leaves_the_queue_and_a_dropped_connection_keeps_the_place_but_is_not_matched()
    {
        var rig = new QueueRig();
        var (tank, dealer, late) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"), rig.Join("Cy"));
        rig.QueueUp(dealer);
        rig.Directory.Gone(dealer);   // a logout
        rig.Pulse();
        rig.Queue.QueuedCount.ShouldBe(0);
        rig.World.Queue.IsQueued(dealer.Character).ShouldBeFalse();

        rig.QueueUp(tank);
        rig.Directory.Drop(tank);     // the connection dropped: the grace period
        rig.QueueUp(late);
        rig.Queue.QueuedCount.ShouldBe(2);
        rig.Match(late).ShouldBeNull("a group is not formed with somebody who cannot confirm");

        rig.Directory.Back(tank);
        rig.Queue.Welcomed(tank.Character);
        rig.Status(tank).State.ShouldBe(QueueStates.Queued, "a welcome brings its place in the queue again");
        rig.Pulse();
        rig.Match(late).ShouldNotBeNull();

        // Gone while asked to confirm: the group falls through and the other waits on.
        rig.Directory.Gone(tank);
        rig.Pulse();
        rig.Status(late).State.ShouldBe(QueueStates.Queued);
        rig.Notices(late).Last().ShouldBe(QueueNotices.Requeued);
        rig.Queue.QueuedCount.ShouldBe(1);
    }

    [Fact]
    public void A_player_locked_out_for_the_day_is_refused_and_the_look_says_so()
    {
        var rig = new QueueRig();
        var tank = rig.Join("Tess", QueueRig.Tank);
        var today = rig.World.InstanceOf(tank.Character).Calendar.GameDay;
        rig.World.Progress(tank.Character).DungeonClears[Dungeon] = today;

        rig.QueueUp(tank, Dungeon);
        rig.Refusal(tank)!.Reason.ShouldBe(QueueReasons.LockedOut);
        rig.QueueUp(tank);
        rig.Refusal(tank)!.Reason.ShouldBe(QueueReasons.LockedOut, "any dungeon: there is none left it may enter");
        rig.Queue.Handle(tank, new QueueLookMessage());
        rig.Pulse();
        rig.Status(tank).Dungeons.Single().Closed.ShouldBe(QueueReasons.LockedOut);

        // Yesterday's clear locks nobody out.
        rig.World.Progress(tank.Character).DungeonClears[Dungeon] = today - 1;
        rig.QueueUp(tank);
        rig.Status(tank).State.ShouldBe(QueueStates.Queued);
    }

    [Fact]
    public void Nobody_queues_from_inside_an_instance_and_walking_into_one_leaves_the_queue()
    {
        var rig = new QueueRig();
        var (tank, dealer) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"));
        rig.World.Enter(tank.Character).ShouldBeNull();
        rig.QueueUp(tank);
        rig.Refusal(tank)!.Reason.ShouldBe(QueueReasons.InInstance);

        rig.QueueUp(dealer);
        rig.Queue.QueuedCount.ShouldBe(1);
        rig.World.Enter(dealer.Character).ShouldBeNull();
        rig.Pulse();
        rig.Queue.QueuedCount.ShouldBe(0);
        rig.Notices(dealer).Last().ShouldBe(QueueNotices.InInstance);
    }

    // ---- the short-role bonus ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Who_queued_as_a_short_role_carries_the_bonus_on_that_run_only_on_the_clear_reward_and_on_a_quest_paid_inside()
    {
        var rig = new QueueRig();
        var (tank, dealer) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"));
        rig.World.Accept(tank.Character, InstanceKit.RunQuest);     // pays 10 currency when a dungeon is cleared: inside the run
        rig.World.Accept(dealer.Character, InstanceKit.RunQuest);
        var (tankBefore, dealerBefore) = (rig.Currency(tank), rig.Currency(dealer));

        rig.QueueUp(tank);
        rig.QueueUp(dealer);
        rig.Match(tank)!.Bonus.ShouldBeTrue("tanks were short when it joined");
        rig.Match(dealer)!.Bonus.ShouldBeFalse("the group names no damage slot: damage is never short");
        rig.Answer(tank);
        rig.Answer(dealer);
        rig.World.TickUntil(() => rig.MapOf(tank) == Dungeon && rig.MapOf(dealer) == Dungeon, 50, "both inside");
        rig.Pulse();

        rig.Entity(tank).RunBonus.ShouldNotBeNull().HoldsOn(rig.World.InstanceOf(tank.Character)).ShouldBeTrue();
        rig.Entity(dealer).RunBonus.ShouldBeNull();
        rig.Notices(tank).ShouldContain(QueueNotices.BonusOn);
        rig.Said(tank).OfType<QueueNoticeMessage>().Last(n => n.Notice == QueueNotices.BonusOn).Name.ShouldBe("Hazard Pay");
        rig.Status(tank).Bonus!.Name.ShouldBe("Hazard Pay");
        rig.Notices(dealer).ShouldNotContain(QueueNotices.BonusOn);

        rig.World.Boost(dealer.Character);
        rig.World.Kill(dealer.Character, InstanceKit.Boss);
        rig.World.Ticks(5);

        // 100 for the clear and 10 for the quest; the tank's with 30 percent more of each, rounded down.
        (rig.Currency(dealer) - dealerBefore).ShouldBe(QueueRig.ClearReward + 10);
        (rig.Currency(tank) - tankBefore).ShouldBe(130 + 13);
        rig.World.Of<CurrencyRewardRequested>().Select(e => (e.Player, e.Amount)).ShouldBe([(tank.Character, 130L), (dealer.Character, 100L)], ignoreOrder: true);
        rig.World.Of<InventoryChanged>().Count(e => e.Cause == InventoryChanges.Reward).ShouldBe(2);

        // The instance closes after the cleared grace: outside, the bonus is gone, and the player is told.
        rig.World.TickUntil(() => rig.MapOf(tank) == InstanceKit.Hub, 400, "the cleared instance closing");
        rig.Pulse();
        rig.Entity(tank).RunBonus.ShouldBeNull();
        rig.Notices(tank).Last().ShouldBe(QueueNotices.BonusOff);
        rig.Status(tank).Bonus.ShouldBeNull();
        RunBonus.Total(rig.Entity(tank), rig.World.InstanceOf(tank.Character), BonusKinds.Currency, 0).ShouldBe(0);
    }

    [Fact]
    public void The_bonus_is_what_the_marks_said_when_the_player_joined()
    {
        var rig = new QueueRig();
        var (first, second) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Tara", QueueRig.Tank));

        rig.QueueUp(first);    // nobody waits: tanks are short
        rig.Status(first).Dungeons.Single().Short.ShouldBeEmpty("with it in the queue they no longer are");
        rig.QueueUp(second);   // one tank of one queued: not short; it takes the free slot
        rig.Match(first)!.Bonus.ShouldBeTrue();
        rig.Match(second)!.Bonus.ShouldBeFalse();
        rig.Answer(first);
        rig.Answer(second);
        rig.World.TickUntil(() => rig.MapOf(first) == Dungeon && rig.MapOf(second) == Dungeon, 50, "both inside");
        rig.Pulse();

        rig.Entity(first).RunBonus.ShouldNotBeNull();
        rig.Entity(second).RunBonus.ShouldBeNull();
        rig.Notices(second).ShouldNotContain(QueueNotices.BonusOn);
    }

    [Fact]
    public void With_a_live_event_on_the_two_bonuses_add_up_and_are_cut_at_the_events_cap()
    {
        // The night differential gives 20 percent more currency; the cap of all currency bonuses together is set to 40 here: 20 + 30 is cut to 40.
        var content = QueueRig.Build(balance: b => b with { Events = new LiveEventBalanceDef { MaxBonusPercent = 40 } }, liveEvents: true);
        var rig = new QueueRig(content, utcNowMs: Cal.Mnl(2026, 11, 15, 22));
        var (tank, dealer) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"));
        rig.World.InstanceOf(tank.Character).Bonuses.Currency.ShouldBe(20, "the event is on");
        var (tankBefore, dealerBefore) = (rig.Currency(tank), rig.Currency(dealer));

        rig.Run(tank, dealer);
        var inside = rig.World.InstanceOf(tank.Character);
        inside.Bonuses.Currency.ShouldBe(20, "the instance has the event too");
        RunBonus.Total(rig.Entity(tank), inside, BonusKinds.Currency, inside.Bonuses.Currency).ShouldBe(40);
        RunBonus.Extra(rig.Entity(tank), inside, BonusKinds.DropRate, 0).ShouldBe(30, "no event raises drops: the whole 30 is the carrier's extra roll");
        RunBonus.Total(rig.Entity(dealer), inside, BonusKinds.Currency, inside.Bonuses.Currency).ShouldBe(20);
        RunBonus.Total(rig.Entity(tank), inside, BonusKinds.Exp, 20).ShouldBe(20, "the bonus raises currency and drops, nothing else");

        rig.World.Boost(dealer.Character);
        rig.World.Kill(dealer.Character, InstanceKit.Boss);
        rig.World.Ticks(5);
        (rig.Currency(tank) - tankBefore).ShouldBe(140);
        (rig.Currency(dealer) - dealerBefore).ShouldBe(120);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_drop_bonus_is_one_more_roll_for_the_carrier_when_it_took_part_in_the_kill(bool carrierFights)
    {
        // The boss always drops one item; the bonus is set to the whole chance again, so the carrier's extra roll always drops too.
        var bonus = new ShortRoleBonusDef { Name = "Hazard Pay", Bonuses = [new LiveEventBonusDef { Kind = BonusKinds.DropRate, Percent = 100 }] };
        var rig = new QueueRig(QueueRig.Build(balance: b => b with { Queue = b.Queue with { ShortRoleBonus = bonus } }, bossDrops: true));
        var (tank, dealer) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"));
        rig.Run(tank, dealer);
        var killer = carrierFights ? tank : dealer;
        rig.World.Boost(killer.Character);

        rig.World.Kill(killer.Character, InstanceKit.Boss);

        var drops = rig.World.Of<ItemDropped>().Where(d => d.ItemId == InstanceKit.BossDropItem).ToList();
        if (carrierFights) drops.Select(d => d.Owner!.Value).ShouldBe([tank.Character, tank.Character], "the kill's own drop, and one more that is the carrier's");
        else drops.Select(d => d.Owner!.Value).ShouldBe([dealer.Character], "the carrier took no part: nobody's loot is raised");
    }

    // ---- the job change rule, and the way in ---------------------------------------------------------------------------------------------------

    [Fact]
    public void A_job_change_takes_a_player_out_of_the_queue_and_takes_the_bonus_away_after_the_match()
    {
        var rig = new QueueRig();
        var (tank, dealer) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"));
        void ChangeJob(Game.Server.Chat.ChatPeer who, string to)
        {
            var state = rig.World.Progress(who.Character);
            var change = new JobChanged(state.JobId, to);
            state.JobId = to;
            rig.World.InstanceOf(who.Character).Events.Publish(new PlayerProgressed(who.Character, change));
            rig.World.Ticks(2);
        }

        // Queued: out, with the reason. A place in the queue is a role's.
        rig.QueueUp(tank);
        ChangeJob(tank, QueueRig.Damage);
        rig.Pulse();
        rig.Queue.QueuedCount.ShouldBe(0);
        rig.Notices(tank).Last().ShouldBe(QueueNotices.JobChanged);
        ChangeJob(tank, QueueRig.Tank);

        // Asked to confirm: the group falls through.
        rig.QueueUp(tank);
        rig.QueueUp(dealer);
        rig.Match(dealer).ShouldNotBeNull();
        ChangeJob(tank, QueueRig.Damage);
        rig.Pulse();
        rig.Notices(tank).Last().ShouldBe(QueueNotices.JobChanged);
        rig.Notices(dealer).Last().ShouldBe(QueueNotices.Requeued);
        rig.Queue.Handle(dealer, new QueueLeaveMessage());
        ChangeJob(tank, QueueRig.Tank);

        // Confirmed and waiting to be taken in (it is in a fight): the bonus is gone, and it enters without it.
        rig.QueueUp(tank);
        rig.QueueUp(dealer);
        rig.Match(tank)!.Bonus.ShouldBeTrue();
        rig.Entity(tank).InCombatUntilMs = long.MaxValue;
        rig.Answer(tank);
        rig.Answer(dealer);
        rig.World.TickUntil(() => rig.MapOf(dealer) == Dungeon, 50, "the other inside");
        rig.MapOf(tank).ShouldBe(InstanceKit.Hub, "nobody is pulled out of a fight");
        ChangeJob(tank, QueueRig.Damage);
        rig.Entity(tank).InCombatUntilMs = 0;
        rig.World.TickUntil(() => rig.MapOf(tank) == Dungeon, 50, "the tank inside");
        rig.Pulse();
        rig.Entity(tank).RunBonus.ShouldBeNull();
        rig.Notices(tank).ShouldContain(QueueNotices.BonusLost);
        rig.Notices(tank).ShouldNotContain(QueueNotices.BonusOn);

        // And a carrier that changes job inside loses it there.
        var other = new QueueRig();
        var (carrier, second) = (other.Join("Tess", QueueRig.Tank), other.Join("Dan"));
        other.Run(carrier, second);
        other.Entity(carrier).RunBonus.ShouldNotBeNull();
        var state = other.World.Progress(carrier.Character);
        other.World.InstanceOf(carrier.Character).Events.Publish(new PlayerProgressed(carrier.Character, new JobChanged(state.JobId, QueueRig.Damage)));
        other.Pulse();
        other.Entity(carrier).RunBonus.ShouldBeNull();
        other.Notices(carrier).Last().ShouldBe(QueueNotices.BonusLost);
        other.Status(carrier).Bonus.ShouldBeNull();
    }

    [Fact]
    public void A_confirmed_player_in_a_fight_or_dead_is_taken_in_when_it_can_be_and_not_at_all_after_the_time_to_enter()
    {
        var rig = new QueueRig();
        var (tank, dealer) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"));
        rig.QueueUp(tank);
        rig.QueueUp(dealer);
        rig.Entity(tank).InCombatUntilMs = long.MaxValue;
        rig.Entity(dealer).Dead = true;
        rig.Answer(tank);
        rig.Answer(dealer);
        rig.World.Ticks(20);
        (rig.MapOf(tank), rig.MapOf(dealer)).ShouldBe((InstanceKit.Hub, InstanceKit.Hub));
        rig.World.Parties.Of(dealer.Character).ShouldNotBeNull("the party is made at once");

        // The dead one gets up: it is taken in.
        rig.Entity(dealer).Dead = false;
        rig.World.TickUntil(() => rig.MapOf(dealer) == Dungeon, 50, "the dealer inside");

        // The time to enter runs out for the one still fighting: it is not sent any more, and the bonus it never carried inside is lost.
        rig.World.Clock.Advance(rig.Content.Balance.EnterTimeoutMs + 1);
        rig.Pulse();
        rig.Entity(tank).InCombatUntilMs = 0;
        rig.World.Ticks(20);
        rig.MapOf(tank).ShouldBe(InstanceKit.Hub);
        rig.Notices(tank).Last().ShouldBe(QueueNotices.BonusLost);
        rig.World.Queue.AnyTravel.ShouldBeFalse();

        // It may still walk in through the door: the party's instance takes it, without the bonus.
        rig.World.Enter(tank.Character).ShouldBeNull();
        rig.World.InstanceOf(tank.Character).ShouldBeSameAs(rig.World.InstanceOf(dealer.Character));
        rig.Entity(tank).RunBonus.ShouldBeNull();
    }

    [Fact]
    public void A_confirmed_player_without_the_bonus_that_is_not_taken_in_is_told_to_walk()
    {
        var rig = new QueueRig();
        var (tank, dealer) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"));
        rig.QueueUp(tank);
        rig.QueueUp(dealer);
        rig.Entity(dealer).InCombatUntilMs = long.MaxValue;
        rig.Answer(tank);
        rig.Answer(dealer);
        rig.World.Clock.Advance(rig.Content.Balance.EnterTimeoutMs + 1);
        rig.Pulse();
        rig.Notices(dealer).Last().ShouldBe(QueueNotices.NotEntered);
    }

    // ---- determinism ---------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_same_seed_and_the_same_steps_give_the_same_run()
    {
        static List<string> Play(ulong seed)
        {
            var rig = new QueueRig(QueueRig.Build(bossDrops: true), seed);
            var (tank, dealer, late) = (rig.Join("Tess", QueueRig.Tank), rig.Join("Dan"), rig.Join("Cy"));
            rig.QueueUp(late);
            rig.QueueUp(tank);
            rig.Answer(tank);
            rig.Answer(late, accept: false);
            rig.QueueUp(dealer);
            rig.Answer(tank);
            rig.Answer(dealer);
            rig.World.TickUntil(() => rig.MapOf(tank) == InstanceKit.Dungeon && rig.MapOf(dealer) == InstanceKit.Dungeon, 50, "inside");
            rig.World.Boost(tank.Character);
            rig.World.Kill(tank.Character, InstanceKit.Trash);
            rig.World.Kill(tank.Character, InstanceKit.Boss);
            rig.World.Ticks(20);
            var lines = rig.World.Events.Select(e => $"{e.Instance.MapId}@{e.Tick} {e.Event}").ToList();
            lines.Add("said: " + string.Join(",", new[] { tank, dealer, late }.SelectMany(p => rig.Said(p).Select(m => m.Type))));
            return lines;
        }

        var first = Play(77);
        Play(77).ShouldBe(first);
        first.ShouldContain(l => l.Contains(nameof(DungeonCleared)));
        Play(78).ShouldNotBe(first, "another seed: the monsters stand and roll differently");
    }
}
