using Game.Server.World;
using Game.Server.World.Duo;
using Game.Server.World.Instances;
using Game.Server.World.Inventory;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;
using Game.Tests.Instances;

namespace Game.Tests.DungeonQueue;

/// <summary>
/// T-1021's duo trial: a map with <c>instance: duo</c> is a bond's own. Who has no bond, or whose partner does not play, is refused at the door; the two of a
/// bond share one instance whatever party they are in, and nobody else gets in; clearing it together is the day's duo check-in (the quest's objective and the
/// bond's check-in points), pays the clear reward, and is no "any dungeon" run.
/// </summary>
public sealed class DuoTrialTests
{
    private const string Trial = InstanceKit.Dungeon;
    private const long Reward = 30;

    private static InstanceRig Rig() => new(InstanceKit.Build(maxPlayers: 2, dungeon: m => m with { Instance = MapInstanceModes.Duo, ClearReward = new InstanceRewardDef { Currency = Reward } }));

    private static void Bond(InstanceRig rig, long bond, EntityId a, EntityId? b)
    {
        rig.Duos.Set(a, new DuoView(bond, Guid.NewGuid(), b, 1));
        if (b is { } partner) rig.Duos.Set(partner, new DuoView(bond, Guid.NewGuid(), a, 1));
    }

    [Fact]
    public void The_door_wants_a_bond_whose_other_half_plays_now()
    {
        var rig = Rig();
        var (alone, half) = (rig.Join(), rig.Join());

        rig.Enter(alone).ShouldBe(InstanceReasons.NoBond);
        Bond(rig, 1, half, null);   // bonded, but the partner is not online
        rig.Enter(half).ShouldBe(InstanceReasons.PartnerAway);
        rig.Private.ShouldBeEmpty();
        InstanceReasons.All.ShouldContain(InstanceReasons.NoBond, "the gateway sends an instance reason to the owner as a rejected move");
        InstanceReasons.All.ShouldContain(InstanceReasons.PartnerAway);
    }

    [Fact]
    public void The_two_of_a_bond_share_one_instance_whatever_party_they_are_in_and_nobody_else_gets_in()
    {
        var rig = Rig();
        var (ada, bo, friend, cy, di) = (rig.Join(), rig.Join(), rig.Join(), rig.Join(), rig.Join());
        Bond(rig, 1, ada, bo);
        Bond(rig, 2, cy, di);
        rig.Party(7, ada, friend);   // Ada is in a party with somebody who is not her duo

        rig.Enter(ada).ShouldBeNull();
        rig.Enter(friend).ShouldBe(InstanceReasons.NoBond, "the party does not open a duo's door");
        rig.Enter(bo).ShouldBeNull();
        rig.InstanceOf(bo).ShouldBeSameAs(rig.InstanceOf(ada));
        rig.InstanceOf(ada).Private!.Owner.ShouldBe("duo:1");

        // Another bond gets another instance.
        rig.Enter(cy).ShouldBeNull();
        rig.Enter(di).ShouldBeNull();
        rig.InstanceOf(di).ShouldBeSameAs(rig.InstanceOf(cy));
        rig.InstanceOf(cy).ShouldNotBeSameAs(rig.InstanceOf(ada));
        rig.Private.Count().ShouldBe(2);
    }

