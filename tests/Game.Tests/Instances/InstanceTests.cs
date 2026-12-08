using Game.Server.World;
using Game.Server.World.Autopilot;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Duo;
using Game.Server.World.Effects;
using Game.Server.World.Instances;
using Game.Server.World.Quests;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Tests.Instances;

/// <summary>
/// T-1020, private instances on the tick, through the real pipeline (<see cref="InstanceRig"/>): who gets which instance, the cap, each refusal, the three ways an
/// instance ends, the clear and its credit, the lockout, a wipe, where a character inside is saved, the autopilot and the duo teleport, and the random streams.
/// </summary>
public sealed class InstanceTests
{
    private const int Hour = 3_600_000;

    // ---- whose instance ------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_private_map_has_no_instance_until_somebody_walks_in()
    {
        var rig = new InstanceRig();
        rig.World.Instances.Select(i => i.MapId).ShouldBe([InstanceKit.Hub]);
        rig.World.IsPrivate(InstanceKit.Dungeon).ShouldBeTrue();
        rig.World.IsPrivate(InstanceKit.Hub).ShouldBeFalse();
        rig.World.TryGetInstance(InstanceKit.Dungeon, out _).ShouldBeFalse("a private map has no instance to find by its id");
        Should.Throw<ArgumentException>(() => rig.World.Spawn(EntityKind.Player, InstanceKit.Dungeon, InstanceKit.Arrival, Directions.S), "nobody enters the world inside a private map");
    }

    [Fact]
    public void A_player_without_a_party_walks_through_the_door_into_an_instance_of_its_own()
    {
        var rig = new InstanceRig();
        var player = rig.Join(new GridCell(InstanceKit.Door.X - 2, InstanceKit.Door.Y));
        rig.Send(new MoveTo(player, InstanceKit.Door));
        rig.TickUntil(() => rig.InstanceOf(player).Private is not null && rig.InstanceOf(player).TryGetEntity(player, out _), 100, "the arrival");

        var instance = rig.InstanceOf(player);
        instance.MapId.ShouldBe(InstanceKit.Dungeon);
        instance.Private!.Owner.ShouldBe("solo:" + player.Value);
        instance.Private.Ordinal.ShouldBe(0);
        rig.Get(player).Cell.ShouldBe(InstanceKit.Arrival);
        rig.Get(player).MapId.ShouldBe(InstanceKit.Dungeon, "the client is told the map, not the instance");
        rig.World.Instances.Count.ShouldBe(2);
        rig.World.PrivateInstances.ShouldBe(1);
        rig.Of<EntityEnteredMap>().ShouldContain(e => e.Entity == player && e.MapId == InstanceKit.Dungeon && e.Reason == MapChangeReason.Warp);
        instance.Entities.Count(e => e.Kind == EntityKind.Monster).ShouldBe(5, "the instance's own spawner filled it: the boss and four more");
    }

    [Fact]
    public void A_party_shares_one_instance_and_another_party_gets_another()
    {
        var rig = new InstanceRig();
        var (a, b, c, d, solo) = (rig.Join(), rig.Join(), rig.Join(), rig.Join(), rig.Join());
        rig.Party(1, a, b);
        rig.Party(2, c, d);

        foreach (var player in new[] { a, c, b, d, solo }) rig.Enter(player).ShouldBeNull();

        rig.InstanceOf(a).ShouldBeSameAs(rig.InstanceOf(b));
        rig.InstanceOf(c).ShouldBeSameAs(rig.InstanceOf(d));
        rig.InstanceOf(a).ShouldNotBeSameAs(rig.InstanceOf(c));
        rig.InstanceOf(solo).ShouldNotBeSameAs(rig.InstanceOf(a));
        rig.InstanceOf(solo).ShouldNotBeSameAs(rig.InstanceOf(c));
        rig.Private.Select(i => i.Private!.Ordinal).ShouldBe([0, 1, 2], "in the order they were made");
        rig.Private.Select(i => i.Private!.Owner).ShouldBe(["party:1", "party:2", "solo:" + solo.Value]);
        rig.InstanceOf(a).Players.Select(p => p.Id).ShouldBe([a, b]);
        // Each instance is a world of its own: what dies in one lives in the others.
        rig.Boost(a);
        rig.Kill(a, InstanceKit.Trash);
        rig.InstanceOf(a).Entities.Count(e => e.Kind == EntityKind.Monster && !e.Dead).ShouldBe(4);
        rig.InstanceOf(c).Entities.Count(e => e.Kind == EntityKind.Monster && !e.Dead).ShouldBe(5);
    }

