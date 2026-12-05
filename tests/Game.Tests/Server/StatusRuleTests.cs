using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.Monsters;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Protocol;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;

namespace Game.Tests.Server;

/// <summary>
/// T-1003 on the server: <c>breaks_on_damage</c>, the <c>interrupt</c> effect, <c>remove_status</c> with <c>debuff</c> and <c>max_count</c>,
/// <c>stacks_of</c> (<c>stacks</c> / <c>t_stacks</c>) and <c>leech_hp</c> / <c>leech_sp</c>, all as test content (no sample skill uses them).
/// As in <see cref="DamageIntakeTests"/> every caster has MATK 100 and every target MDEF 0, so the plain bolt deals exactly 100.
/// </summary>
public class StatusRuleTests
{
    private const string Sleep = "status.r_sleep";
    private const string Nightmare = "status.r_nightmare";
    private const string Burn = "status.r_burn";
    private const string Shield = "status.r_shield";
    private const string Immune = "status.r_immune";
    private const string BuffA = "status.r_buff_a";
    private const string BuffB = "status.r_buff_b";
    private const string Hex = "status.r_hex";
    private const string Curse = "status.r_curse";
    private const string Mark = "status.r_mark";
    private const string Fury = "status.r_fury";
    private const string Drain = "status.r_drain";
    private const string Beam = "status.r_beam";
    private const string SlowSkill = "skill.r_slow";
    private const int Bolt = 100;
    private const string OtherMap = "map.other";

    private static readonly MonsterDef Dummy = Caster(TestCombat.Monster("monster.r_dummy", maxHp: 1000, aspd: 0.001));

    private static readonly MonsterDef Channeler = Caster(TestCombat.Monster("monster.r_channeler", maxHp: 1000, aspd: 2, aggressive: true, aggroRange: 5)) with
    {
        Ai = new MonsterAiDef { Aggressive = true, AggroRange = 5, ChaseRange = 30, Skills = [new MonsterSkillDef { SkillId = SlowSkill, Chance = 1 }] },
    };

    private static MonsterDef Caster(MonsterDef def) =>
        def with { Stats = new Dictionary<string, double>(def.Stats) { [DerivedStats.Matk] = Bolt, [DerivedStats.Mdef] = 0 } };

    private static SkillDef Skill(string id, int range, bool friendly, params EffectDef[] effects) =>
        new() { Id = id, Name = id, MaxLevel = 20, Target = new SkillTargetDef { Range = range, Friendly = friendly }, Effects = effects };

    private static DamageEffect Magic(string multiplier = "1") => new() { Magic = true, Multiplier = multiplier };