    [Fact]
    public void Clearing_it_together_is_the_days_check_in_pays_the_reward_and_is_no_dungeon_run()
    {
        var rig = Rig();
        var (ada, bo) = (rig.Join(), rig.Join());
        Bond(rig, 5, ada, bo);
        foreach (var player in new[] { ada, bo }) rig.Accept(player, InstanceKit.CheckInQuest, InstanceKit.RunQuest);
        long Currency(EntityId id) => rig.Inventories.TryGet(id, out var bag) ? bag.Currency : 0;
        var (adaBefore, boBefore) = (Currency(ada), Currency(bo));
        rig.Enter(ada).ShouldBeNull();
        rig.Enter(bo).ShouldBeNull();
        rig.Boost(ada);
        while (rig.Duos.TryTakeEarned(out _)) { }

        rig.Kill(ada, InstanceKit.Boss);
        rig.Ticks(5);

        var cleared = rig.Of<DungeonCleared>().ShouldHaveSingleItem();
        (cleared.MapId, cleared.Mode).ShouldBe((Trial, MapInstanceModes.Duo));
        var checkedIn = rig.Of<DuoCheckedIn>().ShouldHaveSingleItem("once for the bond, whoever struck the last blow");
        new[] { checkedIn.Player, checkedIn.Partner }.ShouldBe([ada, bo], ignoreOrder: true);
        foreach (var player in new[] { ada, bo })
        {
            rig.Progress(player).CompletedQuests.ShouldContain(InstanceKit.CheckInQuest, "the duo_check_in objective heard it");
            rig.Progress(player).CompletedQuests.ShouldNotContain(InstanceKit.RunQuest, "a duo's trial is not \"any dungeon\"");
        }
        // The bond's check-in points: one earning marked as a check-in, as the button gives (the duo service counts it once a day).
        var earned = new List<DuoEarned>();
        while (rig.Duos.TryTakeEarned(out var one)) earned.Add(one);
        earned.Where(e => e.CheckIn).Select(e => e.Bond).ShouldBe([5L]);
        // The clear reward and the check-in quest's 10, each.
        (Currency(ada) - adaBefore, Currency(bo) - boBefore).ShouldBe((Reward + 10, Reward + 10));
        rig.Of<CurrencyRewardRequested>().Select(e => e.Amount).ShouldBe([Reward, Reward]);
        // And the daily lockout is the map's, as for every private map.
        rig.Progress(ada).DungeonClears.ShouldContainKey(Trial);
    }

    [Fact]
    public void A_partner_who_left_before_the_end_gets_no_check_in_and_neither_does_the_one_who_stayed()
    {
        var rig = Rig();
        var (ada, bo) = (rig.Join(), rig.Join());
        Bond(rig, 5, ada, bo);
        rig.Accept(ada, InstanceKit.CheckInQuest);
        rig.Enter(ada).ShouldBeNull();
        rig.Enter(bo).ShouldBeNull();
        rig.Leave(bo);
        rig.Boost(ada);

        rig.Kill(ada, InstanceKit.Boss);
        rig.Ticks(5);

        rig.Of<DungeonCleared>().ShouldHaveSingleItem();
        rig.Of<DuoCheckedIn>().ShouldBeEmpty("a check-in is the two together");
        rig.Progress(ada).CompletedQuests.ShouldNotContain(InstanceKit.CheckInQuest);
    }

    [Fact]
    public void A_party_dungeon_cleared_by_a_bonded_pair_is_a_dungeon_run_and_no_check_in()
    {
        var rig = new InstanceRig();   // the kit's dungeon: instance: party
        var (ada, bo) = (rig.Join(), rig.Join());
        Bond(rig, 5, ada, bo);
        rig.Party(1, ada, bo);
        rig.Accept(ada, InstanceKit.CheckInQuest, InstanceKit.RunQuest);
        rig.Enter(ada).ShouldBeNull();
        rig.Enter(bo).ShouldBeNull();
        rig.Boost(ada);

        rig.Kill(ada, InstanceKit.Boss);
        rig.Ticks(5);

        rig.Of<DuoCheckedIn>().ShouldBeEmpty();
        rig.Progress(ada).CompletedQuests.ShouldContain(InstanceKit.RunQuest);
        rig.Progress(ada).CompletedQuests.ShouldNotContain(InstanceKit.CheckInQuest);
        rig.Of<CurrencyRewardRequested>().ShouldBeEmpty("this dungeon has no clear reward: nothing is paid");
    }
}
