using Game.Server.World.Combat;
using Game.Shared.Definitions;
using Game.Shared.DungeonQueue;
using Game.Shared.Random;
using Game.Shared.Vocabulary;

namespace Game.Tests.DungeonQueue;

/// <summary>
/// T-1021's pure rules (<see cref="QueueRules"/>): what a queue's content must hold, when a role is in short supply, and which waiting units fill a composition:
/// in arrival order, a party whole or not at all, never two parties, never two characters who block each other. And the extra drop roll of a carried bonus.
/// </summary>
public sealed class QueueRulesTests
{
    private const string T = JobRoles.Tank, H = JobRoles.Healer, D = JobRoles.Damage, S = JobRoles.Support, Any = QueueSlotRoles.Any;

    private static QueueSlotDef[] Group(params (string Role, int Count)[] slots) => slots.Select(s => new QueueSlotDef { Role = s.Role, Count = s.Count }).ToArray();

    private static readonly QueueSlotDef[] Five = Group((T, 1), (H, 1), (Any, 3));

    /// <summary>Units from role lists; ids count up from 1 in the order given.</summary>
    private static IReadOnlyList<QueueSeat>[] Units(params string[][] units)
    {
        long id = 0;
        return units.Select(u => (IReadOnlyList<QueueSeat>)u.Select(r => new QueueSeat(++id, r)).ToArray()).ToArray();
    }

    [Fact]
    public void A_group_is_filled_in_arrival_order_each_on_a_slot_of_its_role_before_a_free_one()
    {
        // Seven wait: the first five who fit are taken. The second tank (4th) takes a free slot; the 6th and 7th wait for the next group.
        var chosen = QueueRules.Fill(Five, Units([D], [T], [D], [T], [H], [D], [H]));
        chosen.ShouldBe([0, 1, 2, 3, 4]);
    }

    [Fact]
    public void Nobody_is_grouped_until_every_slot_can_be_filled()
    {
        QueueRules.Fill(Five, Units([D], [D], [D], [D], [D], [T])).ShouldBeNull("no healer waits");
        QueueRules.Fill(Five, Units([T], [H], [D], [D])).ShouldBeNull("four are not five");
        QueueRules.Fill(Five, Units()).ShouldBeNull();
        QueueRules.Fill([], Units([T])).ShouldBeNull("a composition without slots groups nobody");
    }

    [Fact]
    public void A_role_s_own_slot_is_not_given_to_another_role()
    {
        // One tank and one healer slot, no free one: two tanks and a damage dealer make no group; a healer joining does, with the first tank.
        var pair = Group((T, 1), (H, 1));
        QueueRules.Fill(pair, Units([T], [T], [D])).ShouldBeNull();
        QueueRules.Fill(pair, Units([T], [T], [D], [H])).ShouldBe([0, 3]);
    }

    [Fact]
    public void Who_waits_longest_goes_first_and_those_passed_over_do_not_hold_up_the_rest()
    {
        // Four damage dealers wait for three free slots: the first three go; the fourth is not in this group although it fits the role.
        QueueRules.Fill(Five, Units([D], [D], [D], [D], [T], [H])).ShouldBe([0, 1, 2, 4, 5]);
    }

    [Fact]
    public void A_party_is_taken_whole_or_not_at_all_and_two_parties_are_never_merged()
    {
        // A party of tank and healer and three singles.
        QueueRules.Fill(Five, Units([T, H], [D], [D], [D])).ShouldBe([0, 1, 2, 3]);
        // A party of two tanks and a healer needs a free slot for its second tank.
        QueueRules.Fill(Five, Units([T, T, H], [D], [D])).ShouldBe([0, 1, 2]);
        // Two parties that together would fill the group are not merged: the second waits, and the singles behind fill up.
        QueueRules.Fill(Five, Units([T, H], [D, D, D])).ShouldBeNull();
        QueueRules.Fill(Five, Units([T, H], [D, D, D], [D], [S], [D])).ShouldBe([0, 2, 3, 4]);
        // A party larger than what is left is passed over, not cut.
        QueueRules.Fill(Five, Units([D], [D], [T, H, D, D], [T], [H], [D])).ShouldBe([0, 1, 3, 4, 5]);
    }

