using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Protocol;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;

namespace Game.Tests.Server;

/// <summary>
/// T-1001 on the server: skills, statuses and auto-attacks through the effect runner's host with the <c>damage</c> options, the bonus stats and the
/// situation variables, all as test content (no sample skill uses them). The caster's MATK is fixed at 100 and the plain bolt deals 100 to a target
/// without MDEF, so every expected number is a multiple of what the option or stat says.
/// </summary>
public class CombatStatTests
{
    private const string Exposed = "status.o_exposed";
    private const string Blessed = "status.o_blessed";
    private const string Bleed = "status.o_bleed";
    private const int Bolt = 100;

    private static readonly MonsterDef Dummy = TestCombat.Monster("monster.dummy", maxHp: 1000, aspd: 0.001);

    private static MonsterDef With(MonsterDef def, string id, params (string Stat, double Value)[] stats)
    {
        var all = new Dictionary<string, double>(def.Stats);
        foreach (var (stat, value) in stats) all[stat] = value;
        return def with { Id = id, Name = id, Stats = all };
    }

    private static readonly MonsterDef Warded = With(Dummy, "monster.o_warded", (DerivedStats.Mdef, 50));
    private static readonly MonsterDef HalfWarded = With(Dummy, "monster.o_half_warded", (DerivedStats.Mdef, 25));
    private static readonly MonsterDef WaterWarded = With(Dummy, "monster.o_water", (DerivedStats.Mdef, 50)) with { Element = Elements.Water };
    private static readonly MonsterDef Soft = With(Dummy, "monster.o_soft", (DerivedStats.DamageTaken, 20));
    private static readonly MonsterDef LongArm = With(Dummy, "monster.o_long_arm", (DerivedStats.SkillRange, 2), (DerivedStats.Matk, 100));

    private static SkillDef Skill(string id, int range, bool friendly, params EffectDef[] effects) =>
        new() { Id = id, Name = id, MaxLevel = 5, Target = new SkillTargetDef { Range = range, Friendly = friendly }, Effects = effects };

    private static DamageEffect Magic(string multiplier = "1") => new() { Magic = true, Multiplier = multiplier };

    private static readonly SkillDef[] Skills =
    [
        Skill("skill.o_bolt", 5, false, Magic()),
        Skill("skill.o_execute", 5, false, Magic("1 + clamp(ceil(20 - t_hp_percent), 0, 1)")),
        Skill("skill.o_far", 5, false, Magic("distance")),
        Skill("skill.o_heavy", 5, false, Magic("1 + carried_weight / 100")),
        Skill("skill.o_rage", 5, false, Magic("3 - hp_percent / 50")),
        Skill("skill.o_pierce", 5, false, Magic() with { IgnoreDef = "level * 0.25" }),
        Skill("skill.o_true", 5, false, Magic() with { TrueDamage = true, Element = Elements.Fire }),
        Skill("skill.o_fire", 5, false, Magic() with { Element = Elements.Fire }),
        Skill("skill.o_crit", 5, false, Magic() with { AlwaysCrit = true }),
        Skill("skill.o_expose", 5, false, TestEffects.Apply(Exposed)),
        Skill("skill.o_bleed", 5, false, TestEffects.Apply(Bleed, "3000")),
        Skill("skill.o_heal", 5, true, new HealEffect { Amount = "30" }),
        Skill("skill.o_rescue", 5, true, new HealEffect { Amount = "40 * (1 + 0.25 * clamp(ceil(40 - t_hp_percent), 0, 1))" }),
        Skill("skill.o_bless", 0, true, TestEffects.Apply(Blessed)),
        Skill("skill.o_touch", 1, false, Magic()),
    ];

