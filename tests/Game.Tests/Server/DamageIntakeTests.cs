using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.Quests;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;

namespace Game.Tests.Server;

/// <summary>
/// T-1002 on the server: the damage intake between a resolved hit and HP (<c>immune</c>, <c>redirect</c>, <c>absorb</c>, <c>on_lethal</c>, in that
/// order) and <c>on_struck</c>, for players and monsters, all as test content (no sample status uses them). Every caster has MATK 100 and every
/// target MDEF 0, so the plain bolt deals exactly 100 and every expected number follows from the status's own values.
/// </summary>
public class DamageIntakeTests
{
    private const string Shield = "status.s_shield";
    private const string Layers = "status.s_layers";
    private const string Immune = "status.s_immune";
    private const string Guard = "status.s_guard";
    private const string FullGuard = "status.s_full_guard";
    private const string Failover = "status.s_failover";
    private const string Thorns = "status.s_thorns";
    private const string Burn = "status.s_burn";
    private const int Bolt = 100;
    private const int FailoverCooldownMs = 3000;
    private const string OtherMap = "map.other";

    private static readonly MonsterDef Dummy = Caster(TestCombat.Monster("monster.s_dummy", maxHp: 1000, aspd: 0.001));
    private static readonly MonsterDef Slippery = Caster(TestCombat.Monster("monster.s_slippery", maxHp: 1000, aspd: 0.001, flee: 100000));

    private static MonsterDef Caster(MonsterDef def) =>
        def with { Stats = new Dictionary<string, double>(def.Stats) { [DerivedStats.Matk] = Bolt, [DerivedStats.Mdef] = 0 } };

    private static SkillDef Skill(string id, int range, bool friendly, params EffectDef[] effects) =>
        new() { Id = id, Name = id, MaxLevel = 20, Target = new SkillTargetDef { Range = range, Friendly = friendly }, Effects = effects };

    private static DamageEffect Magic(string multiplier = "1") => new() { Magic = true, Multiplier = multiplier };

    private static readonly SkillDef[] Skills =
    [
        Skill("skill.s_bolt", 8, false, Magic("level")),
        Skill("skill.s_touch", 1, false, Magic()),
        Skill("skill.s_burn", 8, false, TestEffects.Apply(Burn, "3000")),
        Skill("skill.s_shield", 8, true, TestEffects.Apply(Shield, "2000")),
        Skill("skill.s_layers", 8, true, TestEffects.Apply(Layers)),
        Skill("skill.s_immune", 8, true, TestEffects.Apply(Immune, "1000")),
        Skill("skill.s_guard", 8, true, TestEffects.Apply(Guard, "60000")),
        Skill("skill.s_full_guard", 8, true, TestEffects.Apply(FullGuard, "60000")),
        Skill("skill.s_failover", 8, true, TestEffects.Apply(Failover, "60000")),
        Skill("skill.s_brief_failover", 8, true, TestEffects.Apply(Failover, "500")),
        Skill("skill.s_thorns", 8, true, TestEffects.Apply(Thorns, "60000")),
        Skill("skill.s_away", 0, true, new TeleportEffect { MapId = OtherMap, X = 2, Y = 2 }),
    ];

    private static readonly StatusDef[] Statuses =
    [
        // 150 at level 1 from an applier with MATK 100: the pool reads the applier and the level.
        new() { Id = Shield, Name = "S", Tags = ["buff"], Absorb = "matk + level * 50" },
        new() { Id = Layers, Name = "L", Tags = ["buff"], MaxStacks = 2, Absorb = "100" },
        new() { Id = Immune, Name = "I", Tags = ["buff"], Immune = true },
        new() { Id = Guard, Name = "G", Tags = ["buff"], Redirect = "0.5", RedirectRange = 3 },
        new() { Id = FullGuard, Name = "F", Tags = ["buff"], Redirect = "1", RedirectRange = 3 },
        new() { Id = Failover, Name = "O", Tags = ["buff"], OnLethal = [new HealEffect { Amount = "max_hp * 0.15" }], LethalCooldownMs = FailoverCooldownMs },
        new() { Id = Thorns, Name = "T", Tags = ["buff"], OnStruck = [Magic("0.5")] },
        new() { Id = Burn, Name = "B", Debuff = true, Tags = ["debuff"], TickIntervalMs = 1000, OnTick = [Magic("0.4")] },
    ];