    [Fact]
    public void When_the_longest_waiting_cannot_be_grouped_the_ones_behind_still_are()
    {
        // The first unit is a party of four damage dealers: it fits no group of this composition with anyone here (three free slots). The five behind it do.
        QueueRules.Fits(Five, Units([D, D, D, D])[0]).ShouldBeFalse();
        QueueRules.Fill(Five, Units([D, D, D], [D, D], [T], [H], [D])).ShouldBe([0, 2, 3], "the first party fills the free slots");
        // Here the first party (tank and three) leaves one slot, the healer's, and no healer waits alone, only in the second party: the pass from the first
        // unit fails, the pass from the second unit groups the second party with the singles.
        QueueRules.Fill(Five, Units([T, D, D, D], [T, H], [D], [D], [D])).ShouldBe([1, 2, 3, 4]);
    }

    [Fact]
    public void Two_characters_one_of_whom_blocks_the_other_are_never_grouped()
    {
        var pair = Group((T, 1), (Any, 1));
        var units = Units([T], [D], [D]);   // ids 1, 2, 3
        QueueRules.Fill(pair, units).ShouldBe([0, 1]);
        QueueRules.Fill(pair, units, (a, b) => a == 2 && b == 1).ShouldBe([0, 2], "2 blocks 1: the third is taken instead");
        QueueRules.Fill(pair, units, (a, b) => a == 1 && b == 2).ShouldBe([0, 2], "1 blocks 2: the same, a block counts both ways");
        QueueRules.Fill(pair, units, (a, b) => a == 1).ShouldBeNull("the tank blocks everybody");
        // A block inside a party that queued together is theirs to live with: only characters of different units are compared.
        QueueRules.Fill(pair, Units([T, D]), (_, _) => true).ShouldBe([0]);
    }

    [Fact]
    public void The_same_queue_gives_the_same_group_every_time()
    {
        var units = Units([D], [T, H], [D], [S], [T], [D, D], [H]);
        var first = QueueRules.Fill(Five, units);
        for (var i = 0; i < 20; i++) QueueRules.Fill(Five, units).ShouldBe(first);
        first.ShouldBe([0, 1, 2, 3]);
    }

    [Theory]
    // role, queued of it, queued in all, short?
    [InlineData(T, 0, 0, true)]     // nobody queued: every role the group names is short
    [InlineData(T, 0, 9, true)]
    [InlineData(T, 1, 5, false)]    // one tank in five: exactly its share
    [InlineData(T, 1, 6, true)]     // one in six: below one in five
    [InlineData(T, 2, 10, false)]
    [InlineData(T, 2, 11, true)]
    [InlineData(H, 1, 4, false)]
    [InlineData(D, 0, 0, false)]    // the group names no damage slot: damage is never short
    [InlineData(S, 0, 3, false)]
    [InlineData(Any, 0, 0, false)]  // "any" is no role
    public void A_role_is_short_while_its_share_of_the_queued_is_below_its_share_of_the_group(string role, int ofRole, int queued, bool isShort) =>
        QueueRules.IsShort(Five, role, ofRole, queued).ShouldBe(isShort);

    [Fact]
    public void The_level_range_has_a_lower_end_and_an_optional_upper_end()
    {
        var open = new MapQueueDef { MinLevel = 10 };
        (QueueRules.LevelFits(open, 9), QueueRules.LevelFits(open, 10), QueueRules.LevelFits(open, 99)).ShouldBe((false, true, true));
        var band = new MapQueueDef { MinLevel = 10, MaxLevel = 20 };
        (QueueRules.LevelFits(band, 10), QueueRules.LevelFits(band, 20), QueueRules.LevelFits(band, 21)).ShouldBe((true, true, false));
    }

    [Fact]
    public void A_queue_s_content_is_checked()
    {
        QueueRules.Problems(new MapQueueDef { Composition = Five, MinLevel = 10 }, 5).ShouldBeEmpty();
        string[] Paths(MapQueueDef queue, int max = 5) => QueueRules.Problems(queue, max).Select(p => p.Path).ToArray();
        Paths(new MapQueueDef()).ShouldBe(["queue.composition"]);
        Paths(new MapQueueDef { Composition = Group((T, 1), ("carry", 1)) }).ShouldBe(["queue.composition[1].role"]);
        Paths(new MapQueueDef { Composition = Group((T, 1), (T, 1)) }).ShouldBe(["queue.composition[1].role"]);
        Paths(new MapQueueDef { Composition = Group((T, 0)) }).ShouldBe(["queue.composition[0].count"]);
        Paths(new MapQueueDef { Composition = Five }, max: 4).ShouldBe(["queue.composition"]);
        Paths(new MapQueueDef { Composition = Five, MinLevel = 0 }).ShouldBe(["queue.min_level"]);
        Paths(new MapQueueDef { Composition = Five, MinLevel = 10, MaxLevel = 9 }).ShouldBe(["queue.max_level"]);
    }