    private static readonly SkillDef[] Skills =
    [
        Skill("skill.r_bolt", 8, false, Magic("level")),
        Skill("skill.r_sleep", 8, false, TestEffects.Apply(Sleep, "60000")),
        Skill("skill.r_lullaby", 8, false, Magic(), TestEffects.Apply(Sleep, "60000")),       // the hit first, then the sleep
        Skill("skill.r_rude", 8, false, TestEffects.Apply(Sleep, "60000"), Magic()),          // the sleep first: the hit wakes it
        Skill("skill.r_nightmare", 8, false, TestEffects.Apply(Nightmare, "3000")),
        Skill("skill.r_burn", 8, false, TestEffects.Apply(Burn, "3000")),
        Skill("skill.r_shield", 8, true, TestEffects.Apply(Shield, "60000")),
        Skill("skill.r_immune", 8, true, TestEffects.Apply(Immune, "60000")),
        Skill("skill.r_buff_a", 8, true, TestEffects.Apply(BuffA, "60000")),
        Skill("skill.r_buff_b", 8, true, TestEffects.Apply(BuffB, "60000")),
        Skill("skill.r_hex", 8, false, TestEffects.Apply(Hex, "60000")),
        Skill("skill.r_curse", 8, false, TestEffects.Apply(Curse, "60000")),
        Skill("skill.r_mark", 8, false, TestEffects.Apply(Mark, "60000")),
        Skill("skill.r_strip", 8, false, new RemoveStatusEffect { Debuff = false, MaxCount = 1 }),
        Skill("skill.r_purge", 8, true, new RemoveStatusEffect { Debuff = true }),
        Skill("skill.r_purge_two", 8, true, new RemoveStatusEffect { Debuff = true, MaxCount = 2 }),
        Skill("skill.r_unmagic", 8, true, new RemoveStatusEffect { Tags = ["magic"], Debuff = true }),
        Skill("skill.r_unmagic_one", 8, true, new RemoveStatusEffect { Tags = ["magic"], MaxCount = 1 }),
        Skill("skill.r_detonate", 8, false, Magic("1 + t_stacks") with { StacksOf = Mark }, new RemoveStatusEffect { StatusIds = [Mark] }),
        Skill("skill.r_fury", 0, true, TestEffects.Apply(Fury, "60000")),
        Skill("skill.r_rage", 8, false, Magic("1 + stacks") with { StacksOf = Fury }),
        Skill("skill.r_feast", 0, true, new HealEffect { Amount = "10 * stacks", StacksOf = Fury }, new RestoreSpEffect { Amount = "5 * t_stacks", StacksOf = Fury }),
        Skill("skill.r_leech", 8, false, Magic("level") with { LeechHp = "0.5", LeechSp = "0.25" }),
        Skill("skill.r_siphon", 8, false, Magic() with { LeechHp = "0.111 * level" }),
        Skill("skill.r_drain", 8, false, TestEffects.Apply(Drain, "3000")),
        Skill("skill.r_beam", 8, true, TestEffects.Apply(Beam, "3000")),
        Skill("skill.r_interrupt", 20, false, new InterruptEffect()),
        Skill("skill.r_away", 0, true, new TeleportEffect { MapId = OtherMap, X = 2, Y = 2 }),
        Skill(SlowSkill, 8, false, Magic()) with { CastTimeMs = "2000", SpCost = "10", CooldownMs = "3000" },
    ];

    private static readonly StatusDef[] Statuses =
    [
        new() { Id = Sleep, Name = "Z", Debuff = true, Tags = ["sleep"], BreaksOnDamage = true, PreventsMove = true },
        // Hurts when it lands and every second: its own damage never wakes its bearer.
        new() { Id = Nightmare, Name = "N", Debuff = true, BreaksOnDamage = true, OnApply = [Magic("0.2")], TickIntervalMs = 1000, OnTick = [Magic("0.1")] },
        new() { Id = Burn, Name = "B", Debuff = true, Tags = ["burn"], TickIntervalMs = 1000, OnTick = [Magic("0.4")] },
        new() { Id = Shield, Name = "S", Tags = ["buff"], Absorb = "150" },
        new() { Id = Immune, Name = "I", Tags = ["buff"], Immune = true },
        new() { Id = BuffA, Name = "A", Tags = ["buff", "magic"] },
        new() { Id = BuffB, Name = "B", Tags = ["buff"] },
        new() { Id = Hex, Name = "H", Debuff = true, Tags = ["magic"] },
        new() { Id = Curse, Name = "C", Debuff = true, Tags = ["curse"] },
        new() { Id = Mark, Name = "M", Debuff = true, MaxStacks = 5 },
        new() { Id = Fury, Name = "F", MaxStacks = 3 },
        // A drain tether: 40 a second, half of it to the applier's HP and a tenth to its SP.
        new() { Id = Drain, Name = "D", Debuff = true, TickIntervalMs = 1000, OnTick = [Magic("0.4") with { LeechHp = "0.5", LeechSp = "0.1" }] },
        // A healing beam: the bearer is the one healed.
        new() { Id = Beam, Name = "E", TickIntervalMs = 1000, OnTick = [new HealEffect { Amount = "20" }, new RestoreSpEffect { Amount = "5" }] },
    ];

    private static readonly Lazy<EffectLibrary> Library = new(() =>
    {
        var sample = TestGrids.SampleContent;
        return new EffectLibrary(sample.Skills.All.Concat(Skills), sample.Items.All, sample.Statuses.All.Concat(Statuses));
    });

    private static CombatRig Rig(bool ai = false, MapGrid[]? more = null) =>
        new(TestCombat.Open(20, 8), [Dummy, Channeler], ai: ai, effects: Library.Value, moreMaps: more);

    private static StatSheet Sheet(int maxHp = 500)
    {
        var sheet = TestCombat.PlayerSheet(maxHp: maxHp, hpRegen: 0, spRegen: 0, maxSp: 100);
        sheet.Modifiers.Add("test", DerivedStats.Matk, ModifierOp.Override, Bolt);
        sheet.Modifiers.Add("test", DerivedStats.Mdef, ModifierOp.Override, 0);
        return sheet;
    }