    private static readonly Lazy<EffectLibrary> Library = new(() =>
    {
        var sample = TestGrids.SampleContent;
        return new EffectLibrary(sample.Skills.All.Concat(Skills), sample.Items.All, sample.Statuses.All.Concat(Statuses));
    });

    private static CombatRig Rig(GridRect[]? safe = null, MapGrid[]? more = null) =>
        new(TestCombat.Open(20, 8, safe: safe), [Dummy, Slippery], effects: Library.Value, moreMaps: more);

    private static StatSheet Sheet(int maxHp = 500)
    {
        var sheet = TestCombat.PlayerSheet(maxHp: maxHp, hpRegen: 0, spRegen: 0, maxSp: 100);
        sheet.Modifiers.Add("test", DerivedStats.Matk, ModifierOp.Override, Bolt);
        sheet.Modifiers.Add("test", DerivedStats.Atk, ModifierOp.Override, Bolt);
        sheet.Modifiers.Add("test", DerivedStats.Mdef, ModifierOp.Override, 0);
        return sheet;
    }

    /// <summary>A player at (2, 2), a bearer monster at (4, 2) and a second monster at (5, 2): two cells from the player, one from each other.</summary>
    private static (CombatRig Rig, EntityId Player, EntityId Bearer, EntityId Other) Trio()
    {
        var rig = Rig();
        var player = rig.AddPlayer(new GridCell(2, 2), Sheet());
        var bearer = rig.AddMonster(Dummy, new GridCell(4, 2));
        var other = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();
        return (rig, player, bearer, other);
    }

    /// <summary>Publishes a skill request and runs two ticks: dispatched at the end of the first, resolved by combat in the second.</summary>
    /// <summary>T-1092: the bolt's own hits name it (for the client's effect); a redirected share and a status tick never do.</summary>
    private const string BoltSkill = "skill.s_bolt";

    private static void Use(CombatRig rig, EntityId caster, string skill, EntityId target, int level = 1)
    {
        rig.Instance.Events.Publish(new SkillRequested(caster, skill, level, target, null, rig.Now));
        rig.Ticks(2);
        rig.Of<SkillRefused>().ShouldBeEmpty();
    }

    /// <summary>A bolt of 100 × <paramref name="level"/>; the events it raised.</summary>
    private static List<Game.Server.Events.IGameEvent> BoltAt(CombatRig rig, EntityId caster, EntityId target, int level = 1)
    {
        var before = rig.Events.Count;
        Use(rig, caster, "skill.s_bolt", target, level);
        return rig.Events.Skip(before).Select(e => e.Event).ToList();
    }

    private static bool Has(CombatRig rig, EntityId id, string status) => rig.Get(id).Statuses?.Find(status) is not null;

    // ---- absorb ---------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_shield_soaks_damage_before_HP_and_ends_when_its_pool_is_empty()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.s_shield", bearer);
        rig.Get(bearer).Statuses!.Find(Shield)!.AbsorbLeft.ShouldBe(150);

        var first = BoltAt(rig, player, bearer);

        var hit = first.OfType<DamageDealt>().Single();
        (hit.Amount, hit.Result, hit.HpLeft).ShouldBe((0, HitResults.Absorbed, 1000));
        first.OfType<DamageAbsorbed>().Single().ShouldBe(new DamageAbsorbed(player, bearer, Shield, 100, 50));
        Has(rig, bearer, Shield).ShouldBeTrue();

        var second = BoltAt(rig, player, bearer);

        // 50 soaked, 50 through: the client is told the 50 that reached HP as an ordinary hit, never the pool.
        hit = second.OfType<DamageDealt>().Single();
        (hit.Amount, hit.Result, hit.HpLeft).ShouldBe((50, HitResults.Hit, 950));
        second.OfType<DamageAbsorbed>().Single().ShouldBe(new DamageAbsorbed(player, bearer, Shield, 50, 0));
        second.OfType<StatusRemoved>().Single().ShouldBe(new StatusRemoved(bearer, Shield, StatusEndReasons.Depleted));
        Has(rig, bearer, Shield).ShouldBeFalse();

