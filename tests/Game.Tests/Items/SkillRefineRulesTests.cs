using Game.Shared.Definitions;
using Game.Shared.Guild;
using Game.Shared.Items;
using Game.Shared.Random;
using Game.Shared.Vocabulary;
using Game.Tests.World;
using static Game.Tests.Items.CardRefineRulesTests;

namespace Game.Tests.Items;

/// <summary>
/// T-1022, the pure rules of a refine opened through a skill: the chance (<c>success_percent</c> plus <c>refine_bonus</c> within
/// <c>skill_bonus_cap</c>, never above 100, never lower), the failure outcome that the bonus never changes, the crafter's stamp (written on a
/// success only, replaced by the next skill refine, untouched by an NPC's), and the stamp travelling with the entry through a trade, a storage move
/// and a pick-up. The NPC's numbers of the game's own <c>refine.yaml</c> are golden values.
/// </summary>
public class SkillRefineRulesTests
{
    private static readonly Guid Mika = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Tala = new("22222222-2222-2222-2222-222222222222");

    /// <summary>The test table of <see cref="CardRefineRulesTests.Table"/> (+1 100% keep, +2 50% keep, +3 50% down, +4 50% break) with a cap.</summary>
    private static RefineDef Table(int cap) => CardRefineRulesTests.Table() with { SkillBonusCap = cap };

    private static InventoryRules Rules(RefineDef refine) => new(new ItemLookup(InventoryRulesTests.Items()), InventoryRulesTests.Balance(10), refine);

    /// <summary>The one roll a refine draws, fixed: 0 to 99.</summary>
    private sealed class Roll(int value) : IRandom
    {
        public int Drawn { get; private set; }

        public int Next(int maxExclusive)
        {
            maxExclusive.ShouldBe(100);
            Drawn++;
            return value;
        }

        public uint NextUInt() => throw new NotSupportedException();

        public double NextDouble() => throw new NotSupportedException();
    }

    private sealed class Bag
    {
        private long _ids;
        public readonly InventoryState State = new();
        public readonly InventoryRules Rules;

        public Bag(RefineDef refine) => Rules = SkillRefineRulesTests.Rules(refine);

        public long NewId() => ++_ids;

        public long Add(string item, int quantity = 1, int refine = 0, Guid? crafter = null)
        {
            var delta = new InventoryDelta();
            Rules.TryAdd(State, item, quantity, int.MaxValue, NewId, delta, 0, null, refine, crafter: crafter).ShouldBeNull();
            return delta.Upserted.Last().Id;
        }

        public string Refine(long entry, int roll, SkillRefine? bySkill, InventoryDelta? delta = null)
        {
            Rules.PlanRefine(State, entry, out var plan).ShouldBeNull();
            var random = new Roll(roll);
            var result = Rules.ApplyRefine(State, plan!, random, delta ?? new InventoryDelta(), bySkill);
            random.Drawn.ShouldBe(1, "one roll, with or without a skill");
            return result;
        }
    }

    // ---- the chance ----

    [Theory]
    [InlineData(50, 0, 10, 50)]     // no bonus: the step's chance
    [InlineData(50, 4, 10, 54)]
    [InlineData(50, 10, 10, 60)]    // at the cap
    [InlineData(50, 25, 10, 60)]    // above the cap: the rest does not count
    [InlineData(50, 25, 0, 50)]     // a cap of 0 (the default): a skill's refine has the NPC's chance
    [InlineData(95, 10, 10, 100)]   // never above 100
    [InlineData(100, 10, 10, 100)]
    [InlineData(50, -20, 10, 50)]   // a negative stat never lowers a chance
    [InlineData(50, 80, 200, 100)]  // a cap out of range counts as 100 (validation refuses it in content)
    [InlineData(50, 5, -3, 50)]     // and one below 0 as 0
    public void A_skills_refine_adds_the_bonus_within_the_cap_and_never_passes_100(int step, int bonus, int cap, int expected)
    {
        var rules = Rules(Table(cap));
        var level = new RefineLevelDef { Level = 1, SuccessPercent = step, MaterialItemId = Shard, MaterialQuantity = 1, Failure = RefineFailures.Break };

        rules.SuccessPercent(level, new SkillRefine(bonus, Mika)).ShouldBe(expected);
        rules.SuccessPercent(level).ShouldBe(step, "an NPC's refine never counts the stat");
        rules.SuccessPercent(level, null).ShouldBe(step);
    }

