using Game.Shared.Combat;
using Game.Shared.Definitions;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using static Game.Tests.Combat.CombatTestContent;

namespace Game.Tests.Combat;

/// <summary>
/// T-1001 in <see cref="CombatResolver"/>: the <c>damage</c> options (<c>ignore_def</c>, <c>always_crit</c>, <c>true_damage</c>), the bonus stats a
/// hit reads (<c>crit_damage</c>, <c>damage_dealt</c>, <c>damage_taken</c>) and the situation variables. Auto-attacks are the contexts without an effect.
/// Pierce is checked against a plain hit on less defence, so these tests do not repeat the damage formulas of <c>formulas.yaml</c>.
/// </summary>
public class DamageOptionTests
{
    private const string Armoured = "monster.thornback_boar";

    // Rolls: the first lands the hit (chance 0.95), the second is far above any crit chance.
    private static CombatResolver NoCrit(string? critMultiplier = null) => new(Rules(critMultiplier), new ScriptedRandom(0.1, 0.99));

    private static CompiledDamageEffect Effect(DamageEffect effect) => CompiledDamageEffect.Compile(effect);

    /// <summary>The golden Warden (70 on a normal hit against the slime, see GoldenDamageTests) against the slime.</summary>
    private static AttackContext WardenOnSlime(CompiledDamageEffect? effect = null)
    {
        var ctx = Attack(Warden(bladeRefine: 3), "item.iron_blade", 3, "monster.gel_slime");
        ctx.DefenderElement = Elements.Neutral;
        ctx.Effect = effect;
        ctx.SkillLevel = 1;
        ctx.Breakdown = new DamageBreakdown();
        return ctx;
    }

    /// <summary>The Warden, or a caster for magic, against a neutral target with the given defences.</summary>
    private static AttackContext OnArmour(double def, double mdef, CompiledDamageEffect? effect, int level = 1, bool magic = false)
    {
        var target = Monster(Armoured);
        target.Modifiers.Add("test", DerivedStats.Def, ModifierOp.Override, def);
        target.Modifiers.Add("test", DerivedStats.Mdef, ModifierOp.Override, mdef);
        target.Modifiers.Add("test", DerivedStats.Flee, ModifierOp.Override, 0);
        var attacker = magic ? Character("job.spellbinder", 30, 20, str: 1, agi: 1, vit: 1, intel: 60, dex: 10, luk: 1) : Warden(bladeRefine: 3);
        var ctx = Attack(attacker, magic ? null : "item.iron_blade", magic ? 0 : 3, Armoured, target);
        ctx.DefenderElement = Elements.Neutral;
        ctx.Effect = effect;
        ctx.SkillLevel = level;
        ctx.Breakdown = new DamageBreakdown();
        return ctx;
    }

    private static int Plain(double def, double mdef, bool magic = false, string multiplier = "1") =>
        NoCrit().Resolve(OnArmour(def, mdef, Effect(new DamageEffect { Magic = magic, Multiplier = multiplier }), magic: magic)).Damage;

    private static double Step(AttackContext ctx, string name)
    {
        ctx.Breakdown!.TryGet(name, out var value).ShouldBeTrue(name + " in " + ctx.Breakdown);
        return value;
    }

    // ---- ignore_def ----

    [Theory]
    [InlineData("0", 1, 40)]
    [InlineData("0.25", 1, 30)]
    [InlineData("0.5", 1, 20)]
    [InlineData("1", 1, 0)]
    [InlineData("level * 0.25", 2, 20)]    // an expression of the skill level
    [InlineData("level", 3, 0)]            // computed above 1: clamped to all of it
    [InlineData("0 - level", 1, 40)]       // computed below 0: clamped to none
    [InlineData("t_def / 80", 1, 20)]      // it sees the real defence itself
    public void Ignore_def_is_the_share_of_the_defence_the_damage_formula_does_not_see(string share, int level, double seenDef)
    {
        var pierced = NoCrit().Resolve(OnArmour(40, 0, Effect(new DamageEffect { IgnoreDef = share }), level));

        pierced.Hit.ShouldBeTrue();
        pierced.Damage.ShouldBe(Plain(seenDef, 0));
        Plain(0, 0).ShouldBeGreaterThan(Plain(40, 0));   // the test target's defence matters at all
    }