        BoltAt(rig, player, bearer).OfType<DamageDealt>().Single().Amount.ShouldBe(Bolt);
    }

    [Theory]
    [InlineData(1, 150)]
    [InlineData(3, 250)]
    public void The_pool_is_evaluated_when_applied_with_the_applier_as_caster_and_the_level(int level, int pool)
    {
        var (rig, _, bearer, other) = Trio();

        Use(rig, other, "skill.s_shield", bearer, level);

        rig.Get(bearer).Statuses!.Find(Shield)!.AbsorbLeft.ShouldBe(pool);
    }

    [Fact]
    public void A_shield_whose_time_is_up_soaks_nothing_more()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.s_shield", bearer);

        rig.TickUntil(() => rig.Of<StatusExpired>().Any(e => e.StatusId == Shield), 40);

        var hit = BoltAt(rig, player, bearer).OfType<DamageDealt>().Single();
        (hit.Amount, hit.Result).ShouldBe((Bolt, HitResults.Hit));
        rig.Of<DamageAbsorbed>().ShouldBeEmpty();
    }

    [Fact]
    public void A_new_stack_adds_to_the_pool_and_a_refresh_only_tops_it_up()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.s_layers", bearer);
        Use(rig, other, "skill.s_layers", bearer);
        var layers = rig.Get(bearer).Statuses!.Find(Layers)!;
        (layers.Stacks, layers.AbsorbLeft).ShouldBe((2, 200L));

        Use(rig, other, "skill.s_layers", bearer);   // at max_stacks: a refresh never lowers a fuller pool
        layers.AbsorbLeft.ShouldBe(200);

        BoltAt(rig, player, bearer);
        BoltAt(rig, player, bearer, level: 1).OfType<DamageDealt>().Single().Result.ShouldBe(HitResults.Absorbed);
        Has(rig, bearer, Layers).ShouldBeFalse();   // 200 soaked: empty, so it ended

        Use(rig, other, "skill.s_layers", bearer);
        rig.Get(bearer).Statuses!.Find(Layers)!.AbsorbLeft.ShouldBe(100);
        rig.Hp(bearer).ShouldBe(1000);
    }

    [Fact]
    public void A_status_tick_is_soaked_like_a_hit()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.s_shield", bearer, level: 5);   // 350: outlasts the shield's two seconds
        Use(rig, player, "skill.s_burn", bearer);

        rig.TickUntil(() => rig.Of<DamageAbsorbed>().Count > 0, 20);

        rig.Of<DamageAbsorbed>().Single().Amount.ShouldBe(40);
        var tick = rig.Of<DamageDealt>().Single();
        (tick.Source, tick.Amount, tick.Result).ShouldBe((player, 0, HitResults.Absorbed));
    }

    // ---- immune ---------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void An_immune_bearer_takes_no_damage_from_hits_or_ticks_while_it_lasts()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, player, "skill.s_burn", bearer);
        Use(rig, other, "skill.s_immune", bearer);

        var hit = BoltAt(rig, player, bearer, level: 9).OfType<DamageDealt>().First(d => d.Result != HitResults.Status);
        (hit.Amount, hit.Result, hit.HpLeft).ShouldBe((0, HitResults.Immune, 1000));

        rig.TickUntil(() => rig.Of<StatusExpired>().Any(e => e.StatusId == Immune), 20);
        rig.Of<DamageDealt>().ShouldAllBe(d => d.Amount == 0 && d.Result == HitResults.Immune);   // the burn's first tick fell inside it
        rig.Of<DamageDealt>().Count.ShouldBe(2);
        rig.Hp(bearer).ShouldBe(1000);

        BoltAt(rig, player, bearer).OfType<DamageDealt>().First(d => d.Result == HitResults.Hit).Amount.ShouldBe(Bolt);
    }

    // ---- redirect -------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_share_of_the_bearers_damage_goes_to_the_statuss_applier()
    {
        var (rig, player, bearer, protector) = Trio();
        Use(rig, protector, "skill.s_guard", bearer);

        var events = BoltAt(rig, player, bearer);

        events.OfType<DamageRedirected>().Single().ShouldBe(new DamageRedirected(player, bearer, protector, Guard, 50));
        var hits = events.OfType<DamageDealt>().ToList();
        // The protector's part first, then the bearer's: the attack link observers see ends on the entity that was attacked.
        hits.ShouldBe(new[] { new DamageDealt(player, protector, 50, HitResults.Redirected, 950), new DamageDealt(player, bearer, 50, HitResults.Hit, 950, Skill: BoltSkill) });
        rig.Combat.Resolved.ShouldBe(1);   // one attack, whatever its damage was split into
    }

    [Fact]
    public void The_share_is_floored_and_a_full_redirect_leaves_the_bearer_untouched()
    {
        var (rig, player, bearer, protector) = Trio();
        Use(rig, protector, "skill.s_full_guard", bearer);

        var hits = BoltAt(rig, player, bearer).OfType<DamageDealt>().ToList();

        hits.ShouldBe(new[] { new DamageDealt(player, protector, 100, HitResults.Redirected, 900), new DamageDealt(player, bearer, 0, HitResults.Absorbed, 1000, Skill: BoltSkill) });
    }

    [Fact]
    public void Nothing_is_redirected_to_an_applier_out_of_range_or_dead()
    {
        var rig = Rig();
        var player = rig.AddPlayer(new GridCell(2, 2), Sheet());
        var bearer = rig.AddMonster(Dummy, new GridCell(4, 2));
        var far = rig.AddMonster(Dummy, new GridCell(8, 2));     // 4 cells from the bearer: redirect_range is 3
        var near = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();
        Use(rig, far, "skill.s_guard", bearer);

        BoltAt(rig, player, bearer).OfType<DamageDealt>().Single().ShouldBe(new DamageDealt(player, bearer, 100, HitResults.Hit, 900, Skill: BoltSkill));

        Use(rig, near, "skill.s_guard", bearer);   // the newest applier is the protector now
        BoltAt(rig, player, near, level: 10);      // and dies
        rig.Get(near).Dead.ShouldBeTrue();
        BoltAt(rig, player, bearer).OfType<DamageDealt>().Single().ShouldBe(new DamageDealt(player, bearer, 100, HitResults.Hit, 800, Skill: BoltSkill));
        rig.Of<DamageRedirected>().ShouldBeEmpty();
    }

    [Fact]
    public void Two_bearers_redirecting_to_each_other_do_not_loop()
    {
        var (rig, player, a, b) = Trio();
        Use(rig, a, "skill.s_guard", b);
        Use(rig, b, "skill.s_guard", a);

        var events = BoltAt(rig, player, a);

        // Half goes to b; b's own guard does not send the redirected half back.
        events.OfType<DamageRedirected>().Single().ShouldBe(new DamageRedirected(player, a, b, Guard, 50));
        events.OfType<DamageDealt>().Count().ShouldBe(2);
        (rig.Hp(a), rig.Hp(b)).ShouldBe((950, 950));
    }

    [Fact]
    public void Redirected_damage_passes_the_protectors_own_shield_and_is_never_reflected()
    {
        var rig = Rig();
        var player = rig.AddPlayer(new GridCell(3, 2), Sheet());
        var bearer = rig.AddMonster(Dummy, new GridCell(4, 2));
        var protector = rig.AddMonster(Dummy, new GridCell(4, 3));   // next to the player too: its thorns would reach it
        rig.Ticks();
        Use(rig, protector, "skill.s_guard", bearer);
        Use(rig, protector, "skill.s_thorns", protector);
        Use(rig, bearer, "skill.s_layers", protector);   // a pool of 100 on the protector

        var events = BoltAt(rig, player, bearer);

        var hits = events.OfType<DamageDealt>().ToList();
        hits.ShouldBe(new[] { new DamageDealt(player, protector, 0, HitResults.Absorbed, 1000), new DamageDealt(player, bearer, 50, HitResults.Hit, 950, Skill: BoltSkill) });
        events.OfType<DamageAbsorbed>().Single().ShouldBe(new DamageAbsorbed(player, protector, Layers, 50, 50));
        rig.Hp(player).ShouldBe(500);   // no on_struck for a redirected share
    }

    [Fact]
    public void A_status_tick_is_redirected_too()
    {
        var (rig, player, bearer, protector) = Trio();
        Use(rig, protector, "skill.s_guard", bearer);
        Use(rig, player, "skill.s_burn", bearer);

        rig.TickUntil(() => rig.Of<DamageDealt>().Count >= 2, 20);

        rig.Of<DamageDealt>().ShouldBe(new[] { new DamageDealt(player, protector, 20, HitResults.Redirected, 980), new DamageDealt(player, bearer, 20, HitResults.Status, 980) });
    }

    // ---- on_lethal ------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Damage_that_would_kill_leaves_the_bearer_at_1_HP_and_runs_on_lethal()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.s_failover", bearer);
        rig.Get(bearer).Vitals!.Hp = 60;
        var at = rig.Now;

        var events = BoltAt(rig, player, bearer);

        events.OfType<DamageDealt>().Single().ShouldBe(new DamageDealt(player, bearer, 59, HitResults.Hit, 1, Skill: BoltSkill));
        var saved = events.OfType<DeathPrevented>().Single();
        (saved.Entity, saved.Source, saved.StatusId).ShouldBe((bearer, player, Failover));
        saved.ReadyAtMs.ShouldBeInRange(at + FailoverCooldownMs, at + FailoverCooldownMs + 200);
        // on_lethal: the bearer heals itself for 15% of its own max HP.
        events.OfType<HpRestored>().Single().ShouldBe(new HpRestored(bearer, bearer, 150, 151));
        rig.Get(bearer).Dead.ShouldBeFalse();
        rig.Of<EntityDied>().ShouldBeEmpty();
        Has(rig, bearer, Failover).ShouldBeTrue();
    }

    [Fact]
    public void While_the_cooldown_runs_the_bearer_dies_and_death_ends_its_statuses()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.s_failover", bearer);
        Use(rig, other, "skill.s_thorns", bearer);
        BoltAt(rig, player, bearer, level: 20);
        rig.Hp(bearer).ShouldBe(151);

        var events = BoltAt(rig, player, bearer, level: 20);

        events.OfType<DeathPrevented>().ShouldBeEmpty();
        events.OfType<EntityDied>().Single().Killer.ShouldBe(player);
        events.OfType<StatusRemoved>().Select(e => (e.StatusId, e.Reason)).ShouldBe(
            new[] { (Failover, StatusEndReasons.Died), (Thorns, StatusEndReasons.Died) }, ignoreOrder: true);
        rig.Get(bearer).Statuses!.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void The_cooldown_survives_the_status_ending_and_being_applied_again()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.s_brief_failover", bearer);
        BoltAt(rig, player, bearer, level: 20);
        rig.Of<DeathPrevented>().Count.ShouldBe(1);
        var savedAt = rig.Now;
        rig.TickUntil(() => rig.Of<StatusExpired>().Any(e => e.StatusId == Failover), 20);

        Use(rig, other, "skill.s_brief_failover", bearer);   // a new active status, the same cooldown
        rig.Get(bearer).Statuses!.LethalCooldownLeftMs(Failover, rig.Now).ShouldBeGreaterThan(0);

        // Once the cooldown is over a fresh application saves again.
        while (rig.Now < savedAt + FailoverCooldownMs) rig.Ticks();
        Use(rig, other, "skill.s_failover", bearer);
        BoltAt(rig, player, bearer, level: 20);
        rig.Of<DeathPrevented>().Count.ShouldBe(2);
        rig.Get(bearer).Dead.ShouldBeFalse();
    }

    [Fact]
    public void A_reapplied_status_does_not_save_while_the_cooldown_runs()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.s_brief_failover", bearer);
        BoltAt(rig, player, bearer, level: 20);
        rig.TickUntil(() => rig.Of<StatusExpired>().Any(e => e.StatusId == Failover), 20);
        Use(rig, other, "skill.s_failover", bearer);

        BoltAt(rig, player, bearer, level: 20);

        rig.Of<DeathPrevented>().Count.ShouldBe(1);
        rig.Get(bearer).Dead.ShouldBeTrue();
    }

    [Fact]
    public void A_tick_that_would_kill_is_prevented_too()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.s_failover", bearer);
        Use(rig, player, "skill.s_burn", bearer);
        rig.Get(bearer).Vitals!.Hp = 10;

        rig.TickUntil(() => rig.Of<DeathPrevented>().Count > 0, 20);

        rig.Of<DamageDealt>().Single().ShouldBe(new DamageDealt(player, bearer, 9, HitResults.Status, 1));
        rig.Hp(bearer).ShouldBe(151);
    }

    [Fact]
    public void The_cooldown_travels_with_the_bearer_to_another_map_as_time_left()
    {
        var other = MapGrid.Create(new MapGridFile
        {
            MapId = OtherMap, Width = 6, Height = 6, Cells = Convert.ToBase64String(Enumerable.Repeat(CellFlagBits.Walkable, 36).ToArray()),
        });
        var rig = Rig(more: [other]);
        var player = rig.AddPlayer(new GridCell(2, 2), Sheet());
        var monster = rig.AddMonster(Dummy, new GridCell(4, 2));
        rig.Ticks(50);   // this map's clock is well ahead of the other's
        Use(rig, player, "skill.s_failover", player);
        BoltAt(rig, monster, player, level: 20);
        rig.Of<DeathPrevented>().Count.ShouldBe(1);

        Use(rig, player, "skill.s_away", player);
        var there = rig.World.Instances.First(i => i.MapId == OtherMap);
        there.Tick();
        there.Tick();

        there.TryGetEntity(player, out var arrived).ShouldBeTrue();
        arrived!.Statuses!.IsEmpty.ShouldBeTrue();   // the status itself ended with the warp
        var left = arrived.Statuses.LethalCooldownLeftMs(Failover, there.TickNumber * TickRate.IntervalMs);
        left.ShouldBeInRange(FailoverCooldownMs - 600, FailoverCooldownMs);
    }

    // ---- the order ------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_order_is_redirect_then_absorb_then_lethal()
    {
        var (rig, player, bearer, protector) = Trio();
        Use(rig, protector, "skill.s_layers", bearer);       // applied first, yet it soaks after the redirect
        Use(rig, protector, "skill.s_guard", bearer);
        Use(rig, protector, "skill.s_failover", bearer);
        rig.Get(bearer).Vitals!.Hp = 40;

        var events = BoltAt(rig, player, bearer, level: 3);   // 300

        // 150 to the protector, 100 into the pool (which ends), 50 left against 40 HP: prevented at 1 HP, then the heal.
        events.Where(e => e is DamageRedirected or DamageAbsorbed or DamageDealt or DeathPrevented or HpRestored).Select(e => e.GetType().Name).ShouldBe(
            new[] { nameof(DamageRedirected), nameof(DamageDealt), nameof(DamageAbsorbed), nameof(DamageDealt), nameof(DeathPrevented), nameof(HpRestored) });
        events.OfType<DamageRedirected>().Single().Amount.ShouldBe(150);
        events.OfType<DamageAbsorbed>().Single().ShouldBe(new DamageAbsorbed(player, bearer, Layers, 100, 0));
        events.OfType<DamageDealt>().Last().ShouldBe(new DamageDealt(player, bearer, 39, HitResults.Hit, 1, Skill: BoltSkill));
        (rig.Hp(protector), rig.Hp(bearer)).ShouldBe((850, 151));
    }

    [Fact]
    public void Immune_comes_first_nothing_else_acts()
    {
        var (rig, player, bearer, protector) = Trio();
        Use(rig, protector, "skill.s_layers", bearer);
        Use(rig, protector, "skill.s_guard", bearer);
        Use(rig, protector, "skill.s_failover", bearer);
        Use(rig, protector, "skill.s_immune", bearer);
        rig.Get(bearer).Vitals!.Hp = 40;

        var events = BoltAt(rig, player, bearer, level: 3);

        events.OfType<DamageDealt>().Single().ShouldBe(new DamageDealt(player, bearer, 0, HitResults.Immune, 40, Skill: BoltSkill));
        events.Where(e => e is DamageRedirected or DamageAbsorbed or DeathPrevented).ShouldBeEmpty();
        rig.Get(bearer).Statuses!.Find(Layers)!.AbsorbLeft.ShouldBe(100);
        rig.Get(bearer).Statuses!.LethalCooldownLeftMs(Failover, rig.Now).ShouldBe(0);
        rig.Hp(protector).ShouldBe(1000);
    }

    // ---- on_struck ------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void An_attacker_within_struck_range_is_answered_and_one_further_away_is_not()
    {
        var rig = Rig();
        var player = rig.AddPlayer(new GridCell(3, 2), Sheet());
        var archer = rig.AddPlayer(new GridCell(1, 2), Sheet());
        var bearer = rig.AddMonster(Dummy, new GridCell(4, 2));
        rig.Ticks();
        Use(rig, bearer, "skill.s_thorns", bearer);

        var events = BoltAt(rig, archer, bearer);
        events.OfType<DamageDealt>().Single().Target.ShouldBe(bearer);   // three cells away: struck_range is 1

        events = BoltAt(rig, player, bearer);

        // The bearer is the caster: half of its MATK 100, as status damage (it always lands and shows no swing). T-1092: the answer is the thorns', not the bolt's: it names no skill.
        events.OfType<DamageDealt>().ToList().ShouldBe(
            new[] { new DamageDealt(player, bearer, 100, HitResults.Hit, 800, Skill: BoltSkill), new DamageDealt(bearer, player, 50, HitResults.Status, 450) });
    }

    [Fact]
    public void An_auto_attack_that_lands_is_answered_and_a_miss_is_not()
    {
        var rig = Rig();
        var player = rig.AddPlayer(new GridCell(3, 2), Sheet());
        var bearer = rig.AddMonster(Dummy, new GridCell(4, 2));
        var slippery = rig.AddMonster(Slippery, new GridCell(3, 3));
        rig.Ticks();
        Use(rig, bearer, "skill.s_thorns", bearer);
        Use(rig, slippery, "skill.s_thorns", slippery);

        // Flee far above the player's hit: nearly every swing misses (hit_chance has a floor), and only a swing that lands is answered.
        rig.Send(new AttackTarget(player, slippery));
        rig.TickUntil(() => rig.Of<DamageDealt>().Count(d => d.Target == slippery) >= 8, 400);
        rig.Of<DamageDealt>().Count(d => d.Target == slippery && d.Result == HitResults.Miss).ShouldBeGreaterThan(0);
        rig.Of<DamageDealt>().Count(d => d.Source == slippery).ShouldBe(rig.Of<DamageDealt>().Count(d => d.Target == slippery && d.Result != HitResults.Miss));

        rig.Send(new AttackTarget(player, bearer));
        rig.TickUntil(() => rig.Of<DamageDealt>().Any(d => d.Target == bearer && d.Result != HitResults.Miss), 400);

        var landed = rig.Of<DamageDealt>().Count(d => d.Target == bearer && d.Result != HitResults.Miss);
        var thorns = rig.Of<DamageDealt>().Where(d => d.Source == bearer).ToList();
        thorns.Count.ShouldBe(landed);
        thorns.ShouldAllBe(d => d.Target == player && d.Amount == 50 && d.Result == HitResults.Status);
    }

    [Fact]
    public void On_struck_damage_and_status_ticks_trigger_no_on_struck()
    {
        var rig = Rig();
        var player = rig.AddPlayer(new GridCell(3, 2), Sheet());
        var bearer = rig.AddMonster(Dummy, new GridCell(4, 2));
        rig.Ticks();
        Use(rig, bearer, "skill.s_thorns", bearer);
        Use(rig, player, "skill.s_thorns", player);

        var events = BoltAt(rig, player, bearer);

        // The monster's thorns burn the player; the player's own thorns do not answer that.
        events.OfType<DamageDealt>().Select(d => (d.Source, d.Target, d.Result)).ShouldBe(
            new[] { (player, bearer, HitResults.Hit), (bearer, player, HitResults.Status) });

        var before = rig.Of<DamageDealt>().Count;
        Use(rig, player, "skill.s_burn", bearer);
        rig.TickUntil(() => rig.Of<DamageDealt>().Count > before, 20);
        rig.Ticks(2);
        rig.Of<DamageDealt>().Skip(before).ShouldAllBe(d => d.Source == player && d.Result == HitResults.Status);
    }

    [Fact]
    public void A_fully_absorbed_hit_still_landed_so_it_is_answered()
    {
        var rig = Rig();
        var player = rig.AddPlayer(new GridCell(3, 2), Sheet());
        var bearer = rig.AddMonster(Dummy, new GridCell(4, 2));
        rig.Ticks();
        Use(rig, bearer, "skill.s_thorns", bearer);
        Use(rig, bearer, "skill.s_shield", bearer);

        var events = BoltAt(rig, player, bearer);

        events.OfType<DamageDealt>().Select(d => (d.Target, d.Amount, d.Result)).ShouldBe(
            new[] { (bearer, 0, HitResults.Absorbed), (player, 50, HitResults.Status) });
    }

    // ---- kill credit and the EXP share ----------------------------------------------------------------------------------------------------

    [Fact]
    public void The_EXP_share_counts_the_HP_a_monster_really_lost()
    {
        var (rig, player, bearer, protector) = Trio();
        Use(rig, protector, "skill.s_shield", bearer);

        BoltAt(rig, player, bearer);                       // all of it soaked
        rig.Combat.DamageLog(bearer).ShouldBeEmpty();

        BoltAt(rig, player, bearer);                       // 50 soaked, 50 through
        rig.Combat.DamageLog(bearer).ShouldBe(new[] { (player, 50L) });

        Use(rig, protector, "skill.s_guard", bearer);
        BoltAt(rig, player, bearer);                       // 50 each
        rig.Combat.DamageLog(bearer).ShouldBe(new[] { (player, 100L) });
        rig.Combat.DamageLog(protector).ShouldBe(new[] { (player, 50L) });
    }

    [Fact]
    public void A_protector_killed_by_redirected_damage_is_the_attackers_kill()
    {
        var (rig, player, bearer, protector) = Trio();
        Use(rig, protector, "skill.s_full_guard", bearer);
        rig.Get(protector).Vitals!.Hp = 80;

        var events = BoltAt(rig, player, bearer);

        events.OfType<EntityDied>().Single().ShouldBe(new EntityDied(protector, player, EntityKind.Monster, Dummy.Id, new GridCell(5, 2)));
        events.OfType<MonsterKilled>().Single().Credited.ShouldBe(new[] { player });
        var exp = events.OfType<ExpGained>().Single();
        (exp.Player, exp.Monster, exp.Damage, exp.BaseExp).ShouldBe((player, protector, 80L, Dummy.BaseExp));
        rig.Hp(bearer).ShouldBe(1000);
        rig.Get(bearer).Dead.ShouldBeFalse();
    }

    [Fact]
    public void On_struck_damage_is_the_bearers_own_for_the_share()
    {
        var rig = Rig();
        var player = rig.AddPlayer(new GridCell(3, 2), Sheet());
        var monster = rig.AddMonster(Dummy, new GridCell(4, 2));
        rig.Ticks();
        Use(rig, player, "skill.s_thorns", player);

        Use(rig, monster, "skill.s_touch", player);

        rig.Of<DamageDealt>().Last().ShouldBe(new DamageDealt(player, monster, 50, HitResults.Status, 950));
        rig.Combat.DamageLog(monster).ShouldBe(new[] { (player, 50L) });
    }

    // ---- players as bearers and protectors ------------------------------------------------------------------------------------------------

    [Fact]
    public void A_player_is_shielded_guarded_and_saved_like_a_monster()
    {
        var rig = Rig();
        var bearer = rig.AddPlayer(new GridCell(2, 2), Sheet());
        var friend = rig.AddPlayer(new GridCell(3, 2), Sheet());
        var monster = rig.AddMonster(Dummy, new GridCell(5, 2));
        rig.Ticks();
        Use(rig, friend, "skill.s_layers", bearer);
        Use(rig, friend, "skill.s_guard", bearer);
        Use(rig, bearer, "skill.s_failover", bearer);
        rig.Get(bearer).Vitals!.Hp = 30;

        var events = BoltAt(rig, monster, bearer, level: 3);   // 300: 150 to the friend, 100 soaked, 50 against 30 HP

        events.OfType<DamageDealt>().ToList().ShouldBe(
            new[] { new DamageDealt(monster, friend, 150, HitResults.Redirected, 350), new DamageDealt(monster, bearer, 29, HitResults.Hit, 1, Skill: BoltSkill) });
        events.OfType<DeathPrevented>().Single().Entity.ShouldBe(bearer);
        rig.Hp(bearer).ShouldBe(1 + 75);   // 15% of 500
        rig.Of<EntityDied>().ShouldBeEmpty();
    }

    [Fact]
    public void A_protector_standing_in_a_safe_zone_takes_nothing()
    {
        var rig = Rig(safe: [new GridRect(0, 0, 3, 8)]);
        var friend = rig.AddPlayer(new GridCell(2, 2), Sheet());   // inside the zone
        var bearer = rig.AddPlayer(new GridCell(4, 2), Sheet());
        var monster = rig.AddMonster(Dummy, new GridCell(6, 2));
        rig.Ticks();
        Use(rig, friend, "skill.s_guard", bearer);

        var events = BoltAt(rig, monster, bearer);

        events.OfType<DamageDealt>().Single().ShouldBe(new DamageDealt(monster, bearer, 100, HitResults.Hit, 400, Skill: BoltSkill));
        events.OfType<DamageRedirected>().ShouldBeEmpty();
        rig.Hp(friend).ShouldBe(500);
    }

    [Fact]
    public void Nothing_changes_for_a_target_without_such_statuses()
    {
        var (rig, player, bearer, other) = Trio();
        Use(rig, other, "skill.s_thorns", other);   // a status that does not act in the intake

        var events = BoltAt(rig, player, other);

        events.OfType<DamageDealt>().Single().ShouldBe(new DamageDealt(player, other, 100, HitResults.Hit, 900, Skill: BoltSkill));
        rig.Get(other).Statuses!.Intakes.ShouldBeFalse();
        rig.Hp(bearer).ShouldBe(1000);
    }
}