    [Fact]
    public void The_queue_s_numbers_and_the_short_role_bonus_are_checked()
    {
        QueueRules.Problems(new QueueBalanceDef()).ShouldBeEmpty("the defaults, with no bonus");
        string[] Paths(QueueBalanceDef balance) => QueueRules.Problems(balance).Select(p => p.Path).ToArray();
        Paths(new QueueBalanceDef { ConfirmTimeoutMs = 100 }).ShouldBe(["queue.confirm_timeout_ms"]);
        Paths(new QueueBalanceDef { EnterTimeoutMs = 10_000_000 }).ShouldBe(["queue.enter_timeout_ms"]);
        ShortRoleBonusDef Bonus(params (string Kind, int Percent)[] bonuses) =>
            new() { Name = "Hazard Pay", Bonuses = bonuses.Select(b => new LiveEventBonusDef { Kind = b.Kind, Percent = b.Percent }).ToArray() };
        Paths(new QueueBalanceDef { ShortRoleBonus = Bonus((BonusKinds.Currency, 30), (BonusKinds.DropRate, 30)) }).ShouldBeEmpty();
        Paths(new QueueBalanceDef { ShortRoleBonus = Bonus() }).ShouldBe(["queue.short_role_bonus.bonuses"]);
        Paths(new QueueBalanceDef { ShortRoleBonus = Bonus((BonusKinds.Currency, 30)) with { Name = " " } }).ShouldBe(["queue.short_role_bonus.name"]);
        Paths(new QueueBalanceDef { ShortRoleBonus = Bonus((BonusKinds.Exp, 30)) }).ShouldBe(["queue.short_role_bonus.bonuses[0].kind"], "a run pays currency and loot, not EXP");
        Paths(new QueueBalanceDef { ShortRoleBonus = Bonus((BonusKinds.Currency, 30), (BonusKinds.Currency, 10)) }).ShouldBe(["queue.short_role_bonus.bonuses[1].kind"]);
        Paths(new QueueBalanceDef { ShortRoleBonus = Bonus((BonusKinds.DropRate, 0)) }).ShouldBe(["queue.short_role_bonus.bonuses[0].percent"]);
        Paths(new QueueBalanceDef { ShortRoleBonus = Bonus((BonusKinds.DropRate, 1001)) }).ShouldBe(["queue.short_role_bonus.bonuses[0].percent"]);
    }

    [Fact]
    public void A_carried_drop_bonus_is_one_more_roll_at_that_share_of_every_chance()
    {
        var table = new DropTableDef
        {
            Id = "drop.t",
            Entries = [new DropEntryDef { ItemId = "item.a", Chance = 1, Min = 1, Max = 1 }, new DropEntryDef { ItemId = "item.b", Chance = 0.5, Min = 2, Max = 2 }],
        };
        var rolled = new List<RolledDrop>();
        // At 100 percent it is the table's own roll: the same seed, the same drops.
        var plain = new List<RolledDrop>();
        DropRoller.Roll(table, new Pcg32Random(7, 1), plain);
        DropRoller.RollShare(table, new Pcg32Random(7, 1), rolled, 100);
        rolled.ShouldBe(plain);
        // At 30 percent, over many rolls, a sure drop comes about three times in ten and a one-in-two drop about three in twenty.
        var random = new Pcg32Random(1021, 3);
        rolled.Clear();
        const int Rolls = 20_000;
        for (var i = 0; i < Rolls; i++) DropRoller.RollShare(table, random, rolled, 30);
        ((double)rolled.Count(d => d.ItemId == "item.a") / Rolls).ShouldBeInRange(0.28, 0.32);
        ((double)rolled.Count(d => d.ItemId == "item.b") / Rolls).ShouldBeInRange(0.135, 0.165);
        rolled.Where(d => d.ItemId == "item.b").ShouldAllBe(d => d.Quantity == 2);
        // Nothing at 0, and a share above the whole never passes a chance of 1 (no item twice from one entry).
        rolled.Clear();
        DropRoller.RollShare(table, random, rolled, 0);
        rolled.ShouldBeEmpty();
        DropRoller.RollShare(table, random, rolled, 1000);
        rolled.Count(d => d.ItemId == "item.a").ShouldBe(1);
    }
}