    /// <summary>A player at (2, 2), a bearer monster at (4, 2) and a second monster at (5, 2).</summary>
    private static (CombatRig Rig, EntityId Player, EntityId Bearer, EntityId Other) Trio(MapGrid[]? more = null)
    {
        var rig = Rig(more: more);
        var player = rig.AddPlayer(new GridCell(2, 2), Sheet());
        var bearer = rig.AddMonster(Dummy, new GridCell(4, 2));
        var other = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();
        return (rig, player, bearer, other);
    }

    /// <summary>Publishes a skill request and runs two ticks: dispatched at the end of the first, resolved by combat in the second. Returns the events of those ticks.</summary>
    private static List<Game.Server.Events.IGameEvent> Use(CombatRig rig, EntityId caster, string skill, EntityId target, int level = 1)
    {
        var before = rig.Events.Count;
        rig.Instance.Events.Publish(new SkillRequested(caster, skill, level, target, null, rig.Now));
        rig.Ticks(2);
        rig.Of<SkillRefused>().ShouldBeEmpty();
        return rig.Events.Skip(before).Select(e => e.Event).ToList();
    }

    private static bool Has(CombatRig rig, EntityId id, string status) => rig.Get(id).Statuses?.Find(status) is not null;

    private static string[] Ended(IEnumerable<Game.Server.Events.IGameEvent> events) => events.OfType<StatusRemoved>().Select(e => e.StatusId).ToArray();

    // ---- breaks_on_damage -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_sleep_ends_as_broken_when_its_bearer_loses_HP()
    {
        var (rig, player, bearer, _) = Trio();
        Use(rig, player, "skill.r_sleep", bearer);
        rig.Get(bearer).CannotMove.ShouldBeTrue();

        var events = Use(rig, player, "skill.r_bolt", bearer);

        events.OfType<StatusRemoved>().Single().ShouldBe(new StatusRemoved(bearer, Sleep, StatusEndReasons.Broken));
        Has(rig, bearer, Sleep).ShouldBeFalse();
        rig.Get(bearer).CannotMove.ShouldBeFalse();
        rig.Hp(bearer).ShouldBe(900);
    }

    [Fact]
    public void A_hit_that_comes_before_the_sleep_in_the_same_skill_does_not_break_it_and_one_after_it_does()
    {
        var (rig, player, bearer, other) = Trio();

        Use(rig, player, "skill.r_lullaby", bearer);

        Has(rig, bearer, Sleep).ShouldBeTrue();
        rig.Of<StatusRemoved>().ShouldBeEmpty();

        // The list order is the rule: an effect after the apply_status is damage like any other.
        var events = Use(rig, player, "skill.r_rude", other);

        events.OfType<StatusRemoved>().Single().ShouldBe(new StatusRemoved(other, Sleep, StatusEndReasons.Broken));
    }

    [Fact]
    public void The_damage_of_its_own_on_apply_and_on_tick_does_not_break_a_status()
    {
        var (rig, player, bearer, _) = Trio();

        Use(rig, player, "skill.r_nightmare", bearer);

        rig.Hp(bearer).ShouldBe(980);   // its on_apply hurt
        Has(rig, bearer, Nightmare).ShouldBeTrue();

        rig.TickUntil(() => rig.Of<StatusExpired>().Any(e => e.StatusId == Nightmare), 40);

        rig.Hp(bearer).ShouldBe(950);   // three ticks of 10
        rig.Of<StatusRemoved>().ShouldBeEmpty();
    }

    [Fact]
    public void Another_statuss_tick_breaks_it_and_leaves_the_other_statuses_alone()
    {
        var (rig, player, bearer, _) = Trio();
        Use(rig, player, "skill.r_burn", bearer);
        Use(rig, player, "skill.r_sleep", bearer);
        Has(rig, bearer, Sleep).ShouldBeTrue();

        rig.TickUntil(() => rig.Of<DamageDealt>().Any(d => d.Result == HitResults.Status), 12);

        rig.Of<StatusRemoved>().Single().ShouldBe(new StatusRemoved(bearer, Sleep, StatusEndReasons.Broken));
        Has(rig, bearer, Burn).ShouldBeTrue();
    }