    /// <summary>
    /// Golden values (hard rule 9): the game's own table as the NPC gives it, which T-1022 must not move, and as the skill gives it at its top level
    /// (<c>skill.asset_appraisal</c> level 5: +10, the cap). The failure outcomes are the table's in both.
    /// </summary>
    [Fact]
    public void The_games_refine_table_is_unchanged_for_the_npc_and_ten_points_better_through_the_top_level_skill()
    {
        var db = TestGrids.SampleContent;
        var refine = db.Refine;
        var rules = new InventoryRules(new ItemLookup(db.Items.All.ToDictionary(i => i.Id, StringComparer.Ordinal)), db.Balance.Inventory, refine);

        refine.MaxLevel.ShouldBe(7);
        refine.SkillBonusCap.ShouldBe(10);
        refine.Levels.Select(l => rules.SuccessPercent(l)).ShouldBe([100, 100, 90, 75, 60, 45, 30]);
        refine.Levels.Select(l => l.MaterialQuantity).ShouldBe([1, 1, 1, 2, 2, 3, 3]);
        refine.Levels.Select(l => l.Failure).ShouldBe(
            [RefineFailures.Keep, RefineFailures.Keep, RefineFailures.Keep, RefineFailures.Keep, RefineFailures.Down, RefineFailures.Down, RefineFailures.Break]);
        refine.Levels.ShouldAllBe(l => l.MaterialItemId == "item.temper_shard");

        refine.Levels.Select(l => rules.SuccessPercent(l, new SkillRefine(2, Mika))).ShouldBe([100, 100, 92, 77, 62, 47, 32]);    // level 1 of the skill
        refine.Levels.Select(l => rules.SuccessPercent(l, new SkillRefine(10, Mika))).ShouldBe([100, 100, 100, 85, 70, 55, 40]);  // level 5
        refine.Levels.Select(l => rules.SuccessPercent(l, new SkillRefine(99, Mika))).ShouldBe([100, 100, 100, 85, 70, 55, 40]);  // the cap holds
    }

    [Fact]
    public void The_same_roll_fails_at_the_npc_and_succeeds_through_the_skill_only_inside_the_bonus()
    {
        // +2 is 50%: a roll below 50 succeeds. With +6 it is 56%: 55 succeeds, 56 does not.
        foreach (var (roll, bySkill, expected) in new[]
                 {
                     (49, false, RefineResults.Success), (50, false, RefineResults.Keep), (55, false, RefineResults.Keep),
                     (50, true, RefineResults.Success), (55, true, RefineResults.Success), (56, true, RefineResults.Keep), (99, true, RefineResults.Keep),
                 })
        {
            var bag = new Bag(Table(10));
            var vest = bag.Add(Vest, refine: 1);
            bag.Add(Shard, 2);
            bag.Refine(vest, roll, bySkill ? new SkillRefine(6, Mika) : null).ShouldBe(expected, $"roll {roll}, by skill {bySkill}");
            bag.State.Find(vest)!.Refine.ShouldBe(expected == RefineResults.Success ? 2 : 1);
            bag.State.Entries.Count(e => e.ItemId == Shard).ShouldBe(0, "the material is used up either way");
        }
    }

    // ---- the failure rule ----

    [Theory]
    [InlineData(1, RefineFailures.Keep, 1)]
    [InlineData(2, RefineFailures.Down, 1)]
    [InlineData(3, RefineFailures.Break, -1)]
    public void A_failed_skill_refine_does_exactly_what_the_step_says(int from, string outcome, int after)
    {
        var withSkill = new Bag(Table(10));
        var atNpc = new Bag(Table(10));
        foreach (var (bag, bySkill) in new[] { (withSkill, new SkillRefine(10, Mika)), (atNpc, (SkillRefine?)null) })
        {
            var vest = bag.Add(Vest, refine: from, crafter: Tala);
            bag.Add(Shard, 2);
            bag.Refine(vest, 99, bySkill).ShouldBe(outcome);
            var now = bag.State.Find(vest);
            if (after < 0) now.ShouldBeNull("broken: the entry is gone");
            else
            {
                now!.Refine.ShouldBe(after);
                now.Crafter.ShouldBe(Tala, "a failure leaves an earlier stamp alone");
            }
        }
        Describe(withSkill.State).ShouldBe(Describe(atNpc.State), "the bonus changes the chance and nothing else");
    }

    // ---- the stamp ----

    [Fact]
    public void A_successful_skill_refine_stamps_the_entry_and_the_next_one_by_someone_else_replaces_the_stamp()
    {
        var bag = new Bag(Table(10));
        var vest = bag.Add(Vest);
        bag.Add(Shard, 9);
        bag.State.Find(vest)!.Crafter.ShouldBeNull();

        var delta = new InventoryDelta();
        bag.Refine(vest, 0, new SkillRefine(0, Mika), delta).ShouldBe(RefineResults.Success);
        bag.State.Find(vest)!.Crafter.ShouldBe(Mika);
        delta.Upserted.Single(e => e.Id == vest).Crafter.ShouldBe(Mika, "the change the owner is sent carries it");

        bag.Refine(vest, 99, new SkillRefine(0, Tala)).ShouldBe(RefineResults.Keep);
        bag.State.Find(vest)!.Crafter.ShouldBe(Mika, "a failure stamps nothing");

        bag.Refine(vest, 0, new SkillRefine(0, Tala)).ShouldBe(RefineResults.Success);
        bag.State.Find(vest)!.Crafter.ShouldBe(Tala);
        bag.State.Find(vest)!.Refine.ShouldBe(2);
    }