    private static readonly StatusDef[] Statuses =
    [
        new()
        {
            Id = Exposed, Name = "E", Debuff = true, Tags = ["debuff"],
            OnApply = [new ModifyStatEffect { Modifier = new ModifierDef { Stat = DerivedStats.DamageTaken, Op = ModifierOp.Flat, Value = "20" } }],
        },
        new()
        {
            Id = Blessed, Name = "B", Tags = ["buff"],
            OnApply =
            [
                new ModifyStatEffect { Modifier = new ModifierDef { Stat = DerivedStats.HealTaken, Op = ModifierOp.Flat, Value = "level * 50" } },
                new ModifyStatEffect { Modifier = new ModifierDef { Stat = DerivedStats.DamageDealt, Op = ModifierOp.Flat, Value = "10" } },
            ],
        },
        // The tick reads the bearer's HP: 1% of the applier's hit per percent of HP the bearer is missing.
        new() { Id = Bleed, Name = "L", Debuff = true, Tags = ["debuff"], TickIntervalMs = 1000, OnTick = [Magic("(100 - t_hp_percent) / 100")] },
    ];

    private static readonly Lazy<EffectLibrary> Library = new(() =>
    {
        var sample = TestGrids.SampleContent;
        return new EffectLibrary(sample.Skills.All.Concat(Skills), sample.Items.All, sample.Statuses.All.Concat(Statuses));
    });

    private static readonly MonsterDef[] Monsters = [Dummy, TestEffects.Minion, Warded, HalfWarded, WaterWarded, Soft, LongArm];

    private static CombatRig Rig(BalanceDef? balance = null, ulong seed = 1) =>
        new(TestCombat.Open(16, 8), Monsters, balance: balance, effects: Library.Value, seed: seed);

    private static StatSheet Caster()
    {
        var sheet = TestCombat.PlayerSheet(maxHp: 500, hpRegen: 0, spRegen: 0, maxSp: 100);
        sheet.Modifiers.Add("test", DerivedStats.Matk, ModifierOp.Override, Bolt);
        sheet.Modifiers.Add("test", DerivedStats.Atk, ModifierOp.Override, Bolt);
        return sheet;
    }

    private static (CombatRig Rig, EntityId Player, EntityId Monster) Duo(MonsterDef? monster = null, int distance = 1, BalanceDef? balance = null)
    {
        var rig = Rig(balance);
        var player = rig.AddPlayer(new GridCell(2, 2), Caster());
        var target = rig.AddMonster(monster ?? Dummy, new GridCell(2 + distance, 2));
        rig.Ticks();
        return (rig, player, target);
    }

    /// <summary>Publishes a request and runs two ticks (dispatched at the end of the first, resolved by combat in the second); the damage it dealt.</summary>
    private static DamageDealt Cast(CombatRig rig, EntityId caster, string skill, EntityId target, int level = 1)
    {
        var before = rig.Of<DamageDealt>().Count;
        rig.Instance.Events.Publish(new SkillRequested(caster, skill, level, target, null, rig.Now));
        rig.Ticks(2);
        rig.Of<SkillRefused>().ShouldBeEmpty();
        return rig.Of<DamageDealt>().Skip(before).First(d => d.Source == caster);
    }

    private static HpRestored Heal(CombatRig rig, EntityId caster, string skill, EntityId target, int level = 1)
    {
        var before = rig.Of<HpRestored>().Count;
        rig.Instance.Events.Publish(new SkillRequested(caster, skill, level, target, null, rig.Now));
        rig.Ticks(2);
        rig.Of<SkillRefused>().ShouldBeEmpty();
        return rig.Of<HpRestored>().Skip(before).Single();
    }

    [Fact]
    public void The_plain_bolt_of_these_tests_deals_exactly_100()
    {
        var (rig, player, monster) = Duo();
        var hit = Cast(rig, player, "skill.o_bolt", monster);
        hit.Amount.ShouldBe(Bolt);
        hit.Result.ShouldBe(HitResults.Hit);
    }

    // ---- situation variables through the runner ----