    [Fact]
    public void A_member_who_comes_late_enters_the_same_instance_while_it_lives()
    {
        var rig = new InstanceRig();
        var (first, late) = (rig.Join(), rig.Join());
        rig.Party(1, first, late);
        rig.Enter(first).ShouldBeNull();
        var instance = rig.InstanceOf(first);
        rig.Boost(first);
        rig.Kill(first, InstanceKit.Trash);
        rig.Seconds(30);

        rig.Enter(late).ShouldBeNull();

        rig.InstanceOf(late).ShouldBeSameAs(instance);
        instance.Entities.Count(e => e.Kind == EntityKind.Monster && !e.Dead).ShouldBe(4, "it finds the dungeon as the party left it");
        // A member who joins the party only now gets in too: the instance is the party's.
        var newest = rig.Join();
        rig.Party(1, first, late, newest);
        rig.Enter(newest).ShouldBeNull();
        rig.InstanceOf(newest).ShouldBeSameAs(instance);
    }

    [Fact]
    public void A_player_who_leaves_and_comes_back_finds_its_instance_and_a_same_map_warp_stays_inside()
    {
        var rig = new InstanceRig();
        var player = rig.Join();
        rig.Enter(player).ShouldBeNull();
        var instance = rig.InstanceOf(player);

        rig.Enter(player, InstanceKit.Dungeon, new GridCell(9, 6)).ShouldBeNull("a warp to the map it is on is a move inside its own instance");
        rig.InstanceOf(player).ShouldBeSameAs(instance);
        rig.Get(player).Cell.ShouldBe(new GridCell(9, 6));
        rig.Leave(player);
        rig.InstanceOf(player).MapId.ShouldBe(InstanceKit.Hub);
        rig.Get(player).Cell.ShouldBe(InstanceKit.Exit);
        rig.Enter(player).ShouldBeNull();

        rig.InstanceOf(player).ShouldBeSameAs(instance);
        rig.World.PrivateInstances.ShouldBe(1);
    }

    // ---- refusals ------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_party_larger_than_the_map_takes_is_refused()
    {
        var rig = new InstanceRig(InstanceKit.Build(maxPlayers: 2));
        var (a, b, c) = (rig.Join(), rig.Join(), rig.Join());
        rig.Party(1, a, b, c);

        rig.Enter(a).ShouldBe(InstanceReasons.PartyTooLarge);

        rig.InstanceOf(a).MapId.ShouldBe(InstanceKit.Hub, "a refused warp leaves the player where it stood");
        rig.World.PrivateInstances.ShouldBe(0, "and makes no instance");
        rig.Parties.Remove(c);
        rig.Party(1, a, b);
        rig.Enter(a).ShouldBeNull("with two it fits");
    }

    [Fact]
    public void An_instance_that_holds_its_most_takes_nobody_else()
    {
        var rig = new InstanceRig(InstanceKit.Build(maxPlayers: 2));
        var (a, b, c) = (rig.Join(), rig.Join(), rig.Join());
        rig.Party(1, a, b);
        rig.Enter(a).ShouldBeNull();
        rig.Enter(b).ShouldBeNull();
        // b leaves the party but stays inside; c takes its place in the party: a party of two, and an instance that already holds two.
        rig.Parties.Remove(b);
        rig.Party(1, a, c);

        rig.Enter(c).ShouldBe(InstanceReasons.InstanceFull);

        rig.Leave(b);
        rig.Enter(c).ShouldBeNull("a place came free");
        rig.InstanceOf(c).ShouldBeSameAs(rig.InstanceOf(a));
    }

