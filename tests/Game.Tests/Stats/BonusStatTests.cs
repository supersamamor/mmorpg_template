using Game.Shared.Definitions;
using Game.Shared.Formulas;
using Game.Shared.Skills;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Tests.Combat;

namespace Game.Tests.StatPipeline; // not Game.Tests.Stats: that would shadow Vocabulary.Stats in sibling test namespaces

/// <summary>
/// T-1001: the bonus stats (<c>crit_damage</c>, <c>damage_dealt</c>, <c>damage_taken</c>, <c>heal_power</c>, <c>heal_taken</c>, <c>skill_range</c>) in the
/// §6.1 pipeline. They are derived stats with no formula in the sample content: base 0, which is neutral, so only modifiers move them.
/// </summary>
public class BonusStatTests
{
    private static StatSheet Sheet(params (string Stat, string Formula)[] derived)
    {
        var set = new FormulaSetDef { Derived = derived.ToDictionary(d => d.Stat, d => d.Formula) };
        return new StatSheet(DerivedStatFormulas.Compile(set));
    }

    public static TheoryData<string> Bonuses => new(DerivedStats.Bonuses.Ordered);

    [Fact]
    public void The_bonus_stats_are_derived_stats_and_the_last_fifteen()
    {
        DerivedStats.Bonuses.Ordered.ShouldBe(["crit_damage", "damage_dealt", "damage_taken", "heal_power", "heal_taken", "skill_range", "threat", "cooldown_mod", "sp_cost_mod",
            "shop_buy_mod", "shop_sell_mod", "item_power", "item_cooldown_mod", "exp_gain", "refine_bonus"]);   // threat: T-1004; cooldown_mod, sp_cost_mod: T-1006; the four before exp_gain: T-1009; exp_gain: T-1019; refine_bonus: T-1022
        DerivedStats.All.Ordered.TakeLast(15).ShouldBe(DerivedStats.Bonuses.Ordered);
        foreach (var stat in DerivedStats.Bonuses) StatIndex.IsPrimary(StatIndex.IndexOf(stat)).ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(Bonuses))]
    public void Is_zero_for_every_sample_job_and_monster_so_no_existing_number_moves(string stat)
    {
        var db = CombatTestContent.Db;
        db.Formulas.Derived.ShouldNotContainKey(stat);   // the sample content gives it no formula: the base is the pipeline's 0
        foreach (var job in db.Jobs.All)
            CombatTestContent.Character(job.Id, 50, 30, 20, 20, 20, 20, 20, 20).Get(stat).ShouldBe(0, job.Id);
        foreach (var monster in db.Monsters.All)
            CombatTestContent.Monster(monster.Id).Get(stat).ShouldBe(0, monster.Id);
    }

    [Theory]
    [MemberData(nameof(Bonuses))]
    public void Is_moved_by_flat_modifiers_from_any_source_and_comes_back_when_the_source_goes(string stat)
    {
        var sheet = Sheet();
        sheet.Base.JobLevel = 12;
        var context = new FormulaContext();
        context[FormulaVariables.JobLevel] = 12;
        context[FormulaVariables.SkillLevel] = 3;
        sheet.Modifiers.Add("job:job.x", CompiledModifier.Compile(new ModifierDef(stat, ModifierOp.Flat, "job_level / 2")), context);   // a job bonus
        sheet.Modifiers.Add("equip:item.x", stat, ModifierOp.Flat, 5);                                                                 // equipment
        sheet.Modifiers.Add("status:status.x", CompiledModifier.Compile(new ModifierDef(stat, ModifierOp.Flat, "level * 3")), context); // a status

        sheet.Get(stat).ShouldBe(6 + 5 + 9);

        sheet.Modifiers.RemoveBySource("status:status.x");
        sheet.Get(stat).ShouldBe(11);
        sheet.Modifiers.RemoveBySource("job:job.x");
        sheet.Modifiers.RemoveBySource("equip:item.x");
        sheet.Get(stat).ShouldBe(0);
    }

    [Theory]
    [MemberData(nameof(Bonuses))]
    public void A_percent_modifier_alone_does_nothing_because_the_base_is_zero(string stat)
    {
        var sheet = Sheet();
        sheet.Modifiers.Add("a", stat, ModifierOp.Percent, 50);
        sheet.Get(stat).ShouldBe(0);

        sheet.Modifiers.Add("b", stat, ModifierOp.Flat, 20);
        sheet.Get(stat).ShouldBe(30);   // (0 + 20) × 1.5

        sheet.Modifiers.Add("c", stat, ModifierOp.Override, -5);
        sheet.Get(stat).ShouldBe(-5);
    }

    [Fact]
    public void Content_may_give_a_bonus_stat_a_formula_and_then_that_is_its_base()
    {
        var sheet = Sheet((DerivedStats.CritDamage, "luk * 2"), (DerivedStats.SkillRange, "floor(dex / 50)"));
        sheet.Base[PrimaryStats.Luk] = 10;
        sheet.Base[PrimaryStats.Dex] = 120;
        sheet.Modifiers.Add("a", DerivedStats.CritDamage, ModifierOp.Percent, 50);

        sheet.Get(DerivedStats.CritDamage).ShouldBe(30);
        sheet.Get(DerivedStats.SkillRange).ShouldBe(2);
        sheet.Get(DerivedStats.DamageDealt).ShouldBe(0);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(12, 1.12)]
    [InlineData(100, 2)]
    [InlineData(-25, 0.75)]
    [InlineData(-100, 0)]
    [InlineData(-400, 0)]       // never below 0: a bonus stat cannot turn damage into healing
    public void GetMultiplier_is_one_plus_the_percent_points_never_below_zero(double points, double expected)
    {
        var sheet = Sheet();
        if (points != 0) sheet.Modifiers.Add("a", DerivedStats.DamageTaken, ModifierOp.Flat, points);

        sheet.GetMultiplier(StatIndex.IndexOf(DerivedStats.DamageTaken)).ShouldBe(expected, 1e-12);
    }

    [Fact]
    public void GetMultiplier_of_an_untouched_stat_is_exactly_one()
    {
        var sheet = Sheet();
        foreach (var stat in DerivedStats.Bonuses) sheet.GetMultiplier(StatIndex.IndexOf(stat)).ShouldBe(1.0);   // exact: × 1 changes no number
    }

    // ---- skill_range (SkillRules.Range) ----

    [Theory]
    [InlineData(5, 0, 5)]
    [InlineData(5, 2, 7)]
    [InlineData(5, 2.9, 7)]      // floored
    [InlineData(1, 2, 3)]        // a melee skill reaches further too
    [InlineData(5, -2, 3)]
    [InlineData(5, -10, 1)]      // never below 1: it stays a skill aimed at something
    [InlineData(0, 3, 0)]        // a skill on the caster itself has no range to extend
    [InlineData(-1, 3, -1)]
    public void Skill_range_is_added_to_a_skill_that_has_a_range(int range, double bonus, int expected)
    {
        var sheet = Sheet();
        if (bonus != 0) sheet.Modifiers.Add("a", DerivedStats.SkillRange, ModifierOp.Flat, bonus);

        SkillRules.Range(new SkillTargetDef { Range = range }, sheet).ShouldBe(expected);
        SkillRules.Range(new SkillTargetDef { Range = range, Ground = true }, sheet).ShouldBe(expected);   // ground skills alike
    }

    [Fact]
    public void Skill_range_without_a_sheet_is_the_skills_own_range()
    {
        SkillRules.Range(new SkillTargetDef { Range = 4 }, null).ShouldBe(4);
        Should.Throw<ArgumentNullException>(() => SkillRules.Range(null!, null));
    }

    // ---- formula variables ----

    [Fact]
    public void Every_bonus_stat_is_a_caster_and_a_target_formula_variable()
    {
        foreach (var stat in DerivedStats.Bonuses)
        {
            FormulaVariables.Caster.Contains(stat).ShouldBeTrue(stat);
            FormulaVariables.Target.Contains(FormulaVariables.TargetPrefix + stat).ShouldBeTrue(stat);
        }
    }

    [Fact]
    public void The_situation_variables_are_in_the_whitelist_but_not_among_the_standing_ones()
    {
        FormulaVariables.Situation.Ordered.ShouldBe(["hp_percent", "t_hp_percent", "distance", "carried_weight", "stacks", "t_stacks"]);
        foreach (var name in FormulaVariables.Situation)
        {
            FormulaVariables.All.Contains(name).ShouldBeTrue(name);
            FormulaVariables.Standing.Contains(name).ShouldBeFalse(name);
            FormulaSymbols.Default.TryGetSlot(name, out _).ShouldBeTrue(name);
            FormulaSymbols.Standing.TryGetSlot(name, out _).ShouldBeFalse(name);
        }
        FormulaVariables.Fighting.Count.ShouldBe(FormulaVariables.Standing.Count + FormulaVariables.Situation.Count);
        // T-1006: the whitelist also holds the two trigger variables, which only a trigger's chance and effects may read.
        FormulaVariables.All.Count.ShouldBe(FormulaVariables.Fighting.Count + FormulaVariables.TriggerEvent.Count);
        foreach (var name in FormulaVariables.TriggerEvent)
        {
            FormulaSymbols.Default.TryGetSlot(name, out _).ShouldBeTrue(name);
            FormulaSymbols.Fighting.TryGetSlot(name, out _).ShouldBeFalse(name);
            FormulaSymbols.Standing.TryGetSlot(name, out _).ShouldBeFalse(name);
        }
        FormulaVariables.All.Contains("t_distance").ShouldBeFalse();
        FormulaVariables.All.Contains("t_carried_weight").ShouldBeFalse();
    }

    [Fact]
    public void A_derived_stat_formula_may_not_read_the_situation()
    {
        var set = new FormulaSetDef { Derived = new Dictionary<string, string> { [DerivedStats.Atk] = "str + hp_percent" } };

        Should.Throw<ArgumentException>(() => DerivedStatFormulas.Compile(set)).Message.ShouldContain("hp_percent");
        FormulaSources.Of(set).Single(s => s.Path == "derived.atk").Symbols.ShouldBe(FormulaSymbols.Standing);
    }

    // ---- cooldown_mod and sp_cost_mod (T-1006) ----

    private static readonly SkillBalanceDef Bounds = new() { CooldownModMin = -80, CooldownModMax = 400, SpCostModMin = -60, SpCostModMax = 200 };

    [Theory]
    [InlineData(0, 30, 6000)]            // neutral: the formulas' own numbers
    [InlineData(-25, 22, 4500)]          // floor(22.5)
    [InlineData(-50, 15, 3000)]
    [InlineData(10, 33, 6600)]
    [InlineData(-60, 12, 2400)]
    [InlineData(-70, 12, 1800)]          // the cost stops at its bound (-60), the cooldown goes on to its own (-80)
    [InlineData(-100, 12, 1200)]
    [InlineData(-1000, 12, 1200)]        // never negative, however far the stat goes
    [InlineData(200, 90, 18000)]
    [InlineData(300, 90, 24000)]
    [InlineData(9999, 90, 30000)]
    public void The_cost_and_the_cooldown_of_a_skill_follow_the_casters_stats_within_their_bounds(double mod, int cost, long cooldown)
    {
        var sheet = Sheet();
        sheet.Modifiers.Add("status:status.x", DerivedStats.SpCostMod, ModifierOp.Flat, mod);
        sheet.Modifiers.Add("status:status.x", DerivedStats.CooldownMod, ModifierOp.Flat, mod);
        var scratch = new FormulaContext();

        SkillRules.SpCost(sheet, Formula.Compile("10 * level"), 3, scratch, Bounds).ShouldBe(cost);
        SkillRules.Cooldown(sheet, Formula.Compile("8000 - level * 500"), 4, scratch, Bounds).ShouldBe(cooldown);

        sheet.Modifiers.RemoveBySource("status:status.x");
        SkillRules.SpCost(sheet, Formula.Compile("10 * level"), 3, scratch, Bounds).ShouldBe(30);
        SkillRules.Cooldown(sheet, Formula.Compile("8000 - level * 500"), 4, scratch, Bounds).ShouldBe(6000);
    }

    [Fact]
    public void The_two_skill_stats_change_nothing_else_and_a_formula_below_0_stays_0()
    {
        var sheet = Sheet();
        sheet.Modifiers.Add("test", DerivedStats.SpCostMod, ModifierOp.Flat, 50);
        sheet.Modifiers.Add("test", DerivedStats.CooldownMod, ModifierOp.Flat, 50);
        var scratch = new FormulaContext();

        SkillRules.SpCost(sheet, Formula.Compile("level - 9"), 1, scratch, Bounds).ShouldBe(0);
        SkillRules.Cooldown(sheet, Formula.Compile("level - 9"), 1, scratch, Bounds).ShouldBe(0);
        SkillRules.SpCost(sheet, Formula.Compile("7"), 1, scratch).ShouldBe(10);          // without bounds: the widest valid ones; floor(10.5)
        SkillRules.ModMultiplier(0, -80, 400).ShouldBe(1);
        SkillRules.ModMultiplier(double.NaN, -80, 400).ShouldBe(1);
        SkillRules.ModMultiplier(-500, -100, 0).ShouldBe(0);
        foreach (var other in DerivedStats.Bonuses.Except([DerivedStats.SpCostMod, DerivedStats.CooldownMod])) sheet.Get(other).ShouldBe(0, other);
    }

    [Theory]
    [InlineData(1, true, 0)]
    [InlineData(1.5, true, 0)]
    [InlineData(0, false, 0)]
    [InlineData(-0.2, false, 0)]
    [InlineData(double.NaN, false, 0)]
    [InlineData(0.5, true, 1)]      // the roll 0.25 is below it
    [InlineData(0.2, false, 1)]     // and not below this
    public void A_trigger_rolls_only_for_a_chance_strictly_between_0_and_1(double chance, bool fires, int rolls)
    {
        var random = new ScriptedRandom(0.25);

        Game.Shared.Effects.TriggerRules.Fires(chance, random).ShouldBe(fires);

        random.Remaining.ShouldBe(1 - rolls);
    }

    [Fact]
    public void A_triggers_chance_sees_the_owner_the_other_party_the_stacks_and_the_event()
    {
        var def = new TriggerDef
        {
            On = "hit", StacksOf = "status.a", Effects = [new HealEffect { Amount = "1" }],
            Chance = "level + str * 10 + t_str * 100 + hp_percent / 2 + t_hp_percent + stacks * 1000 + t_stacks * 10000 + event_amount * 100000 + event_sp_cost * 1000000",
        };
        var status = new StatusDef { Id = "status.b", Triggers = [def] };
        var trigger = new Game.Shared.Effects.CompiledStatus(status).Triggers.Single();
        var owner = Sheet();
        owner.Base[PrimaryStats.Str] = 3;
        var other = Sheet();
        other.Base[PrimaryStats.Str] = 4;
        var scratch = new FormulaContext(FormulaSymbols.Default);

        Game.Shared.Effects.TriggerRules.Chance(trigger, scratch, owner, other, level: 2, ownerHpPercent: 50, otherHpPercent: 40, stacks: 1, otherStacks: 2, eventAmount: 3, eventSpCost: 4)
            .ShouldBe(2 + 30 + 400 + 25 + 40 + 1000 + 20000 + 300000 + 4000000);
        Game.Shared.Effects.TriggerRules.Chance(trigger, scratch, owner, null, 2, 50, 40, 1, 2, 3, 4).ShouldBe(2 + 30 + 25 + 1000 + 20000 + 300000 + 4000000);   // nobody there: no t_ numbers
        (trigger.On, trigger.Target, trigger.FromStatus, trigger.SourceId, trigger.Index, trigger.Always).ShouldBe(
            (Game.Shared.Effects.TriggerOn.Hit, Game.Shared.Effects.TriggerTarget.Self, true, "status.b", 0, false));
        new Game.Shared.Effects.CompiledStatus(status with { Triggers = [def with { Chance = "1" }] }).Triggers.Single().Always.ShouldBeTrue();
    }
}