    [Fact]
    public void Ignore_def_scales_mdef_for_a_magic_hit()
    {
        var ctx = OnArmour(0, 40, Effect(new DamageEffect { Magic = true, IgnoreDef = "0.5" }), magic: true);

        new CombatResolver(Rules(), new ScriptedRandom()).Resolve(ctx).Damage.ShouldBe(Plain(0, 20, magic: true));
        Plain(0, 20, magic: true).ShouldBeGreaterThan(Plain(0, 40, magic: true));
    }

    [Fact]
    public void Ignore_def_changes_only_the_damage_formula_every_other_formula_sees_the_real_defence()
    {
        // The multiplier reads t_def: 40 / 10 = 4 times the hit on no defence, not 0 times.
        var ctx = OnArmour(40, 0, Effect(new DamageEffect { IgnoreDef = "1", Multiplier = "t_def / 10" }));

        NoCrit().Resolve(ctx).Damage.ShouldBe(Plain(0, 0) * 4);
        Step(ctx, BreakdownSteps.Skill).ShouldBe(4);
        Step(ctx, BreakdownSteps.Defense).ShouldBe(Step(ctx, BreakdownSteps.Base));   // all of the defence is gone
    }

    [Fact]
    public void Ignore_def_leaves_a_defence_below_zero_as_it_is()
    {
        // A debuffed target (def -20) already takes more; piercing must not take that away.
        var pierced = NoCrit().Resolve(OnArmour(-20, 0, Effect(new DamageEffect { IgnoreDef = "0.5" })));

        pierced.Damage.ShouldBe(Plain(-20, 0));
        Plain(-20, 0).ShouldBeGreaterThan(Plain(0, 0));
    }

    // ---- true_damage ----

    [Fact]
    public void True_damage_skips_the_defence_and_the_element_table()
    {
        // The pair of the element table that hurts the attacker most (an immunity where the table has one).
        var worst = Db.Elements.Multipliers.SelectMany(row => row.Value.Select(cell => (Attack: row.Key, Defend: cell.Key, cell.Value))).MinBy(p => p.Value);
        worst.Value.ShouldBeLessThan(1);
        var normal = OnArmour(40, 0, Effect(new DamageEffect { Element = worst.Attack }));
        normal.DefenderElement = worst.Defend;
        var pure = OnArmour(40, 0, Effect(new DamageEffect { Element = worst.Attack, TrueDamage = true }));
        pure.DefenderElement = worst.Defend;

        var weak = NoCrit().Resolve(normal);
        var result = NoCrit().Resolve(pure);

        weak.Multiplier.ShouldBe(worst.Value);
        result.Multiplier.ShouldBe(1);
        result.Element.ShouldBe(worst.Attack);
        result.Damage.ShouldBe(Plain(0, 0));
        result.Damage.ShouldBeGreaterThan(weak.Damage);
        Step(pure, BreakdownSteps.Element).ShouldBe(1);
    }

    [Fact]
    public void True_damage_ignores_mdef_for_magic_and_makes_ignore_def_moot()
    {
        var ctx = OnArmour(0, 40, Effect(new DamageEffect { Magic = true, TrueDamage = true, IgnoreDef = "0" }), magic: true);

        new CombatResolver(Rules(), new ScriptedRandom()).Resolve(ctx).Damage.ShouldBe(Plain(0, 0, magic: true));
    }

    [Fact]
    public void True_damage_still_has_to_hit()
    {
        var rng = new ScriptedRandom(0.95);   // at the hit chance: a miss
        var miss = new CombatResolver(Rules(), rng).Resolve(OnArmour(40, 0, Effect(new DamageEffect { TrueDamage = true })));

        miss.Hit.ShouldBeFalse();
        miss.Damage.ShouldBe(0);
        rng.Remaining.ShouldBe(0);
    }

    // ---- always_crit ----