    [Fact]
    public void The_cap_counts_a_character_that_was_let_in_and_has_not_arrived_yet()
    {
        var rig = new InstanceRig(InstanceKit.Build(maxPlayers: 2));
        var (a, b, c) = (rig.Join(), rig.Join(), rig.Join());
        rig.Party(1, a, b);
        rig.Enter(a).ShouldBeNull();
        rig.Parties.Remove(b);
        rig.Party(1, a, c);   // a party of two again, with b's warp and c's in the same tick

        rig.World.Warp(b, InstanceKit.Dungeon, InstanceKit.Arrival);   // not in the party any more: an instance of its own
        rig.World.Warp(c, InstanceKit.Dungeon, InstanceKit.Arrival);
        var d = rig.Join();
        rig.Party(1, a, c, d);   // three now, but the map takes two
        rig.Ticks(3);

        rig.InstanceOf(c).ShouldBeSameAs(rig.InstanceOf(a));
        rig.InstanceOf(b).ShouldNotBeSameAs(rig.InstanceOf(a));
        rig.Enter(d).ShouldBe(InstanceReasons.PartyTooLarge);
    }

    [Fact]
    public void A_player_in_combat_is_refused()
    {
        var rig = new InstanceRig();
        var player = rig.Join();
        rig.Get(player).InCombatUntilMs = rig.InstanceOf(player).TickNumber * TickRate.IntervalMs + 3_000;

        rig.Enter(player).ShouldBe(InstanceReasons.InCombat);

        rig.Seconds(3);
        rig.Enter(player).ShouldBeNull("the fight is over");
    }

    [Fact]
    public void A_world_that_runs_its_most_instances_refuses_another()
    {
        var rig = new InstanceRig(maxOpen: 1);
        var (a, b) = (rig.Join(), rig.Join());
        rig.Enter(a).ShouldBeNull();

        rig.Enter(b).ShouldBe(InstanceReasons.InstancesBusy);

        rig.Party(1, a, b);
        rig.Enter(b).ShouldBeNull("an instance that exists takes its own party's members");
        rig.InstanceOf(b).ShouldBeSameAs(rig.InstanceOf(a));
    }

    [Fact]
    public void A_player_who_entered_alone_and_formed_the_party_inside_brings_its_instance_along_and_nobody_takes_another_groups()
    {
        var rig = new InstanceRig();
        var (first, invited, stranger) = (rig.Join(), rig.Join(), rig.Join());
        rig.Enter(first).ShouldBeNull();
        var instance = rig.InstanceOf(first);
        instance.Private!.Owner.ShouldBe("solo:" + first.Value);

        rig.Party(1, first, invited);
        rig.Enter(invited).ShouldBeNull();

        rig.InstanceOf(invited).ShouldBeSameAs(instance, "the party's instance is the one its member is already in");
        instance.Private.Owner.ShouldBe("party:1");
        rig.World.PrivateInstances.ShouldBe(1);
        // A group none of whose members is inside gets its own; and a group does not take an instance that holds somebody else.
        rig.Enter(stranger).ShouldBeNull();
        rig.InstanceOf(stranger).ShouldNotBeSameAs(instance);
        rig.Parties.Remove(invited);       // invited leaves the party but stays inside
        rig.Parties.Remove(first);
        var other = rig.Join();
        rig.Party(2, invited, other);      // and joins another party while inside
        rig.Enter(other).ShouldBeNull();
        rig.InstanceOf(other).ShouldNotBeSameAs(instance, "first is still inside and is not of party 2: its instance is not theirs to take");
    }

    [Fact]
    public void A_monster_never_enters_a_private_map_and_an_unwalkable_cell_is_refused_before_any_instance_is_made()
    {
        var rig = new InstanceRig();
        var player = rig.Join();

        rig.Enter(player, InstanceKit.Dungeon, new GridCell(99, 99)).ShouldBe("target cell not walkable");
        rig.World.PrivateInstances.ShouldBe(0);
        rig.Enter(player, "map.nowhere").ShouldBe("unknown map");
    }