    [Fact]
    public void An_npcs_refine_neither_writes_nor_removes_a_stamp()
    {
        var bag = new Bag(Table(10));
        var plain = bag.Add(Vest);
        var stamped = bag.Add(Buckler, refine: 0, crafter: Mika);
        bag.Add(Shard, 2);

        bag.Refine(plain, 0, null).ShouldBe(RefineResults.Success);
        bag.Refine(stamped, 0, null).ShouldBe(RefineResults.Success);

        bag.State.Find(plain)!.Crafter.ShouldBeNull();
        bag.State.Find(stamped)!.Crafter.ShouldBe(Mika);
    }

    [Fact]
    public void A_skill_refine_by_a_character_without_an_id_stamps_nothing_and_keeps_an_earlier_stamp()
    {
        var bag = new Bag(Table(10));
        var vest = bag.Add(Vest, crafter: Mika);
        bag.Add(Shard);

        bag.Refine(vest, 0, new SkillRefine(10, null)).ShouldBe(RefineResults.Success);

        bag.State.Find(vest)!.Crafter.ShouldBe(Mika);
    }

    [Fact]
    public void The_stamp_is_part_of_what_an_entry_is_and_a_copy_with_another_slot_keeps_it()
    {
        var a = new InventoryEntry(1, Vest, 1) { Refine = 1, Crafter = Mika };
        a.ShouldBe(new InventoryEntry(1, Vest, 1) { Refine = 1, Crafter = Mika });
        a.ShouldNotBe(new InventoryEntry(1, Vest, 1) { Refine = 1 });
        a.ShouldNotBe(new InventoryEntry(1, Vest, 1) { Refine = 1, Crafter = Tala });
        new InventoryEntry(1, Vest, 1).Crafter.ShouldBeNull("an entry made without one (an old save) has none");

        // Equip and unequip replace the entry with a copy that differs in its slot only.
        var worn = a with { Slot = EquipSlots.Body };
        worn.Crafter.ShouldBe(Mika);
        (worn with { Slot = null }).ShouldBe(a);
    }

    // ---- the stamp travels ----

    [Fact]
    public void A_dropped_stamped_item_is_picked_up_with_its_stamp_and_a_stack_never_gets_one()
    {
        var bag = new Bag(Table(10));
        // What a pick-up of a dropped equipment item passes on: its id, cards, level and stamp.
        var delta = new InventoryDelta();
        bag.Rules.TryAdd(bag.State, Vest, 1, int.MaxValue, bag.NewId, delta, instanceId: 77, cards: null, refine: 0, crafter: Mika).ShouldBeNull();
        bag.State.Find(77)!.Crafter.ShouldBe(Mika, "stamped at +0 too (a later failure took the level down)");

        bag.Rules.TryAdd(bag.State, Shard, 3, int.MaxValue, bag.NewId, delta, crafter: Mika).ShouldBeNull();
        bag.State.Entries.Single(e => e.ItemId == Shard).Crafter.ShouldBeNull();
    }

    [Fact]
    public void A_trade_moves_a_stamped_item_with_its_stamp()
    {
        var rules = Rules(Table(10));
        var (ada, bo) = (new InventoryState(), new InventoryState());
        var vest = new InventoryEntry(5, Vest, 1) { Refine = 3, Crafter = Mika };
        ada.SetEntries([vest]);
        long ids = 100;

        TradeRules.TrySwap(rules, ada, new TradeOffer([new TradeLine(vest, 1)], 0), int.MaxValue, bo, TradeOffer.Empty, int.MaxValue, () => ++ids,
            new InventoryDelta(), new InventoryDelta(), out _).ShouldBeNull();

        ada.Find(5).ShouldBeNull();
        bo.Find(5).ShouldBe(vest);
        bo.Find(5)!.Crafter.ShouldBe(Mika);
    }

    [Fact]
    public void A_storage_deposit_and_withdrawal_move_a_stamped_item_with_its_stamp()
    {
        var rules = Rules(Table(10));
        var bag = new InventoryState();
        var vest = new InventoryEntry(5, Vest, 1) { Refine = 3, Crafter = Mika };
        bag.SetEntries([vest]);
        long ids = 100;

        GuildStorageRules.TryTake(rules, bag, 5, 1, 0, () => ++ids, new InventoryDelta(), out var moved).ShouldBeNull();
        moved.ShouldBe(vest, "what the storage is handed: the whole entry, stamp and all");
        bag.Find(5).ShouldBeNull();

        GuildStorageRules.TryGive(rules, bag, moved, 0, int.MaxValue, new InventoryDelta()).ShouldBeNull();
        bag.Find(5)!.Crafter.ShouldBe(Mika);
    }

    private static string Describe(InventoryState state) =>
        string.Join(" ", state.Entries.Select(e => $"{e.Id}:{e.ItemId}x{e.Quantity}+{e.Refine}{(e.Crafter is { } c ? "by" + c.ToString("N")[..4] : "")}"));
}