    [Fact]
    public void Always_crit_makes_a_landed_hit_critical_without_a_crit_roll()
    {
        var ctx = WardenOnSlime(Effect(new DamageEffect { AlwaysCrit = true }));
        var rng = new ScriptedRandom(0.1);   // the hit roll only: a second draw would fail the test

        var result = new CombatResolver(Rules(), rng).Resolve(ctx);

        result.Hit.ShouldBeTrue();
        result.Crit.ShouldBeTrue();
        result.Damage.ShouldBe(105);   // 70 × the content's 1.5
        rng.Remaining.ShouldBe(0);
        ctx.Breakdown!.TryGet(BreakdownSteps.CritChance, out _).ShouldBeFalse();
        ctx.Breakdown.TryGet(BreakdownSteps.CritRoll, out _).ShouldBeFalse();
        Step(ctx, BreakdownSteps.Crit).ShouldBe(1.5);
    }

    [Fact]
    public void Always_crit_does_not_make_a_miss_hit()
    {
        var miss = new CombatResolver(Rules(), new ScriptedRandom(0.95)).Resolve(WardenOnSlime(Effect(new DamageEffect { AlwaysCrit = true })));

        miss.Hit.ShouldBeFalse();
        miss.Crit.ShouldBeFalse();
        miss.Damage.ShouldBe(0);
    }

    [Theory]
    [InlineData(true, false)]    // magic: lands without a roll
    [InlineData(false, true)]    // a status tick: lands without a roll
    public void Always_crit_also_crits_damage_that_draws_no_rolls(bool magic, bool tick)
    {
        AttackContext Build(bool crit)
        {
            var ctx = OnArmour(10, 10, Effect(new DamageEffect { Magic = magic, AlwaysCrit = crit, Multiplier = "4" }), magic: magic);
            ctx.AlwaysHits = tick;
            return ctx;
        }
        var normal = new CombatResolver(Rules(), new ScriptedRandom()).Resolve(Build(false));
        var crit = new CombatResolver(Rules(), new ScriptedRandom()).Resolve(Build(true));

        normal.Crit.ShouldBeFalse();
        crit.Crit.ShouldBeTrue();
        crit.Damage.ShouldBe((int)Math.Floor(normal.Damage * 1.5 + 1e-9));
        crit.Damage.ShouldBeGreaterThan(normal.Damage);
    }

    // ---- crit_damage ----

    [Theory]
    [InlineData(0, 105)]       // 70 × 1.5: the content's multiplier alone
    [InlineData(50, 140)]      // 1.5 + 0.5
    [InlineData(25, 122)]      // 1.5 + 0.25 = 1.75 → 122.5
    [InlineData(-50, 70)]      // 1.5 − 0.5: a crit worth no more than a hit
    public void Crit_damage_adds_percent_points_to_the_crit_multiplier_of_an_auto_attack(double points, int expected)
    {
        var ctx = WardenOnSlime();
        if (points != 0) ctx.Attacker.Modifiers.Add("test", DerivedStats.CritDamage, ModifierOp.Flat, points);

        var crit = new CombatResolver(Rules(), new ScriptedRandom(0.1, 0.0)).Resolve(ctx);

        crit.Crit.ShouldBeTrue();
        crit.Damage.ShouldBe(expected);
        Step(ctx, BreakdownSteps.Crit).ShouldBe(1.5 + points / 100, 1e-12);
    }

    [Fact]
    public void Crit_damage_does_nothing_to_a_normal_hit_and_never_turns_the_multiplier_negative()
    {
        var normal = WardenOnSlime();
        normal.Attacker.Modifiers.Add("test", DerivedStats.CritDamage, ModifierOp.Flat, 300);
        NoCrit().Resolve(normal).Damage.ShouldBe(70);

        var floor = WardenOnSlime(Effect(new DamageEffect { AlwaysCrit = true }));
        floor.Attacker.Modifiers.Add("test", DerivedStats.CritDamage, ModifierOp.Flat, -900);
        var result = new CombatResolver(Rules(), new ScriptedRandom(0.1)).Resolve(floor);
        Step(floor, BreakdownSteps.Crit).ShouldBe(0);
        result.Damage.ShouldBe(Db.Balance.Combat.MinDamage);   // a landed hit still deals the minimum
    }