    // ---- how it ends ---------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void When_its_lifetime_is_over_everyone_inside_is_put_at_the_exit_and_the_instance_is_gone()
    {
        var rig = new InstanceRig(InstanceKit.Build(lifetimeSeconds: 60));
        var (a, b) = (rig.Join(), rig.Join());
        rig.Party(1, a, b);
        rig.Enter(a).ShouldBeNull();
        rig.Enter(b).ShouldBeNull();
        var instance = rig.InstanceOf(a);

        rig.Seconds(59);
        rig.InstanceOf(a).ShouldBeSameAs(instance, "not yet");
        rig.Seconds(2);

        rig.InstanceOf(a).MapId.ShouldBe(InstanceKit.Hub);
        rig.Get(a).Cell.ShouldBe(InstanceKit.Exit);
        rig.Get(b).Cell.ShouldBe(InstanceKit.Exit);
        var closing = rig.Of<InstanceClosing>().ShouldHaveSingleItem();
        closing.Reason.ShouldBe(InstanceCloseReasons.Expired);
        closing.Players.ShouldBe([a, b]);
        rig.Dropped.ShouldBe([instance]);
        instance.Dropped.ShouldBeTrue();
        instance.Private!.CloseReason.ShouldBe(InstanceCloseReasons.Expired);
        rig.World.Instances.ShouldNotContain(instance);
        rig.World.PrivateInstances.ShouldBe(0);
        // The party's next step through the door starts a fresh one.
        rig.Enter(a).ShouldBeNull();
        rig.InstanceOf(a).ShouldNotBeSameAs(instance);
        rig.InstanceOf(a).Private!.Ordinal.ShouldBe(1);
        rig.InstanceOf(a).Entities.Count(e => e.Kind == EntityKind.Monster && !e.Dead).ShouldBe(5);
    }

    [Fact]
    public void A_dead_player_is_put_out_with_the_others_when_the_instance_closes()
    {
        var rig = new InstanceRig(InstanceKit.Build(lifetimeSeconds: 60));
        var player = rig.Join();
        rig.Enter(player).ShouldBeNull();
        Fall(rig, player);

        rig.Seconds(61);

        rig.InstanceOf(player).MapId.ShouldBe(InstanceKit.Hub);
        rig.Get(player).Dead.ShouldBeTrue("it lies at the exit and respawns from there, by the hub's own rule");
        rig.Send(new Respawn(player));
        rig.Ticks(3);
        rig.Get(player).Dead.ShouldBeFalse();
        rig.Get(player).Cell.ShouldBe(InstanceKit.HubStart);
    }

    [Fact]
    public void An_instance_nobody_is_in_closes_after_its_grace_and_not_before()
    {
        var rig = new InstanceRig(InstanceKit.Build(emptyGraceSeconds: 20));
        var player = rig.Join();
        rig.Enter(player).ShouldBeNull();
        var instance = rig.InstanceOf(player);
        rig.Leave(player);

        rig.Seconds(15);
        rig.Dropped.ShouldBeEmpty();
        rig.Enter(player).ShouldBeNull();
        rig.InstanceOf(player).ShouldBeSameAs(instance, "back within the grace: the same instance, and the grace starts over when it is empty again");
        rig.Leave(player);
        rig.Seconds(15);
        rig.Dropped.ShouldBeEmpty();
        rig.Seconds(6);

        rig.Dropped.ShouldBe([instance]);
        var closing = rig.Of<InstanceClosing>().ShouldHaveSingleItem();
        (closing.MapId, closing.Reason, closing.Players.Count).ShouldBe((InstanceKit.Dungeon, InstanceCloseReasons.Empty, 0), "nobody to send anywhere");
        rig.Enter(player).ShouldBeNull();
        rig.InstanceOf(player).Private!.Ordinal.ShouldBe(1, "after the grace: a fresh instance");
    }

    // ---- the clear, its credit and the lockout -------------------------------------------------------------------------------------------------