    [Fact]
    public void Damage_a_shield_soaks_whole_does_not_break_it_and_what_gets_through_does()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.r_shield", bearer);   // a pool of 150
        Use(rig, player, "skill.r_sleep", bearer);

        var first = Use(rig, player, "skill.r_bolt", bearer);

        first.OfType<DamageDealt>().Single().Result.ShouldBe(HitResults.Absorbed);
        Has(rig, bearer, Sleep).ShouldBeTrue();

        var second = Use(rig, player, "skill.r_bolt", bearer);   // 50 soaked, 50 through

        second.OfType<DamageDealt>().Single().Amount.ShouldBe(50);
        Ended(second).ShouldBe([Shield, Sleep], ignoreOrder: true);
        second.OfType<StatusRemoved>().Single(e => e.StatusId == Sleep).Reason.ShouldBe(StatusEndReasons.Broken);
    }

    [Fact]
    public void A_hit_on_an_immune_bearer_does_not_break_it()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.r_immune", bearer);
        Use(rig, player, "skill.r_sleep", bearer);

        Use(rig, player, "skill.r_bolt", bearer).OfType<DamageDealt>().Single().Result.ShouldBe(HitResults.Immune);

        Has(rig, bearer, Sleep).ShouldBeTrue();
        rig.Of<StatusRemoved>().ShouldBeEmpty();
    }

    [Fact]
    public void A_bearer_that_dies_of_the_hit_loses_it_as_died_not_broken()
    {
        var (rig, player, bearer, _) = Trio();
        Use(rig, player, "skill.r_sleep", bearer);
        rig.Get(bearer).Vitals!.Hp = 50;

        var events = Use(rig, player, "skill.r_bolt", bearer);

        rig.Get(bearer).Dead.ShouldBeTrue();
        events.OfType<StatusRemoved>().Single().ShouldBe(new StatusRemoved(bearer, Sleep, StatusEndReasons.Died));
    }

    // ---- remove_status: debuff and max_count ----------------------------------------------------------------------------------------------

    [Fact]
    public void Strip_one_buff_takes_the_newest_buff_and_never_a_debuff()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.r_buff_a", bearer);
        Use(rig, other, "skill.r_buff_b", bearer);
        Use(rig, player, "skill.r_hex", bearer);   // the newest status of all, but a debuff

        Ended(Use(rig, player, "skill.r_strip", bearer)).ShouldBe([BuffB]);
        Ended(Use(rig, player, "skill.r_strip", bearer)).ShouldBe([BuffA]);
        Ended(Use(rig, player, "skill.r_strip", bearer)).ShouldBeEmpty();

        Has(rig, bearer, Hex).ShouldBeTrue();
        rig.Of<StatusRemoved>().ShouldAllBe(e => e.Reason == StatusEndReasons.Removed);
    }

    [Fact]
    public void Newest_is_the_status_that_started_last_and_a_refresh_does_not_make_one_newer()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.r_buff_a", bearer);
        Use(rig, other, "skill.r_buff_b", bearer);
        Use(rig, other, "skill.r_buff_a", bearer);   // refreshed: it still started first

        Ended(Use(rig, player, "skill.r_strip", bearer)).ShouldBe([BuffB]);
    }

    [Fact]
    public void A_debuff_filter_alone_removes_every_debuff_and_keeps_the_buffs()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.r_buff_a", bearer);
        Use(rig, player, "skill.r_hex", bearer);
        Use(rig, player, "skill.r_curse", bearer);
        Use(rig, player, "skill.r_mark", bearer);

        Ended(Use(rig, other, "skill.r_purge", bearer)).ShouldBe([Hex, Curse, Mark]);   // all of them, in application order as before

        Has(rig, bearer, BuffA).ShouldBeTrue();
    }

    [Fact]
    public void Max_count_removes_at_most_that_many_newest_first()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, player, "skill.r_hex", bearer);
        Use(rig, player, "skill.r_curse", bearer);
        Use(rig, player, "skill.r_mark", bearer);

        Ended(Use(rig, other, "skill.r_purge_two", bearer)).ShouldBe([Mark, Curse]);

        Has(rig, bearer, Hex).ShouldBeTrue();
        Ended(Use(rig, other, "skill.r_purge_two", bearer)).ShouldBe([Hex]);   // fewer than the limit: what there is
    }

    [Fact]
    public void A_tag_and_the_debuff_filter_must_both_match()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.r_buff_a", bearer);   // tag magic, a buff
        Use(rig, player, "skill.r_hex", bearer);     // tag magic, a debuff
        Use(rig, player, "skill.r_curse", bearer);   // a debuff without the tag

        Ended(Use(rig, other, "skill.r_unmagic", bearer)).ShouldBe([Hex]);

        Has(rig, bearer, BuffA).ShouldBeTrue();
        Has(rig, bearer, Curse).ShouldBeTrue();
    }

    [Fact]
    public void Max_count_limits_a_removal_by_tag_too()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.r_buff_a", bearer);
        Use(rig, player, "skill.r_hex", bearer);

        Ended(Use(rig, other, "skill.r_unmagic_one", bearer)).ShouldBe([Hex]);   // no debuff filter: the newest with the tag

        Has(rig, bearer, BuffA).ShouldBeTrue();
    }

    // ---- stacks_of: stacks and t_stacks ---------------------------------------------------------------------------------------------------

    [Fact]
    public void T_stacks_is_0_on_a_target_without_the_status()
    {
        var (rig, player, bearer, _) = Trio();

        var events = Use(rig, player, "skill.r_detonate", bearer);

        events.OfType<DamageDealt>().Single().Amount.ShouldBe(Bolt);   // 1 + 0
        events.OfType<StatusRemoved>().ShouldBeEmpty();
    }

    [Fact]
    public void A_detonate_scales_with_the_targets_stacks_and_then_consumes_them()
    {
        var (rig, player, bearer, other) = Trio();
        for (var i = 0; i < 3; i++) Use(rig, player, "skill.r_mark", bearer);
        Use(rig, player, "skill.r_mark", other);   // someone else's stacks do not count
        rig.Get(bearer).Statuses!.Find(Mark)!.Stacks.ShouldBe(3);

        var events = Use(rig, player, "skill.r_detonate", bearer);

        events.OfType<DamageDealt>().Single().Amount.ShouldBe(Bolt * 4);   // 1 + 3
        events.OfType<StatusRemoved>().Single().ShouldBe(new StatusRemoved(bearer, Mark, StatusEndReasons.Removed));
        Use(rig, player, "skill.r_detonate", bearer).OfType<DamageDealt>().Single().Amount.ShouldBe(Bolt);
    }

    [Fact]
    public void Stacks_counts_the_casters_own()
    {
        var (rig, player, bearer, _) = Trio();
        Use(rig, player, "skill.r_rage", bearer).OfType<DamageDealt>().Single().Amount.ShouldBe(Bolt);
        Use(rig, player, "skill.r_fury", player);
        Use(rig, player, "skill.r_fury", player);

        Use(rig, player, "skill.r_rage", bearer).OfType<DamageDealt>().Single().Amount.ShouldBe(Bolt * 3);   // 1 + 2
    }

    [Fact]
    public void Heal_and_restore_sp_read_the_stacks_too()
    {
        var (rig, player, _, _) = Trio();
        var vitals = rig.Get(player).Vitals!;
        (vitals.Hp, vitals.Sp) = (100, 10);
        Use(rig, player, "skill.r_feast", player);
        (vitals.Hp, vitals.Sp).ShouldBe((100, 10));   // no stacks: 0

        Use(rig, player, "skill.r_fury", player);
        Use(rig, player, "skill.r_fury", player);
        Use(rig, player, "skill.r_feast", player);

        (vitals.Hp, vitals.Sp).ShouldBe((120, 20));   // 10 × 2 and 5 × 2
    }

    // ---- leech ----------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_hit_restores_its_shares_of_the_damage_to_the_caster()
    {
        var (rig, player, bearer, _) = Trio();
        var vitals = rig.Get(player).Vitals!;
        (vitals.Hp, vitals.Sp) = (100, 10);

        var events = Use(rig, player, "skill.r_leech", bearer);

        events.OfType<DamageDealt>().Single().Amount.ShouldBe(Bolt);
        events.OfType<HpRestored>().Single().ShouldBe(new HpRestored(player, player, 50, 150));
        events.OfType<SpRestored>().Single().ShouldBe(new SpRestored(player, player, 25, 35));
    }

    [Fact]
    public void The_share_is_an_expression_and_is_floored()
    {
        var (rig, player, bearer, _) = Trio();
        rig.Get(player).Vitals!.Hp = 100;

        var events = Use(rig, player, "skill.r_siphon", bearer, level: 3);

        events.OfType<DamageDealt>().Single().Amount.ShouldBe(Bolt);
        events.OfType<HpRestored>().Single().Amount.ShouldBe(33);   // 100 × 0.333
        events.OfType<SpRestored>().ShouldBeEmpty();                // no leech_sp on this skill
    }

    [Fact]
    public void Leech_is_capped_at_the_casters_max_HP_and_SP()
    {
        var (rig, player, bearer, _) = Trio();
        var vitals = rig.Get(player).Vitals!;
        (vitals.Hp, vitals.Sp) = (480, 95);

        var events = Use(rig, player, "skill.r_leech", bearer);

        events.OfType<HpRestored>().Single().ShouldBe(new HpRestored(player, player, 20, 500));
        events.OfType<SpRestored>().Single().ShouldBe(new SpRestored(player, player, 5, 100));
    }

    [Fact]
    public void Leech_counts_the_HP_the_target_really_lost()
    {
        var (rig, player, bearer, other) = Trio();
        rig.Get(player).Vitals!.Hp = 100;
        rig.Get(bearer).Vitals!.Hp = 30;

        var kill = Use(rig, player, "skill.r_leech", bearer, level: 5);   // 500 on 30 HP

        rig.Get(bearer).Dead.ShouldBeTrue();
        kill.OfType<HpRestored>().Single().Amount.ShouldBe(15);   // half of the 30 it had, not of the 500
        other.ShouldNotBe(bearer);
    }

    [Fact]
    public void Damage_a_shield_took_gives_no_leech()
    {
        var (rig, player, bearer, other) = Trio();
        rig.Get(player).Vitals!.Hp = 100;
        Use(rig, other, "skill.r_shield", bearer);   // 150

        var soaked = Use(rig, player, "skill.r_leech", bearer);

        soaked.OfType<DamageDealt>().Single().Result.ShouldBe(HitResults.Absorbed);
        soaked.OfType<HpRestored>().ShouldBeEmpty();

        var partly = Use(rig, player, "skill.r_leech", bearer);   // 50 soaked, 50 through

        partly.OfType<HpRestored>().Single().Amount.ShouldBe(25);
    }

    [Fact]
    public void A_drain_tether_restores_each_tick_to_the_statuss_applier()
    {
        var (rig, player, bearer, _) = Trio();
        var vitals = rig.Get(player).Vitals!;
        (vitals.Hp, vitals.Sp) = (100, 10);
        Use(rig, player, "skill.r_drain", bearer);

        rig.TickUntil(() => rig.Of<StatusExpired>().Any(e => e.StatusId == Drain), 40);

        rig.Of<DamageDealt>().Count(d => d.Result == HitResults.Status && d.Amount == 40).ShouldBe(3);
        rig.Of<HpRestored>().ShouldAllBe(e => e.Source == player && e.Target == player && e.Amount == 20);
        rig.Of<HpRestored>().Count.ShouldBe(3);
        (vitals.Hp, vitals.Sp).ShouldBe((160, 22));
        rig.Hp(bearer).ShouldBe(880);
    }

    [Fact]
    public void A_tick_gives_nothing_to_an_applier_that_left_the_map()
    {
        var other = MapGrid.Create(new MapGridFile
        {
            MapId = OtherMap, Width = 6, Height = 6, Cells = Convert.ToBase64String(Enumerable.Repeat(CellFlagBits.Walkable, 36).ToArray()),
        });
        var (rig, player, bearer, _) = Trio(more: [other]);
        rig.Get(player).Vitals!.Hp = 100;
        Use(rig, player, "skill.r_drain", bearer);
        Use(rig, player, "skill.r_away", player);
        rig.Has(player).ShouldBeFalse();

        rig.TickUntil(() => rig.Of<StatusExpired>().Any(e => e.StatusId == Drain), 40);

        rig.Of<DamageDealt>().Count(d => d.Result == HitResults.Status).ShouldBe(3);   // the tether still hurts
        rig.Of<HpRestored>().ShouldBeEmpty();
        rig.Of<SpRestored>().ShouldBeEmpty();
    }

    [Fact]
    public void A_tick_gives_nothing_to_a_dead_applier()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, player, "skill.r_drain", bearer);
        rig.Get(player).Vitals!.Hp = 50;
        Use(rig, other, "skill.r_bolt", player);
        rig.Get(player).Dead.ShouldBeTrue();
        var before = rig.Events.Count;

        rig.TickUntil(() => rig.Of<StatusExpired>().Any(e => e.StatusId == Drain), 40);

        var after = rig.Events.Skip(before).Select(e => e.Event).ToList();
        after.OfType<DamageDealt>().ShouldNotBeEmpty();
        after.OfType<HpRestored>().ShouldBeEmpty();
        rig.Hp(player).ShouldBe(0);
    }

    [Fact]
    public void A_heal_and_a_restore_sp_in_on_tick_aim_at_the_bearer_with_the_applier_as_source()
    {
        var rig = Rig();
        var healer = rig.AddPlayer(new GridCell(2, 2), Sheet());
        var friend = rig.AddPlayer(new GridCell(4, 2), Sheet());
        rig.Ticks();
        var vitals = rig.Get(friend).Vitals!;
        (vitals.Hp, vitals.Sp) = (100, 10);
        var mine = rig.Get(healer).Vitals!;
        (mine.Hp, mine.Sp) = (100, 10);

        Use(rig, healer, "skill.r_beam", friend);
        rig.TickUntil(() => rig.Of<StatusExpired>().Any(e => e.StatusId == Beam), 40);

        rig.Of<HpRestored>().ShouldAllBe(e => e.Source == healer && e.Target == friend && e.Amount == 20);
        rig.Of<SpRestored>().ShouldAllBe(e => e.Source == healer && e.Target == friend && e.Amount == 5);
        (vitals.Hp, vitals.Sp).ShouldBe((160, 25));
        (mine.Hp, mine.Sp).ShouldBe((100, 10));
    }

    // ---- interrupt ------------------------------------------------------------------------------------------------------------------------

    private static (CombatRig Rig, EntityId Player, EntityId Monster) Casting(GridCell? monsterCell = null)
    {
        var rig = Rig();
        var player = rig.AddPlayer(new GridCell(2, 2), Sheet());
        var monster = rig.AddMonster(Dummy, monsterCell ?? new GridCell(4, 2));
        rig.Ticks();
        rig.Progressions.TryGet(player, out var state).ShouldBeTrue();
        state.Skills[SlowSkill] = 1;
        rig.Send(new UseSkill(player, SlowSkill, 0, monster, null));
        return (rig, player, monster);
    }

    [Fact]
    public void An_interrupt_ends_a_players_running_cast_and_says_who_interrupted_whom()
    {
        var (rig, player, monster) = Casting();
        rig.Ticks(2);
        rig.Of<SkillCastStarted>().Single().Caster.ShouldBe(player);
        rig.Combat.IsCasting(player).ShouldBeTrue();

        var events = Use(rig, monster, "skill.r_interrupt", player);

        events.OfType<SkillCastEnded>().Single().ShouldBe(new SkillCastEnded(player, SlowSkill, CastResults.Interrupted));
        events.OfType<SkillInterrupted>().Single().ShouldBe(new SkillInterrupted(monster, player, SlowSkill));
        rig.Combat.IsCasting(player).ShouldBeFalse();

        rig.Ticks(30);   // long past the cast time: it never resolves, costs nothing and starts no cooldown

        rig.Of<SkillRequested>().ShouldNotContain(r => r.Caster == player);
        rig.Of<SkillCooldownStarted>().ShouldBeEmpty();
        rig.Get(player).Vitals!.Sp.ShouldBe(100);
        rig.Hp(monster).ShouldBe(1000);
    }

    [Fact]
    public void An_interrupt_on_a_player_who_is_not_casting_does_nothing()
    {
        var (rig, player, _, other) = Trio();

        var events = Use(rig, other, "skill.r_interrupt", player);

        events.OfType<SkillInterrupted>().ShouldBeEmpty();
        events.OfType<SkillCastEnded>().ShouldBeEmpty();
        events.OfType<InterruptRequested>().ShouldBeEmpty();   // a player's casts are combat's own: nothing to ask
        events.OfType<SkillUsed>().Single().SkillId.ShouldBe("skill.r_interrupt");
    }

    [Fact]
    public void An_interrupt_while_the_caster_still_walks_into_range_does_not_stop_the_cast_that_follows()
    {
        var (rig, player, monster) = Casting(monsterCell: new GridCell(16, 2));   // 14 cells away, range 8: it walks first
        rig.Ticks(2);
        rig.Of<SkillCastStarted>().ShouldBeEmpty();

        Use(rig, monster, "skill.r_interrupt", player);

        rig.TickUntil(() => rig.Of<SkillRequested>().Any(r => r.Caster == player), 80, "the cast after the walk");
        rig.Of<SkillInterrupted>().ShouldBeEmpty();
        rig.Of<SkillCastEnded>().Single().Result.ShouldBe(CastResults.Done);
    }

    /// <summary>A player beside an aggressive monster whose only skill takes two seconds to cast; ticks until that cast has started.</summary>
    private static (CombatRig Rig, EntityId Player, EntityId Monster) MonsterCasting()
    {
        var rig = Rig(ai: true);
        var player = rig.AddPlayer(new GridCell(4, 4), Sheet(maxHp: 5000));
        var monster = rig.AddMonster(Channeler, new GridCell(5, 4));
        rig.Ticks();
        rig.Instance.Events.Publish(new EntitySpawned(monster, EntityKind.Monster, Channeler.Id, new GridCell(5, 4), -1));   // AddMonster has no spawner to announce it
        rig.TickUntil(() => rig.Of<SkillCastStarted>().Count > 0, 60, "the monster's cast");
        return (rig, player, monster);
    }

    [Fact]
    public void An_interrupt_ends_a_monsters_running_cast_through_the_monster_AI()
    {
        var (rig, player, monster) = MonsterCasting();
        var started = rig.TimedOf<SkillCastStarted>().Single();
        started.Event.CastMs.ShouldBeGreaterThan(500);   // 2000 × the monster's cast_time_mod: long enough for the interrupt to arrive

        rig.Instance.Events.Publish(new SkillRequested(player, "skill.r_interrupt", 1, monster, null, rig.Now));
        rig.TickUntil(() => rig.Of<SkillInterrupted>().Count > 0, 6, "the interrupt");

        rig.Of<InterruptRequested>().Single().ShouldBe(new InterruptRequested(player, monster));
        rig.Of<SkillCastEnded>().Single().ShouldBe(new SkillCastEnded(monster, SlowSkill, CastResults.Interrupted));
        rig.Of<SkillInterrupted>().Single().ShouldBe(new SkillInterrupted(player, monster, SlowSkill));
        rig.Of<SkillRequested>().ShouldNotContain(r => r.Caster == monster);
        var events = rig.Events.Select(e => e.Event).ToList();
        events.IndexOf(rig.Of<SkillCastEnded>().Single()).ShouldBeLessThan(events.IndexOf(rig.Of<SkillInterrupted>().Single()));

        // The cast never finished, so its cooldown never started: the monster starts the same cast again at its next attack.
        rig.TickUntil(() => rig.Of<SkillCastStarted>().Count > 1, 15, "the next cast");
        rig.Of<SkillRequested>().ShouldNotContain(r => r.Caster == monster);
        rig.Hp(player).ShouldBe(5000);
    }

    [Fact]
    public void An_interrupt_on_a_monster_that_is_not_casting_does_nothing()
    {
        var rig = Rig(ai: true);
        var player = rig.AddPlayer(new GridCell(4, 4), Sheet());
        var monster = rig.AddMonster(Dummy, new GridCell(6, 4));
        rig.Ticks();
        rig.Instance.Events.Publish(new EntitySpawned(monster, EntityKind.Monster, Dummy.Id, new GridCell(6, 4), -1));
        rig.Ticks(2);

        Use(rig, player, "skill.r_interrupt", monster);
        rig.Ticks(3);

        rig.Of<InterruptRequested>().Single().ShouldBe(new InterruptRequested(player, monster));   // combat asked; the AI had nothing to end
        rig.Of<SkillInterrupted>().ShouldBeEmpty();
        rig.Of<SkillCastEnded>().ShouldBeEmpty();
    }
}