    [Fact]
    public void Crit_damage_applies_to_a_skill_that_always_crits()
    {
        var ctx = WardenOnSlime(Effect(new DamageEffect { AlwaysCrit = true, Multiplier = "2" }));
        ctx.Attacker.Modifiers.Add("test", DerivedStats.CritDamage, ModifierOp.Flat, 50);

        new CombatResolver(Rules(), new ScriptedRandom(0.1)).Resolve(ctx).Damage.ShouldBe(280);   // 70 × 2 × (1.5 + 0.5)
    }

    // ---- damage_dealt, damage_taken ----

    [Theory]
    [InlineData(20, 0, 84)]       // +20% dealt
    [InlineData(0, 12, 78)]       // +12% taken: 78.4
    [InlineData(20, 12, 94)]      // both multiply: 70 × 1.2 × 1.12 = 94.08
    [InlineData(-50, 0, 35)]
    [InlineData(0, -30, 49)]
    [InlineData(100, 100, 280)]
    public void Damage_dealt_and_damage_taken_scale_an_auto_attack(double dealt, double taken, int expected)
    {
        var ctx = WardenOnSlime();
        if (dealt != 0) ctx.Attacker.Modifiers.Add("test", DerivedStats.DamageDealt, ModifierOp.Flat, dealt);
        if (taken != 0) ctx.Defender.Modifiers.Add("test", DerivedStats.DamageTaken, ModifierOp.Flat, taken);

        NoCrit().Resolve(ctx).Damage.ShouldBe(expected);

        if (dealt != 0) Step(ctx, BreakdownSteps.DamageDealt).ShouldBe((100 + dealt) / 100, 1e-12);
        if (taken != 0) Step(ctx, BreakdownSteps.DamageTaken).ShouldBe((100 + taken) / 100, 1e-12);
    }