    [Fact]
    public void The_listed_monsters_death_clears_the_instance_for_everyone_inside_and_it_closes_after_the_cleared_grace()
    {
        var rig = new InstanceRig(InstanceKit.Build(clearedGraceSeconds: 10));
        var (killer, fallen, outside) = (rig.Join(), rig.Join(), rig.Join());
        rig.Party(1, killer, fallen, outside);
        foreach (var player in new[] { killer, fallen, outside }) rig.Accept(player, InstanceKit.RunQuest, InstanceKit.NamedRunQuest);
        rig.Enter(killer).ShouldBeNull();
        rig.Enter(fallen).ShouldBeNull();
        var instance = rig.InstanceOf(killer);
        rig.Boost(killer);
        Fall(rig, fallen);

        rig.Kill(killer, InstanceKit.Trash);
        rig.Of<DungeonCleared>().ShouldBeEmpty("a monster the map does not list clears nothing");
        rig.Kill(killer, InstanceKit.Boss);

        var cleared = rig.Of<DungeonCleared>().ShouldHaveSingleItem();
        cleared.MapId.ShouldBe(InstanceKit.Dungeon);
        cleared.Players.ShouldBe([killer, fallen], "who was inside, standing or not");
        instance.Private!.ClearedAtTick.ShouldBeGreaterThan(0);
        rig.Ticks(5);
        rig.Progress(killer).CompletedQuests.ShouldContain(InstanceKit.RunQuest);
        rig.Progress(fallen).CompletedQuests.ShouldContain(InstanceKit.RunQuest, "the fallen member was there");
        rig.Progress(outside).ActiveQuests.ShouldContainKey(InstanceKit.RunQuest, "the member who stayed outside was not");
        rig.Progress(killer).ActiveQuests.ShouldContainKey(InstanceKit.NamedRunQuest, "an objective that names another map does not count this one");
        var day = rig.InstanceOf(killer).Calendar.GameDay;
        day.ShouldBeGreaterThan(0);
        rig.Progress(killer).DungeonClears.ShouldBe(new Dictionary<string, long> { [InstanceKit.Dungeon] = day });
        rig.Progress(fallen).DungeonClears.ShouldContainKey(InstanceKit.Dungeon);
        rig.Progress(outside).DungeonClears.ShouldBeEmpty();

        rig.Seconds(9);
        rig.InstanceOf(killer).ShouldBeSameAs(instance, "open for the drops");
        rig.Seconds(2);

        rig.Get(killer).Cell.ShouldBe(InstanceKit.Exit);
        rig.InstanceOf(fallen).MapId.ShouldBe(InstanceKit.Hub);
        rig.Of<InstanceClosing>().ShouldHaveSingleItem().Reason.ShouldBe(InstanceCloseReasons.Cleared);
        rig.Dropped.ShouldBe([instance]);
        rig.Of<DungeonCleared>().Count.ShouldBe(1, "once per instance");
    }

    [Fact]
    public void Whoever_was_inside_at_a_clear_starts_no_other_instance_until_the_daily_reset()
    {
        var rig = new InstanceRig(InstanceKit.Build(clearedGraceSeconds: 30));
        var (cleared, friend) = (rig.Join(), rig.Join());
        rig.Enter(cleared).ShouldBeNull();
        var first = rig.InstanceOf(cleared);
        rig.Boost(cleared);
        rig.Kill(cleared, InstanceKit.Boss);
        rig.Calm();

        // Inside the cleared instance it is a member: out and back in is not a new run.
        rig.Leave(cleared);
        rig.Enter(cleared).ShouldBeNull();
        rig.InstanceOf(cleared).ShouldBeSameAs(first);
        rig.Seconds(31);
        rig.InstanceOf(cleared).MapId.ShouldBe(InstanceKit.Hub);

        rig.Enter(cleared).ShouldBe(InstanceReasons.LockedOut, "alone: no new instance today");
        rig.World.PrivateInstances.ShouldBe(0);
        // Nor is it carried through a friend's fresh run: the friend gets in, the one who cleared does not.
        rig.Party(1, friend, cleared);
        rig.Enter(friend).ShouldBeNull();
        rig.Enter(cleared).ShouldBe(InstanceReasons.LockedOut);
        rig.Leave(friend);

        rig.Time.Advance(InstanceKit.Day1 + 24L * Hour);
        rig.Ticks(3);
        rig.Enter(cleared).ShouldBeNull("the next game day");
        rig.InstanceOf(cleared).Entities.ShouldContain(e => e.DefinitionId == InstanceKit.Boss && !e.Dead);
    }