    [Fact]
    public void An_execute_skill_doubles_below_20_percent_of_the_targets_hp()
    {
        var (rig, player, monster) = Duo();
        var vitals = rig.Get(monster).Vitals!;

        Cast(rig, player, "skill.o_execute", monster).Amount.ShouldBe(Bolt);       // at full HP
        vitals.Hp = 200;                                                           // exactly 20%: not below
        Cast(rig, player, "skill.o_execute", monster).Amount.ShouldBe(Bolt);
        vitals.Hp.ShouldBe(100);                                                   // now 10%
        Cast(rig, player, "skill.o_execute", monster).Amount.ShouldBe(2 * Bolt);
        rig.Get(monster).Dead.ShouldBeTrue();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public void Distance_is_the_cells_between_caster_and_target(int cells)
    {
        var (rig, player, monster) = Duo(distance: cells);
        Cast(rig, player, "skill.o_far", monster).Amount.ShouldBe(cells * Bolt);
    }

    [Fact]
    public void Distance_is_chebyshev_a_diagonal_counts_once()
    {
        var rig = Rig();
        var player = rig.AddPlayer(new GridCell(2, 2), Caster());
        var monster = rig.AddMonster(Dummy, new GridCell(5, 4));
        rig.Ticks();
        Cast(rig, player, "skill.o_far", monster).Amount.ShouldBe(3 * Bolt);
    }

    [Fact]
    public void Carried_weight_scales_a_skill()
    {
        var (rig, player, monster) = Duo();
        Cast(rig, player, "skill.o_heavy", monster).Amount.ShouldBe(Bolt);        // carrying nothing
        rig.Get(player).CarriedWeight = 150;                                       // what the inventory would set
        Cast(rig, player, "skill.o_heavy", monster).Amount.ShouldBe(250);
    }

    [Fact]
    public void Hp_percent_is_the_casters_own_hp()
    {
        var (rig, player, monster) = Duo();
        Cast(rig, player, "skill.o_rage", monster).Amount.ShouldBe(Bolt);         // 3 − 100 / 50
        rig.Get(player).Vitals!.Hp = 125;                                          // 25% of 500
        Cast(rig, player, "skill.o_rage", monster).Amount.ShouldBe(250);          // 3 − 25 / 50
    }

    [Fact]
    public void A_status_tick_reads_its_bearers_hp_percent()
    {
        var (rig, player, monster) = Duo();
        rig.Get(monster).Vitals!.Hp = 500;   // half: the tick is worth 50% of the bolt
        rig.Instance.Events.Publish(new SkillRequested(player, "skill.o_bleed", 1, monster, null, rig.Now));
        rig.TickUntil(() => rig.Of<DamageDealt>().Count > 0, 30, "the first bleed tick");

        var tick = rig.Of<DamageDealt>().Single();
        tick.Result.ShouldBe(HitResults.Status);
        tick.Amount.ShouldBe(50);
    }

    // ---- damage options through the runner ----

    [Theory]
    [InlineData(2)]   // level × 0.25 = half of the MDEF
    [InlineData(4)]   // all of it
    public void Ignore_def_pierces_like_a_plain_hit_on_less_defence(int level)
    {
        var (rig, player, warded) = Duo(Warded);
        var plain = Cast(rig, player, "skill.o_bolt", warded).Amount;
        var pierced = Cast(rig, player, "skill.o_pierce", warded, level).Amount;

        var (other, caster, softer) = Duo(level == 2 ? HalfWarded : Dummy);
        pierced.ShouldBe(Cast(other, caster, "skill.o_bolt", softer).Amount);
        pierced.ShouldBeGreaterThan(plain);
    }

    [Fact]
    public void True_damage_ignores_defence_and_element()
    {
        var (rig, player, monster) = Duo(WaterWarded);
        var fire = Cast(rig, player, "skill.o_fire", monster).Amount;     // resisted by water and reduced by MDEF
        var pure = Cast(rig, player, "skill.o_true", monster).Amount;

        pure.ShouldBe(Bolt);
        fire.ShouldBeLessThan(Bolt / 2);
    }

    [Fact]
    public void Always_crit_is_announced_as_a_crit_with_the_crit_multiplier()
    {
        var (rig, player, monster) = Duo();
        var crit = Cast(rig, player, "skill.o_crit", monster);

        crit.Result.ShouldBe(HitResults.Crit);
        crit.Amount.ShouldBe(150);   // the sample crit_multiplier, 1.5

        rig.Get(player).Stats!.Modifiers.Add("test", DerivedStats.CritDamage, ModifierOp.Flat, 50);
        Cast(rig, player, "skill.o_crit", monster).Amount.ShouldBe(200);
    }

    // ---- damage_dealt, damage_taken ----

    [Fact]
    public void A_debuff_makes_its_bearer_take_more_from_everyone_until_it_ends()
    {
        var (rig, player, monster) = Duo();
        var ally = rig.AddPlayer(new GridCell(2, 3), Caster());
        rig.Ticks();

        rig.Instance.Events.Publish(new SkillRequested(player, "skill.o_expose", 1, monster, null, rig.Now));
        rig.Ticks(2);
        rig.Get(monster).Stats!.Get(DerivedStats.DamageTaken).ShouldBe(20);
        Cast(rig, player, "skill.o_bolt", monster).Amount.ShouldBe(120);
        Cast(rig, ally, "skill.o_bolt", monster).Amount.ShouldBe(120);            // the party's damage too

        rig.TickUntil(() => rig.Of<StatusExpired>().Any(e => e.StatusId == Exposed), 100, "the debuff to run out");
        rig.Get(monster).Stats!.Get(DerivedStats.DamageTaken).ShouldBe(0);
        Cast(rig, player, "skill.o_bolt", monster).Amount.ShouldBe(Bolt);
    }

    [Fact]
    public void A_buff_raises_the_damage_its_bearer_deals_and_stacks_with_the_targets_damage_taken()
    {
        var (rig, player, monster) = Duo(Soft);                                    // the monster's own damage_taken 20, from its stat block
        Cast(rig, player, "skill.o_bolt", monster).Amount.ShouldBe(120);

        rig.Instance.Events.Publish(new SkillRequested(player, "skill.o_bless", 1, null, null, rig.Now));
        rig.Ticks(2);
        rig.Get(player).Stats!.Get(DerivedStats.DamageDealt).ShouldBe(10);
        Cast(rig, player, "skill.o_bolt", monster).Amount.ShouldBe(132);          // 100 × 1.1 × 1.2
    }

    private static BalanceDef EveryHitCrits(string critMultiplier)
    {
        var balance = TestCombat.Balance();
        return balance with { Combat = balance.Combat with { MinCritChance = 1, MaxCritChance = 1, CritMultiplier = critMultiplier } };
    }

    /// <summary>The first auto-attack of the player that lands, with whatever <paramref name="setup"/> changes first.</summary>
    private static DamageDealt AutoAttack(BalanceDef? balance = null, MonsterDef? monster = null, Action<Entity, Entity>? setup = null)
    {
        var (rig, player, target) = Duo(monster, balance: balance);
        setup?.Invoke(rig.Get(player), rig.Get(target));
        rig.Send(new AttackTarget(player, target));
        rig.TickUntil(() => rig.Of<DamageDealt>().Any(d => d.Result != HitResults.Miss), 200, "an auto-attack that lands");
        return rig.Of<DamageDealt>().First(d => d.Result != HitResults.Miss);
    }

    [Fact]
    public void Auto_attacks_use_damage_dealt_damage_taken_and_crit_damage()
    {
        // Every landed hit crits with a multiplier of 1, so the numbers below are the stats alone.
        var plain = AutoAttack(EveryHitCrits("1"));
        plain.Result.ShouldBe(HitResults.Crit);
        var normal = plain.Amount;
        normal.ShouldBeGreaterThan(1);

        AutoAttack(EveryHitCrits("1"), setup: (p, _) => p.Stats!.Modifiers.Add("t", DerivedStats.DamageDealt, ModifierOp.Flat, 100)).Amount.ShouldBe(normal * 2);
        AutoAttack(EveryHitCrits("1"), Soft).Amount.ShouldBe((int)Math.Floor(normal * 1.2 + 1e-9));
        AutoAttack(EveryHitCrits("1"), setup: (p, _) => p.Stats!.Modifiers.Add("t", DerivedStats.CritDamage, ModifierOp.Flat, 200)).Amount.ShouldBe(normal * 3);
        AutoAttack(EveryHitCrits("1"), setup: (_, m) => m.Stats!.Modifiers.Add("t", DerivedStats.DamageTaken, ModifierOp.Flat, -50)).Amount
            .ShouldBe((int)Math.Floor(normal * 0.5 + 1e-9));
    }

    [Fact]
    public void Auto_attacks_fill_the_situation_variables()
    {
        var normal = AutoAttack(EveryHitCrits("1")).Amount;

        AutoAttack(EveryHitCrits("1 + distance")).Amount.ShouldBe(normal * 2);                                               // adjacent: 1 cell
        AutoAttack(EveryHitCrits("1 + carried_weight / 100"), setup: (p, _) => p.CarriedWeight = 200).Amount.ShouldBe(normal * 3);
        AutoAttack(EveryHitCrits("hp_percent / 25"), setup: (p, _) => p.Vitals!.Hp = 250).Amount.ShouldBe(normal * 2);       // the attacker at 50%
        AutoAttack(EveryHitCrits("t_hp_percent / 10"), setup: (_, m) => m.Vitals!.Hp = 500).Amount.ShouldBe(normal * 5);     // the target at 50%
    }

    // ---- heal_power, heal_taken ----

    [Fact]
    public void Heal_power_and_heal_taken_scale_a_heal_before_it_is_floored()
    {
        var (rig, healer, _) = Duo();
        var patient = rig.AddPlayer(new GridCell(4, 2), Caster());
        rig.Ticks();
        var vitals = rig.Get(patient).Vitals!;
        vitals.Hp = 100;

        Heal(rig, healer, "skill.o_heal", patient).Amount.ShouldBe(30);

        rig.Get(healer).Stats!.Modifiers.Add("test", DerivedStats.HealPower, ModifierOp.Flat, 25);
        Heal(rig, healer, "skill.o_heal", patient).Amount.ShouldBe(37);           // 37.5

        rig.Get(patient).Stats!.Modifiers.Add("test", DerivedStats.HealTaken, ModifierOp.Flat, 100);
        Heal(rig, healer, "skill.o_heal", patient).Amount.ShouldBe(75);           // 30 × 1.25 × 2

        rig.Get(patient).Stats!.Modifiers.Add("test", DerivedStats.HealTaken, ModifierOp.Flat, -300);
        Heal(rig, healer, "skill.o_heal", patient).Amount.ShouldBe(0);            // never below 0: a heal does not hurt
        vitals.Hp.ShouldBe(100 + 30 + 37 + 75);
    }

    [Fact]
    public void A_status_can_raise_heal_taken_per_skill_level()
    {
        var (rig, healer, _) = Duo();
        rig.Get(healer).Vitals!.Hp = 100;
        rig.Instance.Events.Publish(new SkillRequested(healer, "skill.o_bless", 2, null, null, rig.Now));
        rig.Ticks(2);

        rig.Get(healer).Stats!.Get(DerivedStats.HealTaken).ShouldBe(100);
        rig.Instance.Events.Publish(new SkillRequested(healer, "skill.o_heal", 1, healer, null, rig.Now));
        rig.Ticks(2);
        rig.Of<HpRestored>().Single().Amount.ShouldBe(60);
    }

    [Theory]
    [InlineData(300, 40)]     // 60% of 500
    [InlineData(200, 40)]     // exactly 40%: not below
    [InlineData(199, 50)]     // below 40%: +25%
    public void A_heal_can_be_stronger_on_a_target_low_on_hp(int hp, int expected)
    {
        var (rig, healer, _) = Duo();
        var patient = rig.AddPlayer(new GridCell(4, 2), Caster());
        rig.Ticks();
        rig.Get(patient).Vitals!.Hp = hp;

        Heal(rig, healer, "skill.o_rescue", patient).Amount.ShouldBe(expected);
    }

    // ---- skill_range ----

    private static void Learn(CombatRig rig, EntityId player)
    {
        rig.Progressions.TryGet(player, out var state).ShouldBeTrue();
        foreach (var skill in Skills) state.Skills[skill.Id] = 5;
    }

    [Theory]
    [InlineData(0, 5)]      // walks until 5 cells away
    [InlineData(2, 7)]      // already in range: casts from where it stands
    [InlineData(-3, 2)]     // a shorter reach: walks closer
    public void A_player_walks_into_the_skills_range_with_its_skill_range_added(int bonus, int castFrom)
    {
        var (rig, player, monster) = Duo(distance: 7);
        Learn(rig, player);
        if (bonus != 0) rig.Get(player).Stats!.Modifiers.Add("test", DerivedStats.SkillRange, ModifierOp.Flat, bonus);

        rig.Send(new UseSkill(player, "skill.o_bolt", 0, monster, null));
        rig.TickUntil(() => rig.Of<SkillUsed>().Count > 0, 200, "the bolt");

        rig.Of<SkillRefused>().ShouldBeEmpty();
        GridDistance.Chebyshev(rig.Get(player).Cell, rig.Get(monster).Cell).ShouldBe(castFrom);
    }

    [Theory]
    [InlineData(0, 6, SkillReasons.OutOfRange)]
    [InlineData(1, 6, null)]
    [InlineData(2, 7, null)]
    [InlineData(2, 8, SkillReasons.OutOfRange)]
    [InlineData(-10, 2, SkillReasons.OutOfRange)]   // never below range 1
    [InlineData(-10, 1, null)]
    public void A_skill_is_checked_against_the_extended_range_when_it_resolves(int bonus, int distance, string? refusal)
    {
        var (rig, player, monster) = Duo(distance: distance);
        if (bonus != 0) rig.Get(player).Stats!.Modifiers.Add("test", DerivedStats.SkillRange, ModifierOp.Flat, bonus);

        rig.Instance.Events.Publish(new SkillRequested(player, "skill.o_bolt", 1, monster, null, rig.Now));
        rig.Ticks(2);

        rig.Of<SkillRefused>().Select(r => r.Reason).SingleOrDefault().ShouldBe(refusal);
        rig.Of<SkillUsed>().Count.ShouldBe(refusal is null ? 1 : 0);
    }

    [Fact]
    public void A_melee_skill_reaches_further_and_then_needs_line_of_sight()
    {
        var (rig, player, monster) = Duo(distance: 3);
        rig.Get(player).Stats!.Modifiers.Add("test", DerivedStats.SkillRange, ModifierOp.Flat, 2);

        Cast(rig, player, "skill.o_touch", monster).Amount.ShouldBe(Bolt);
    }

    [Fact]
    public void A_monsters_skill_range_comes_from_its_stat_block()
    {
        var rig = Rig();
        var player = rig.AddPlayer(new GridCell(2, 2), Caster());
        var near = rig.AddMonster(Dummy, new GridCell(9, 2));       // 7 cells: out of the bolt's 5
        var far = rig.AddMonster(LongArm, new GridCell(9, 3));      // 7 cells, skill_range 2
        rig.Ticks();

        rig.Instance.Events.Publish(new SkillRequested(near, "skill.o_bolt", 1, player, null, rig.Now));
        rig.Instance.Events.Publish(new SkillRequested(far, "skill.o_bolt", 1, player, null, rig.Now));
        rig.Ticks(2);

        rig.Of<SkillRefused>().Single().Caster.ShouldBe(near);
        rig.Of<SkillUsed>().Single().Caster.ShouldBe(far);
    }

    // ---- carried_weight comes from the inventory ----

    [Fact]
    public void The_inventory_keeps_the_entitys_carried_weight()
    {
        var rig = new InventoryRig();
        var player = rig.AddPlayer(new GridCell(2, 2), TestCombat.PlayerSheet());
        rig.Ticks();
        rig.Get(player).CarriedWeight.ShouldBe(0);

        rig.Give(player, "item.gel_glob", 7);
        rig.Ticks();

        rig.State(player).Weight.ShouldBeGreaterThan(0);
        rig.Get(player).CarriedWeight.ShouldBe(rig.State(player).Weight);
    }
}