    [Theory]
    [InlineData(-100)]
    [InlineData(-250)]
    public void Damage_taken_of_minus_100_or_less_is_a_multiplier_of_zero_not_a_heal(double taken)
    {
        var ctx = WardenOnSlime();
        ctx.Defender.Modifiers.Add("test", DerivedStats.DamageTaken, ModifierOp.Flat, taken);

        var result = NoCrit().Resolve(ctx);

        Step(ctx, BreakdownSteps.DamageTaken).ShouldBe(0);
        Step(ctx, BreakdownSteps.Raw).ShouldBe(0);
        result.Damage.ShouldBe(Db.Balance.Combat.MinDamage);   // balance.yaml: a landed hit always deals min_damage
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Damage_dealt_and_damage_taken_scale_skills_and_status_ticks_too(bool tick)
    {
        var ctx = WardenOnSlime(Effect(new DamageEffect { Multiplier = "2" }));
        ctx.AlwaysHits = tick;
        ctx.Attacker.Modifiers.Add("test", DerivedStats.DamageDealt, ModifierOp.Flat, 20);
        ctx.Defender.Modifiers.Add("test", DerivedStats.DamageTaken, ModifierOp.Flat, 50);

        var rng = tick ? new ScriptedRandom() : new ScriptedRandom(0.1, 0.99);
        new CombatResolver(Rules(), rng).Resolve(ctx).Damage.ShouldBe(252);   // 70 × 2 × 1.2 × 1.5
    }

    [Fact]
    public void They_apply_to_true_damage_as_well()
    {
        var ctx = OnArmour(40, 0, Effect(new DamageEffect { TrueDamage = true }));
        ctx.Defender.Modifiers.Add("test", DerivedStats.DamageTaken, ModifierOp.Flat, 100);

        NoCrit().Resolve(ctx).Damage.ShouldBe(Plain(0, 0) * 2);
    }

    [Fact]
    public void Untouched_bonus_stats_are_zero_change_nothing_and_record_no_step()
    {
        var ctx = WardenOnSlime();
        foreach (var stat in DerivedStats.Bonuses)
        {
            ctx.Attacker.Get(stat).ShouldBe(0, stat);
            ctx.Defender.Get(stat).ShouldBe(0, stat);
        }

        NoCrit().Resolve(ctx).Damage.ShouldBe(70);   // the golden value

        ctx.Breakdown!.TryGet(BreakdownSteps.DamageDealt, out _).ShouldBeFalse();
        ctx.Breakdown.TryGet(BreakdownSteps.DamageTaken, out _).ShouldBeFalse();
    }

    // ---- situation variables ----

    [Theory]
    [InlineData("hp_percent / 50", 140)]                                              // defaults: full HP
    [InlineData("t_hp_percent / 50", 140)]
    [InlineData("1 + distance", 70)]                                                  // default: 0 cells
    [InlineData("1 + carried_weight", 70)]                                            // default: nothing carried
    public void Situation_variables_have_neutral_defaults(string multiplier, int expected) =>
        NoCrit().Resolve(WardenOnSlime(Effect(new DamageEffect { Multiplier = multiplier }))).Damage.ShouldBe(expected);

    [Theory]
    [InlineData("hp_percent / 50", 35)]                    // the attacker at 25%
    [InlineData("3 - hp_percent / 50", 175)]               // stronger when hurt: 3 − 0.5
    [InlineData("t_hp_percent / 20", 140)]                 // the defender at 40%
    [InlineData("distance", 210)]                          // 3 cells
    [InlineData("1 + distance * 0.5", 175)]
    [InlineData("carried_weight / 100", 175)]              // carrying 250
    [InlineData("1 + carried_weight / 1000", 87)]          // 1.25 → 87.5
    public void A_multiplier_reads_the_situation_of_the_attack(string multiplier, int expected)
    {
        var ctx = WardenOnSlime(Effect(new DamageEffect { Multiplier = multiplier }));
        ctx.AttackerHpPercent = 25;
        ctx.DefenderHpPercent = 40;
        ctx.Distance = 3;
        ctx.CarriedWeight = 250;

        NoCrit().Resolve(ctx).Damage.ShouldBe(expected);
    }

    [Theory]
    [InlineData(100, 70)]
    [InlineData(20, 70)]        // at the threshold: not below it
    [InlineData(19.99, 140)]
    [InlineData(0.5, 140)]
    public void An_execute_is_a_multiplier_expression_of_t_hp_percent(double targetHpPercent, int expected)
    {
        // "Double damage below 20% HP" without an if: ceil(20 − hp%) is at least 1 exactly when hp% is below 20.
        var ctx = WardenOnSlime(Effect(new DamageEffect { Multiplier = "1 + clamp(ceil(20 - t_hp_percent), 0, 1)" }));
        ctx.DefenderHpPercent = targetHpPercent;

        NoCrit().Resolve(ctx).Damage.ShouldBe(expected);
    }

    [Fact]
    public void The_formulas_of_an_auto_attack_see_the_situation_too()
    {
        // No effect: an auto-attack. The crit multiplier of balance.yaml is a formula and may read the situation.
        var ctx = WardenOnSlime();
        ctx.Distance = 2;
        ctx.CarriedWeight = 50;
        ctx.AttackerHpPercent = 50;
        ctx.DefenderHpPercent = 10;
        var rules = Rules(critMultiplier: "1 + distance + carried_weight / 100 + hp_percent / 100 + t_hp_percent / 100");

        var crit = new CombatResolver(rules, new ScriptedRandom(0.1, 0.0)).Resolve(ctx);

        Step(ctx, BreakdownSteps.Crit).ShouldBe(1 + 2 + 0.5 + 0.5 + 0.1, 1e-12);
        crit.Damage.ShouldBe(287);   // 70 × 4.1
    }

    [Fact]
    public void A_compiled_damage_effect_carries_its_options()
    {
        var plain = Effect(new DamageEffect());
        plain.AlwaysCrit.ShouldBeFalse();
        plain.TrueDamage.ShouldBeFalse();
        plain.IgnoreDef.Evaluate(new Game.Shared.Formulas.FormulaContext()).ShouldBe(0);

        var all = Effect(new DamageEffect { AlwaysCrit = true, TrueDamage = true, IgnoreDef = "0.3" });
        all.AlwaysCrit.ShouldBeTrue();
        all.TrueDamage.ShouldBeTrue();
        all.IgnoreDef.Evaluate(new Game.Shared.Formulas.FormulaContext()).ShouldBe(0.3);
    }

    // ---- a fixed amount and the trigger variables (T-1006) ----

    [Theory]
    [InlineData("25", 0, 25)]
    [InlineData("10 + level * 5", 0, 15)]
    [InlineData("event_amount * 0.15", 200, 30)]       // "15% of the hit echoes"
    [InlineData("event_amount * 0.15", 199, 29)]       // floored
    [InlineData("event_sp_cost", 0, 12)]
    [InlineData("0", 0, 0)]
    [InlineData("level - 5", 0, 0)]                    // below 0: nothing
    [InlineData("5000000", 0, 999999)]                 // never above combat.max_damage
    public void A_fixed_amount_is_dealt_as_it_is_without_a_roll_the_damage_formula_or_any_multiplier(string amount, double eventAmount, int expected)
    {
        var random = new ScriptedRandom();   // exhausted: any roll would throw
        // Against heavy armour, an element the target is immune to in the formula's path, and bonus stats on both sides: none of it applies.
        var ctx = OnArmour(900, 900, Effect(new DamageEffect { Amount = amount }));
        ctx.Attacker.Modifiers.Add("test", DerivedStats.DamageDealt, ModifierOp.Flat, 50);
        ctx.Defender.Modifiers.Add("test", DerivedStats.DamageTaken, ModifierOp.Flat, -90);
        ctx.EventAmount = eventAmount;
        ctx.EventSpCost = 12;

        var result = new CombatResolver(Rules(), random).Resolve(ctx);

        result.Hit.ShouldBeTrue();
        result.Crit.ShouldBeFalse();
        result.Multiplier.ShouldBe(1);
        result.Damage.ShouldBe(expected);
        Step(ctx, BreakdownSteps.Final).ShouldBe(expected);
    }

    [Fact]
    public void The_formulas_of_a_hit_see_the_trigger_variables_and_they_are_0_outside_a_trigger()
    {
        var effect = Effect(new DamageEffect { Multiplier = "1 + event_amount / 100 + event_sp_cost / 10" });
        var plain = WardenOnSlime(effect);
        var triggered = WardenOnSlime(effect);
        triggered.EventAmount = 100;
        triggered.EventSpCost = 10;

        NoCrit().Resolve(plain).Damage.ShouldBe(70);          // the golden hit, untouched
        NoCrit().Resolve(triggered).Damage.ShouldBe(210);     // 70 × (1 + 1 + 1)
    }

    [Fact]
    public void A_compiled_damage_effect_carries_its_amount()
    {
        Effect(new DamageEffect()).Amount.ShouldBeNull();
        Effect(new DamageEffect { Amount = "7" }).Amount!.Evaluate(new Game.Shared.Formulas.FormulaContext()).ShouldBe(7);
    }

    // ---- a chain's falloff (T-1008): AttackContext.Scale ----

    [Theory]
    [InlineData(1, 70, false)]      // the golden value: a scale of 1 changes nothing and records nothing
    [InlineData(0.5, 35, true)]
    [InlineData(0.8, 56, true)]
    [InlineData(2, 140, true)]
    public void Scale_multiplies_the_damage_of_a_hit_and_is_recorded_only_when_it_is_not_one(double scale, int damage, bool recorded)
    {
        var ctx = WardenOnSlime();
        ctx.Scale = scale;

        NoCrit().Resolve(ctx).Damage.ShouldBe(damage);

        ctx.Breakdown!.TryGet(BreakdownSteps.ChainFalloff, out var step).ShouldBe(recorded);
        if (recorded) step.ShouldBe(scale);
    }

    [Theory]
    [InlineData(1, 100)]
    [InlineData(0.8, 80)]
    [InlineData(0.512, 51)]         // floored
    [InlineData(0, 0)]
    [InlineData(-3, 0)]             // never below nothing: a scale cannot turn damage into healing
    [InlineData(double.NaN, 0)]
    public void Scale_multiplies_a_fixed_amount_too(double scale, int damage)
    {
        var ctx = WardenOnSlime(Effect(new DamageEffect { Amount = "100" }));
        ctx.Scale = scale;

        NoCrit().Resolve(ctx).Damage.ShouldBe(damage);
    }
}