    [Fact]
    public void With_no_lockout_a_cleared_map_is_started_again_at_once_and_without_a_calendar_nobody_is_locked_out()
    {
        var rig = new InstanceRig(InstanceKit.Build(clearedGraceSeconds: 1, lockout: InstanceLockouts.None));
        var player = rig.Join();
        rig.Enter(player).ShouldBeNull();
        rig.Boost(player);
        rig.Kill(player, InstanceKit.Boss);
        rig.Calm();
        rig.Progress(player).DungeonClears.ShouldBeEmpty("nothing to remember");
        rig.Enter(player).ShouldBeNull();
        rig.InstanceOf(player).Private!.Ordinal.ShouldBe(1);
    }

    // ---- a wipe --------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_player_who_dies_inside_comes_back_inside_at_the_maps_respawn_cell_whatever_its_save_point()
    {
        var rig = new InstanceRig();
        var (a, b) = (rig.Join(), rig.Join());
        rig.Party(1, a, b);
        rig.SavePoints.Set(a, new SavePoint(InstanceKit.Hub, new GridCell(5, 5)));
        rig.Enter(a).ShouldBeNull();
        rig.Enter(b).ShouldBeNull();
        var instance = rig.InstanceOf(a);
        Fall(rig, a);
        Fall(rig, b);

        rig.Send(new Respawn(a));
        rig.Send(new Respawn(b));
        rig.Ticks(3);

        foreach (var player in new[] { a, b })
        {
            rig.InstanceOf(player).ShouldBeSameAs(instance, "a wipe does not end the run");
            rig.Get(player).Dead.ShouldBeFalse();
            rig.Get(player).Cell.ShouldBe(InstanceKit.DungeonRespawn);
        }
        rig.Of<PlayerRespawned>().Select(e => (e.MapId, e.Cell)).ShouldAllBe(p => p.MapId == InstanceKit.Dungeon && p.Cell.Equals(InstanceKit.DungeonRespawn));
        instance.Entities.Count(e => e.Kind == EntityKind.Monster && !e.Dead).ShouldBe(5);
    }

    // ---- where a character inside is saved -----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_character_inside_is_written_as_standing_at_the_exit_and_on_a_shared_map_where_it_stands()
    {
        var rig = new InstanceRig();
        var player = rig.Join();
        rig.Get(player).SavedAt.ShouldBeNull();

        rig.Enter(player).ShouldBeNull();
        rig.Get(player).SavedAt.ShouldBe((InstanceKit.Hub, InstanceKit.Exit));
        rig.Enter(player, InstanceKit.Dungeon, new GridCell(9, 6));
        rig.Get(player).SavedAt.ShouldBe((InstanceKit.Hub, InstanceKit.Exit), "still inside");

        rig.Leave(player);
        rig.Get(player).SavedAt.ShouldBeNull();
    }

    // ---- the autopilot and the duo teleport ----------------------------------------------------------------------------------------------------

    [Fact]
    public void The_autopilot_and_auto_battle_do_not_start_inside_and_a_run_ends_at_the_door()
    {
        var rig = new InstanceRig();
        var player = rig.Join();
        rig.Accept(player, InstanceKit.RunQuest);
        rig.Send(new StartAutopilot(player, [InstanceKit.RunQuest], []));
        rig.Ticks(3);
        rig.Of<AutopilotChanged>().Last(e => e.Player == player).Status.Mode.ShouldNotBe(AutopilotModes.Off, "on the hub it runs (and waits: nothing it can do for this quest)");

        rig.Enter(player).ShouldBeNull();
        rig.Ticks(3);
        rig.Of<AutopilotChanged>().Last(e => e.Player == player).Status.ShouldBe(new AutopilotStatus(AutopilotModes.Off, null, null, AutopilotStops.LeftArea));

        rig.Send(new StartAutopilot(player, [InstanceKit.RunQuest], []));
        rig.Send(new StartAutopilot(player, [], [], AutoBattleFilters.Nearby));
        rig.Ticks(3);
        rig.Of<AutopilotRefused>().Where(e => e.Player == player).Select(e => e.Reason).ShouldBe([AutopilotReasons.Instance, AutopilotReasons.Instance]);
        rig.Get(player).Autopilot.ShouldNotBeNull().Active.ShouldBeFalse();
    }

