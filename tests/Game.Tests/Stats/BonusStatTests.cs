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
    public void The_bonus_stats_are_derived_stats_and_the_last_seven()
    {
        DerivedStats.Bonuses.Ordered.ShouldBe(["crit_damage", "damage_dealt", "damage_taken", "heal_power", "heal_taken", "skill_range", "threat"]);   // threat: T-1004
        DerivedStats.All.Ordered.TakeLast(7).ShouldBe(DerivedStats.Bonuses.Ordered);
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
        FormulaVariables.All.Count.ShouldBe(FormulaVariables.Standing.Count + FormulaVariables.Situation.Count);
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
}