    [Fact]
    public void The_duo_teleport_never_crosses_into_an_instance_and_works_inside_one()
    {
        var rig = new InstanceRig();
        var (caster, partner) = (rig.Join(), rig.Join());
        rig.Duos.Set(caster, new DuoView(7, Guid.NewGuid(), partner, 4));
        rig.Duos.Set(partner, new DuoView(7, Guid.NewGuid(), caster, 4));
        rig.Progress(caster).ReachedMaps.Add(InstanceKit.Dungeon);   // it has been there before: only the instance rule is in the way
        rig.Enter(partner).ShouldBeNull();
        rig.Ticks(2);

        rig.Send(new DuoTeleport(caster));
        rig.Ticks(3);
        rig.Of<DuoRefused>().ShouldHaveSingleItem().ShouldBe(new DuoRefused(caster, MessageTypes.DuoTeleport, DuoReasons.Instance));
        rig.InstanceOf(caster).MapId.ShouldBe(InstanceKit.Hub);

        // In an instance of its own (not the partner's party): still not across.
        rig.Enter(caster).ShouldBeNull();
        rig.InstanceOf(caster).ShouldNotBeSameAs(rig.InstanceOf(partner));
        rig.Ticks(2);
        rig.Send(new DuoTeleport(caster));
        rig.Ticks(3);
        rig.Of<DuoRefused>().Select(e => e.Reason).ShouldBe([DuoReasons.Instance, DuoReasons.Instance]);

        // Together in one instance the teleport is the same-map one.
        rig.Leave(caster);
        rig.Party(1, partner, caster);
        rig.Enter(caster).ShouldBeNull();
        rig.Get(partner).Cell = new GridCell(10, 6);
        rig.Ticks(2);
        rig.Send(new DuoTeleport(caster));
        rig.Ticks(3);
        rig.InstanceOf(caster).ShouldBeSameAs(rig.InstanceOf(partner));
        rig.Get(caster).Cell.ShouldBe(new GridCell(10, 6));
        rig.Of<Teleported>().ShouldContain(e => e.Entity == caster && e.MapId == InstanceKit.Dungeon);
    }

    // ---- determinism ---------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Instances_made_in_the_same_order_from_the_same_seed_are_the_same_and_two_of_one_map_are_not()
    {
        static List<string>[] Run(ulong seed)
        {
            var rig = new InstanceRig(seed: seed);
            var (a, b) = (rig.Join(), rig.Join());
            rig.Enter(a).ShouldBeNull();
            rig.Enter(b).ShouldBeNull();
            rig.Seconds(5);
            return rig.Private.Select(i => i.Entities.Where(e => e.Kind == EntityKind.Monster).Select(e => $"{e.DefinitionId}@{e.Cell}").ToList()).ToArray();
        }

        var first = Run(77);
        var again = Run(77);
        var other = Run(78);

        first.Length.ShouldBe(2);
        again[0].ShouldBe(first[0]);
        again[1].ShouldBe(first[1]);
        first[0].ShouldNotBe(first[1], "each instance has a random stream of its own");
        other[0].ShouldNotBe(first[0], "and the world's seed moves them all");
    }

    [Fact]
    public void An_instance_starts_at_the_tick_number_of_the_instance_its_first_character_came_from()
    {
        var rig = new InstanceRig();
        rig.Ticks(500);
        var player = rig.Join();
        rig.Get(player).InCombatUntilMs = 1;   // a time long past on the hub's clock
        rig.Enter(player).ShouldBeNull();

        var instance = rig.InstanceOf(player);
        instance.Private!.OpenedAtTick.ShouldBeGreaterThan(500);
        (rig.World.GetInstance(InstanceKit.Hub).TickNumber - instance.TickNumber).ShouldBeInRange(0, 1, "simulated times a character carries mean the same on both sides of the door");
    }

    /// <summary>Dead where it stands, as a killing hit leaves a player.</summary>
    private static void Fall(InstanceRig rig, EntityId id)
    {
        var entity = rig.Get(id);
        entity.Vitals!.Hp = 0;
        entity.Dead = true;
    }
}
