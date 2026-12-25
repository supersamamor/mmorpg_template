using Game.Server.Events;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Server.World.GroundZones;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Progression;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;
using static Game.Tests.Server.TriggerFixture;

namespace Game.Tests.Server;

/// <summary>
/// T-1008: ground zones on the server (the ground zone system deciding when a zone arms, who enters, when it ticks and ends; combat running
/// the lists through the one runner). Everything runs on the YAML of <see cref="TriggerFixture"/> (ZoneFixture.cs), which holds the zone
/// mechanics of the skills of the request: a hidden trap ("Ping Spike 999ms"), a burning barrier ("Firewall"), a supply crate ("Emergency
/// Restock"), a delayed blast ("Deploy on Friday"), a slow field ("Bulk Order Barrage") and a trap for whoever moves or casts ("Gap Analysis").
/// A cast asked for on tick N is resolved by combat on N+1, placed by the zone system on N+2, and what it does first runs on N+3.
/// </summary>
public class GroundZoneTests
{
    private const string Firewall = "skill.t_firewall";
    private const string PingSpike = "skill.t_ping_spike";
    private const string GapAnalysis = "skill.t_gap_analysis";
    private const string Restock = "skill.t_restock";
    private const string Deploy = "skill.t_deploy_friday";
    private const string BulkOrder = "skill.t_bulk_order";
    private const string Tripwire = "skill.t_tripwire";
    private const string Mine = "skill.t_mine";
    private const string Brand = "skill.t_brand";
    private const string Campfire = "skill.t_campfire";
    private const string OtherMapId = "map.other";

    private static readonly MonsterDef Dummy = TestCombat.Monster("monster.g_dummy", maxHp: 1_000_000, aspd: 0.001);
    private static readonly MonsterDef Weak = TestCombat.Monster("monster.g_weak", maxHp: 10, aspd: 0.001, baseExp: 30);

    private static CombatRig Rig(ZoneBalanceDef? zones = null, MapGrid? grid = null, MapGrid[]? moreMaps = null, ulong seed = 1, bool aoi = false) =>
        new(grid ?? TestCombat.Open(40, 12), [Dummy, Weak], TestCombat.Balance() with { Zones = zones ?? new ZoneBalanceDef() }, effects: Effects, seed: seed,
            content: Db, zones: true, moreMaps: moreMaps, aoi: aoi);

    private static MapGrid OtherMap() => MapGrid.Create(new MapGridFile
    {
        MapId = OtherMapId, Width = 8, Height = 8, Cells = Convert.ToBase64String(Enumerable.Repeat(CellFlagBits.Walkable, 64).ToArray()), Spawns = [],
    });

    private static StatSheet Sheet() => TestCombat.PlayerSheet(maxHp: 1000, hpRegen: 0, spRegen: 0, maxSp: 200);

    private static EntityId Player(CombatRig rig, int x, int y, params (string Skill, int Level)[] skills)
    {
        var id = rig.AddPlayer(new GridCell(x, y), Sheet());
        var state = rig.Progressions.GetOrCreate(id, () => new ProgressionRules(rig.Content.Balance, rig.Content.Progression).NewCharacter(rig.Content.Balance.NewCharacter.StartJobId));
        foreach (var (skill, level) in skills) state.Skills[skill] = level;
        return id;
    }

    private static EntityId Monster(CombatRig rig, int x, int y, MonsterDef? def = null) => rig.AddMonster(def ?? Dummy, new GridCell(x, y));

    private static void Move(CombatRig rig, EntityId id, int x, int y) => rig.Get(id).Cell = new GridCell(x, y);

    private static bool Has(CombatRig rig, EntityId id, string status) => rig.Get(id).Statuses?.Find(status) is not null;

    private static double Stat(CombatRig rig, EntityId id, string stat) => rig.Get(id).Stats!.Get(stat);

    /// <summary>Asks for a ground skill as the gateway or the monster AI would; combat resolves it on the tick after the next.</summary>
    private static void CastAt(CombatRig rig, EntityId caster, string skill, int x, int y, int level = 1) =>
        rig.Instance.Events.Publish(new SkillRequested(caster, skill, level, null, new GridCell(x, y), rig.Now));

    private static void CastOn(CombatRig rig, EntityId caster, string skill, EntityId? target, int level = 1) =>
        rig.Instance.Events.Publish(new SkillRequested(caster, skill, level, target, null, rig.Now));

    /// <summary>Casts and ticks until the zone lies there; returns its <see cref="ZonePlaced"/> with the tick it was raised on.</summary>
    private static (long Tick, ZonePlaced Event) Place(CombatRig rig, EntityId caster, string skill, int x, int y, int level = 1)
    {
        var before = rig.Of<ZonePlaced>().Count;
        CastAt(rig, caster, skill, x, y, level);
        rig.TickUntil(() => rig.Of<ZonePlaced>().Count > before, 10, "the zone is placed");
        rig.Of<SkillRefused>().ShouldBeEmpty();
        return rig.TimedOf<ZonePlaced>()[^1];
    }

    private static List<DamageDealt> Hits(CombatRig rig, EntityId target) => rig.Of<DamageDealt>().Where(d => d.Target == target).ToList();

    private static List<ZoneTriggered> Triggers(CombatRig rig, string phase) => rig.Of<ZoneTriggered>().Where(t => t.Phase == phase).ToList();

    private static CompiledZone ZoneOf(string skill)
    {
        Effects.TryGetSkill(skill, out var compiled).ShouldBeTrue();
        return compiled.Effects.OfType<CompiledZone>().Single();
    }

    // ---- the fixture is content a server accepts ----

    [Fact]
    public void The_zone_skills_of_the_request_are_valid_content()
    {
        Report.Errors.ShouldBeEmpty(string.Join("\n", Report.Issues));

        var trap = ZoneOf(PingSpike);
        (trap.Side, trap.Radius, trap.Zone.Hidden, trap.Zone.ArmDelayMs, trap.Zone.MaxTriggers, trap.OnEnter.Count, trap.OnTick.Count, trap.OnExpire.Count)
            .ShouldBe((ZoneSide.Enemies, 1, true, 500, 1, 2, 0, 0));
        var wall = ZoneOf(Firewall);
        (wall.Zone.TickIntervalMs, wall.OnTick.Count, wall.Zone.VfxAssetKey, wall.Friendly, wall.Filtered).ShouldBe((500, 1, "vfx.skill.buff", false, false));
        var crate = ZoneOf(Restock);
        (crate.Side, crate.Friendly, crate.Zone.MaxTriggers, crate.OnEnter.Count).ShouldBe((ZoneSide.Allies, true, 3, 3));
        var blast = ZoneOf(Deploy);
        (blast.OnEnter.Count, blast.OnTick.Count, blast.OnExpire.Count, blast.Radius).ShouldBe((0, 0, 1, 2));
        var gap = ZoneOf(GapAnalysis);
        (gap.Zone.OnlyMoving, gap.Zone.OnlyCasting, gap.Filtered).ShouldBe((true, true, true));
        Effects.HasZoneFilters.ShouldBeTrue();
        EffectLibrary.Empty.HasZoneFilters.ShouldBeFalse();
    }

    [Fact]
    public void A_zone_a_chain_and_a_random_never_reach_the_client_bundle()
    {
        var json = System.Text.Encoding.UTF8.GetString(Game.Content.ClientExport.ClientBundleExporter.Export(Db).FileBytes);

        json.ShouldContain(PingSpike);   // the skill is there, as a name and a target
        foreach (var secret in new[] { "on_enter", "on_tick", "on_expire", "max_triggers", "hidden", "arm_delay", "only_moving", "only_casting", "tick_interval", "falloff", "jumps" })
            json.ShouldNotContain(secret);
    }

    // ---- Ping Spike 999ms: a hidden trap ----

    [Fact]
    public void A_trap_arms_after_its_delay_takes_whoever_is_inside_then_and_is_spent_after_its_one_trigger()
    {
        var rig = Rig();
        var caster = Player(rig, 2, 2);
        var inside = Monster(rig, 8, 2);
        rig.Ticks();

        var placed = Place(rig, caster, PingSpike, 8, 3);

        placed.Event.ShouldBe(new ZonePlaced(1, caster, true, new GridCell(8, 3), 1, GroundZoneSides.Enemies, true, placed.Event.ArmsAtMs, placed.Event.ArmsAtMs + 20000, null)
            { CasterSide = 1 });   // T-1081: the players' side outside a team fight
        rig.Zones.Count.ShouldBe(1);
        rig.Ticks(3);
        rig.Of<ZoneArmed>().ShouldBeEmpty();           // 500 ms: five ticks
        rig.Of<ZoneTriggered>().ShouldBeEmpty();       // it stands in it, and nothing happens yet
        Has(rig, inside, Rooted).ShouldBeFalse();

        rig.TickUntil(() => Has(rig, inside, Rooted), 10, "the trap goes off");

        var armed = rig.TimedOf<ZoneArmed>().Single();
        (armed.Tick - placed.Tick).ShouldBe(5);
        armed.Event.ZoneId.ShouldBe(1);
        Has(rig, inside, Lag).ShouldBeTrue();
        rig.Get(inside).CannotMove.ShouldBeTrue();
        var fired = rig.TimedOf<ZoneTriggered>().Single();
        fired.Tick.ShouldBe(armed.Tick);               // inside when it armed
        (fired.Event.Phase, fired.Event.Target, fired.Event.Caster, fired.Event.Center, fired.Event.Level).ShouldBe((GroundZonePhases.Enter, inside, caster, new GridCell(8, 3), 1));
        rig.TimedOf<ZoneEnded>().Single().ShouldBe((armed.Tick, new ZoneEnded(1, GroundZoneEndReasons.Spent)));
        rig.Zones.Count.ShouldBe(0);
        rig.Of<StatusApplied>().Where(s => s.Target == inside).ShouldAllBe(s => s.Caster == caster);   // the caster is the applier

        var late = Monster(rig, 8, 4);                 // the trap is gone: the next one walks free
        rig.Ticks(10);
        Has(rig, late, Rooted).ShouldBeFalse();
        rig.Of<ZoneTriggered>().Count.ShouldBe(1);
    }

    // ---- entering ----

    [Fact]
    public void On_enter_fires_once_per_stay_and_again_after_leaving_and_coming_back()
    {
        var rig = Rig();
        var caster = Player(rig, 2, 2);
        var walker = Monster(rig, 20, 8);
        var bystander = Monster(rig, 11, 2);   // two cells from the zone's cell: outside radius 1
        rig.Ticks();
        Place(rig, caster, Tripwire, 8, 2);
        rig.Ticks(5);
        rig.Of<ZoneTriggered>().ShouldBeEmpty();

        Move(rig, walker, 9, 3);               // the corner of the square
        rig.Ticks(5);
        Hits(rig, walker).ShouldBe([new DamageDealt(caster, walker, 5, HitResults.Status, 1_000_000 - 5)]);

        rig.Ticks(30);                         // it stays: nothing more
        Move(rig, walker, 8, 2);               // and moves about inside
        rig.Ticks(10);
        Hits(rig, walker).Count.ShouldBe(1);

        Move(rig, walker, 10, 2);              // out
        rig.Ticks(5);
        Move(rig, walker, 7, 1);               // and in again
        rig.Ticks(5);

        Hits(rig, walker).Count.ShouldBe(2);
        Triggers(rig, GroundZonePhases.Enter).Select(t => t.Target).ShouldBe([walker, walker]);
        Hits(rig, bystander).ShouldBeEmpty();
        rig.Zones.Count.ShouldBe(1);           // no max_triggers: it lies there until its time is up
        rig.Of<AreaApplied>().ShouldBeEmpty();
    }

    [Fact]
    public void A_dead_entity_and_one_out_of_sight_are_not_inside()
    {
        var grid = TestCombat.Grid(["............", "............", "......#.....", "............", "............"]);
        var rig = Rig(grid: grid);
        var caster = Player(rig, 2, 2);
        var behindWall = Monster(rig, 7, 2);   // two cells from (5, 2), the wall between
        var inSight = Monster(rig, 5, 4);
        var corpse = Monster(rig, 4, 2);
        rig.Ticks();
        rig.Get(corpse).Dead = true;

        CastAt(rig, caster, BulkOrder, 5, 2);  // radius 2
        rig.Ticks(8);

        Has(rig, inSight, Chill).ShouldBeTrue();
        Has(rig, behindWall, Chill).ShouldBeFalse();
        Has(rig, corpse, Chill).ShouldBeFalse();
        Triggers(rig, GroundZonePhases.Enter).Select(t => t.Target).ShouldBe([inSight]);
    }

    // ---- Firewall: a burning barrier ----

    [Theory]
    [InlineData(1, 4)]
    [InlineData(3, 6)]
    public void A_barrier_burns_whoever_stands_in_it_every_interval_until_its_time_is_up(int level, int burn)
    {
        var rig = Rig();
        var caster = Player(rig, 2, 2);
        var center = Monster(rig, 8, 2);
        var edge = Monster(rig, 9, 3);
        var outside = Monster(rig, 10, 2);
        rig.Ticks();

        var placed = Place(rig, caster, Firewall, 8, 2, level);
        placed.Event.VfxAssetKey.ShouldBe("vfx.skill.buff");
        placed.Event.Hidden.ShouldBeFalse();
        rig.TickUntil(() => rig.Of<ZoneEnded>().Count == 1, 40, "the barrier ends");
        rig.Ticks(3);

        // 2000 ms, every 500 ms: at 500, 1000, 1500 and at the end, 2000.
        var ticks = rig.TimedOf<ZoneTriggered>().Where(t => t.Event.Target == center).ToList();
        ticks.Select(t => t.Tick - placed.Tick).ShouldBe([5, 10, 15, 20]);
        ticks.ShouldAllBe(t => t.Event.Phase == GroundZonePhases.Tick && t.Event.Level == level);
        Hits(rig, center).Select(d => (d.Source, d.Amount, d.Result)).ShouldBe(Enumerable.Repeat((caster, burn, HitResults.Status), 4));
        Hits(rig, edge).Count.ShouldBe(4);
        Hits(rig, outside).ShouldBeEmpty();
        rig.TimedOf<ZoneEnded>().Single().ShouldBe((placed.Tick + 20, new ZoneEnded(1, GroundZoneEndReasons.Expired)));
        Triggers(rig, GroundZonePhases.Expire).ShouldBeEmpty();   // it has no on_expire
        Triggers(rig, GroundZonePhases.Enter).ShouldBeEmpty();
        rig.Combat.ZoneRuns.ShouldBe(8);
    }

    [Fact]
    public void Zone_damage_is_credited_to_its_caster_as_a_status_tick_is()
    {
        var rig = Rig();
        var caster = Player(rig, 2, 2);
        var prey = Monster(rig, 8, 2, Weak);   // 10 HP: the third burn of 4 kills it
        rig.Ticks();

        Place(rig, caster, Firewall, 8, 2);
        rig.TickUntil(() => rig.Get(prey).Dead, 40, "the barrier kills");
        rig.Ticks(2);

        var died = rig.Of<EntityDied>().Single();
        (died.Entity, died.Killer).ShouldBe((prey, (EntityId?)caster));
        var exp = rig.Of<ExpGained>().Single();
        (exp.Player, exp.Monster, exp.BaseExp).ShouldBe((caster, prey, 30L));
        Hits(rig, prey).Count.ShouldBe(3);     // the dead are not burned again
    }

    // ---- Emergency Restock: a crate for the caster's side ----

    [Fact]
    public void A_crate_serves_its_casters_side_once_each_in_entity_order_and_is_gone_after_its_helpings()
    {
        var rig = Rig();
        var caster = Player(rig, 2, 2);
        var first = Player(rig, 8, 2);
        var second = Player(rig, 9, 2);
        var third = Player(rig, 7, 3);
        var fourth = Player(rig, 8, 3);
        var monster = Monster(rig, 8, 1);
        rig.Ticks();
        foreach (var id in new[] { first, second, third, fourth })
        {
            rig.Get(id).Vitals!.Hp = 100;
            rig.Get(id).Vitals!.Sp = 0;
        }
        var atk = Stat(rig, first, DerivedStats.Atk);

        var placed = Place(rig, caster, Restock, 8, 2);
        rig.Ticks(4);

        (placed.Event.Side, placed.Event.TargetsPlayerSide).ShouldBe((GroundZoneSides.Allies, true));
        Triggers(rig, GroundZonePhases.Enter).Select(t => t.Target).ShouldBe([first, second, third]);   // three helpings, by entity id
        foreach (var id in new[] { first, second, third })
        {
            (rig.Get(id).Vitals!.Hp, rig.Get(id).Vitals!.Sp).ShouldBe((150, 20));
            Has(rig, id, Restocked).ShouldBeTrue();
        }
        Stat(rig, first, DerivedStats.Atk).ShouldBe(atk + 7);
        (rig.Get(fourth).Vitals!.Hp, rig.Get(fourth).Vitals!.Sp, Has(rig, fourth, Restocked)).ShouldBe((100, 0, false));
        rig.Of<HpRestored>().ShouldNotContain(h => h.Target == monster);                               // the other side gets nothing
        rig.Of<ZoneEnded>().Single().Reason.ShouldBe(GroundZoneEndReasons.Spent);
    }

    // ---- Deploy on Friday: a delayed blast ----

    [Fact]
    public void A_delayed_blast_does_nothing_until_its_time_is_up_then_hits_whoever_is_inside_then()
    {
        var rig = Rig();
        var caster = Player(rig, 2, 2);
        var center = Monster(rig, 8, 5);
        var corner = Monster(rig, 10, 7);
        var outside = Monster(rig, 11, 5);
        var leaves = Monster(rig, 9, 5);
        var arrives = Monster(rig, 20, 5);
        rig.Ticks();

        var placed = Place(rig, caster, Deploy, 8, 5, level: 2);
        rig.Ticks(20);
        rig.Of<DamageDealt>().ShouldBeEmpty();    // two seconds in: only the warning lies there
        rig.Of<ZoneTriggered>().ShouldBeEmpty();
        Move(rig, leaves, 20, 6);
        Move(rig, arrives, 7, 5);
        rig.TickUntil(() => rig.Of<ZoneEnded>().Count == 1, 20, "the blast");
        rig.Ticks(2);

        var blast = rig.TimedOf<ZoneTriggered>().Single();
        (blast.Tick - placed.Tick, blast.Event.Phase, blast.Event.Target).ShouldBe((30, GroundZonePhases.Expire, (EntityId?)null));
        rig.Of<ZoneEnded>().Single().ShouldBe(new ZoneEnded(1, GroundZoneEndReasons.Expired));
        // As an area of radius 2: by distance from the zone's cell, then entity id; 40 per level.
        rig.Of<DamageDealt>().Select(d => (d.Target, d.Amount, d.Result)).ShouldBe(
            [(center, 2 * DeployDamage, HitResults.Status), (arrives, 2 * DeployDamage, HitResults.Status), (corner, 2 * DeployDamage, HitResults.Status)]);
        Hits(rig, outside).ShouldBeEmpty();
        Hits(rig, leaves).ShouldBeEmpty();
        rig.Of<AreaApplied>().ShouldBeEmpty();    // the zone's own events say it
    }

    // ---- Bulk Order Barrage: the throw, and a field that slows ----

    [Fact]
    public void A_slow_field_keeps_its_slow_on_whoever_stands_in_it_and_lets_go_soon_after_they_leave()
    {
        var rig = Rig();
        var caster = Player(rig, 2, 2);
        var slowed = Monster(rig, 8, 2);
        rig.Ticks();

        CastAt(rig, caster, BulkOrder, 8, 2);
        rig.TickUntil(() => Has(rig, slowed, Chill), 10, "the field slows");

        Hits(rig, slowed).Select(d => (d.Amount, d.Result)).ShouldBe([(10, HitResults.Hit)]);   // the throw itself: an area, at once
        for (var i = 0; i < 15; i++)   // the slow lasts 800 ms and the field renews it every 500
        {
            rig.Ticks();
            Has(rig, slowed, Chill).ShouldBeTrue();
        }

        Move(rig, slowed, 20, 8);
        rig.Ticks(12);

        Has(rig, slowed, Chill).ShouldBeFalse();
        rig.Of<StatusExpired>().ShouldContain(new StatusExpired(slowed, Chill));
    }

    // ---- Gap Analysis: only who moves or casts ----

    [Fact]
    public void A_filtered_zone_leaves_who_stands_still_alone_and_takes_who_starts_to_walk()
    {
        var rig = Rig();
        var caster = Player(rig, 2, 2);
        var monster = Monster(rig, 10, 5);
        rig.Ticks();

        Place(rig, caster, GapAnalysis, 10, 5);
        rig.Ticks(20);
        Has(rig, monster, Stunned).ShouldBeFalse();   // inside for two seconds, standing still
        rig.Of<ZoneTriggered>().ShouldBeEmpty();

        rig.Send(new MoveTo(monster, new GridCell(12, 5)));
        rig.TickUntil(() => Has(rig, monster, Stunned), 10, "walking sets it off");

        Triggers(rig, GroundZonePhases.Enter).Select(t => t.Target).ShouldBe([monster]);
        rig.Get(monster).CannotMove.ShouldBeTrue();
        rig.Ticks(40);                                // the stun ran out; it fired once in this stay
        rig.Of<ZoneTriggered>().Count.ShouldBe(1);
    }

    [Fact]
    public void A_filtered_zone_takes_who_starts_a_cast_with_a_cast_time()
    {
        var rig = Rig();
        var player = Player(rig, 10, 5, ("skill.t_slow_bolt", 1));
        var monster = Monster(rig, 14, 5);
        rig.Ticks();

        CastAt(rig, monster, GapAnalysis, 10, 5);     // a monster's zone: its enemies are the players
        rig.TickUntil(() => rig.Of<ZonePlaced>().Count == 1, 10, "the zone is placed");
        rig.Ticks(10);
        Has(rig, player, Stunned).ShouldBeFalse();

        rig.Send(new UseSkill(player, "skill.t_slow_bolt", 0, monster, null));   // two seconds of cast time
        rig.TickUntil(() => Has(rig, player, Stunned), 10, "casting sets it off");

        rig.Of<SkillCastStarted>().Single().Caster.ShouldBe(player);
        Triggers(rig, GroundZonePhases.Enter).Select(t => (t.Target, t.Caster)).ShouldBe([(player, monster)]);
        rig.Ticks(5);
        rig.Of<SkillCastEnded>().Single().Result.ShouldBe(Game.Shared.Protocol.CastResults.Interrupted);   // the stun ended the cast
        Hits(rig, monster).ShouldBeEmpty();
    }

    // ---- where a zone lies ----

    [Fact]
    public void A_zone_of_a_skill_aimed_at_an_entity_lies_under_its_target_and_one_of_a_self_skill_under_its_caster()
    {
        var rig = Rig();
        var caster = Player(rig, 2, 2);
        var friend = Player(rig, 4, 3);
        var target = Monster(rig, 9, 6);
        var near = Monster(rig, 3, 3);
        rig.Ticks();
        rig.Get(caster).Vitals!.Hp = 500;
        rig.Get(friend).Vitals!.Hp = 500;

        CastOn(rig, caster, Brand, target);
        CastOn(rig, caster, Campfire, null, level: 3);
        rig.TickUntil(() => rig.Of<ZoneEnded>().Count == 2, 60, "both end");
        rig.Ticks(2);

        var placed = rig.Of<ZonePlaced>();
        placed.Select(p => (p.Center, p.Radius, p.Side, p.EndsAtMs - p.ArmsAtMs)).ShouldBe(
            [(new GridCell(9, 6), 0, GroundZoneSides.Enemies, 1000L), (new GridCell(2, 2), 2, GroundZoneSides.Allies, 3000L)]);   // level * 1000
        Hits(rig, target).Select(d => d.Amount).ShouldBe([2, 2, 2, 2, 2]);   // 1000 ms, every 200
        // The campfire: six ticks of 6 for the caster and its friend two cells away, nothing for the monster next to them.
        (rig.Get(caster).Vitals!.Hp, rig.Get(friend).Vitals!.Hp).ShouldBe((536, 536));
        rig.Of<HpRestored>().ShouldNotContain(h => h.Target == near);
        Hits(rig, near).ShouldBeEmpty();
    }

    [Fact]
    public void A_mine_runs_an_area_around_whoever_steps_on_it()
    {
        var rig = Rig();
        var caster = Player(rig, 2, 2);
        var stepper = Monster(rig, 20, 8);
        var neighbour = Monster(rig, 10, 4);   // two cells from the mine: not on it, but within the area
        var far = Monster(rig, 12, 2);
        rig.Ticks();
        Place(rig, caster, Mine, 8, 2);
        rig.Ticks(5);
        rig.Of<DamageDealt>().ShouldBeEmpty();

        Move(rig, stepper, 8, 2);
        rig.Ticks(5);

        rig.Of<DamageDealt>().Select(d => (d.Target, d.Amount)).ShouldBe([(stepper, 9), (neighbour, 9)]);
        Hits(rig, far).ShouldBeEmpty();
        rig.Of<AreaApplied>().Single().ShouldBe(new AreaApplied(caster, new GridCell(8, 2), 2, 2));   // the area inside on_enter is an area like any
        rig.Of<ZoneEnded>().Single().Reason.ShouldBe(GroundZoneEndReasons.Spent);
    }

    // ---- caps ----

    [Fact]
    public void Past_a_cap_the_oldest_zone_goes_first_the_casters_own_then_the_instances()
    {
        var rig = Rig(new ZoneBalanceDef { MaxPerCaster = 2, MaxPerInstance = 3 });
        var a = Player(rig, 2, 2);
        var b = Player(rig, 2, 4);
        rig.Ticks();

        Place(rig, a, Tripwire, 6, 2).Event.ZoneId.ShouldBe(1);
        Place(rig, a, Tripwire, 9, 2).Event.ZoneId.ShouldBe(2);
        rig.Of<ZoneEnded>().ShouldBeEmpty();
        Place(rig, a, Tripwire, 12, 2).Event.ZoneId.ShouldBe(3);   // a third of the same caster

        rig.Ticks();
        rig.Of<ZoneEnded>().ShouldBe([new ZoneEnded(1, GroundZoneEndReasons.Replaced)]);
        (rig.Zones.Count, rig.Zones.CountOf(a)).ShouldBe((2, 2));

        Place(rig, b, Tripwire, 6, 6).Event.ZoneId.ShouldBe(4);    // the instance holds three
        rig.Ticks();
        rig.Of<ZoneEnded>().Count.ShouldBe(1);
        Place(rig, b, Tripwire, 9, 6).Event.ZoneId.ShouldBe(5);    // a fourth: the instance's oldest goes, whoever placed it

        rig.Ticks();
        rig.Of<ZoneEnded>().ShouldBe([new ZoneEnded(1, GroundZoneEndReasons.Replaced), new ZoneEnded(2, GroundZoneEndReasons.Replaced)]);
        (rig.Zones.Count, rig.Zones.CountOf(a), rig.Zones.CountOf(b)).ShouldBe((3, 1, 2));
        (rig.Zones.Placed, rig.Zones.Ended).ShouldBe((5, 2));

        var walker = Monster(rig, 6, 2);   // where zone 1 lay: nothing there any more
        rig.Ticks(6);
        Hits(rig, walker).ShouldBeEmpty();
    }

    [Fact]
    public void A_duration_over_the_cap_is_clamped_when_the_zone_is_placed()
    {
        var rig = Rig(new ZoneBalanceDef { MaxDurationMs = 400 });
        var caster = Player(rig, 2, 2);
        rig.Ticks();

        CastOn(rig, caster, Campfire, null, level: 5);   // 5000 ms as written
        rig.TickUntil(() => rig.Of<ZonePlaced>().Count == 1, 10, "the zone is placed");

        var placed = rig.Of<ZonePlaced>().Single();
        (placed.EndsAtMs - placed.ArmsAtMs).ShouldBe(400);
        rig.Ticks(5);
        rig.Of<ZoneEnded>().Single().Reason.ShouldBe(GroundZoneEndReasons.Expired);
    }

    // ---- the caster ----

    [Fact]
    public void A_zone_outlives_its_casters_death_and_still_credits_it()
    {
        var rig = Rig();
        var caster = Player(rig, 2, 2);
        var prey = Monster(rig, 8, 2, Weak);
        var sturdy = Monster(rig, 9, 2);
        rig.Ticks();
        Place(rig, caster, Firewall, 8, 2);

        rig.Get(caster).Dead = true;   // it dies before the first burn, and lies there
        rig.TickUntil(() => rig.Of<ZoneEnded>().Count == 1, 40, "the barrier ends");
        rig.Ticks(3);

        rig.Of<ZoneEnded>().Single().Reason.ShouldBe(GroundZoneEndReasons.Expired);   // its full time
        Hits(rig, sturdy).Select(d => (d.Source, d.Amount)).ShouldBe(Enumerable.Repeat((caster, FirewallBurn), 4));
        rig.Of<EntityDied>().Single().Killer.ShouldBe(caster);
        rig.Of<ExpGained>().Single().Player.ShouldBe(caster);
        rig.Get(prey).Dead.ShouldBeTrue();
    }

    [Fact]
    public void A_zone_ends_when_its_caster_leaves_the_map_instance()
    {
        var rig = Rig(moreMaps: [OtherMap()]);
        var player = Player(rig, 2, 2);
        var summoner = Monster(rig, 4, 6);
        var victim = Monster(rig, 8, 2);
        var bystander = Player(rig, 8, 6);
        rig.Ticks();
        Place(rig, player, Firewall, 8, 2);
        Place(rig, summoner, Tripwire, 20, 6);
        rig.Zones.Count.ShouldBe(2);
        var burns = Hits(rig, victim).Count;

        rig.World.Warp(player, OtherMapId, new GridCell(1, 1)).ShouldBeTrue();
        rig.World.Despawn(summoner).ShouldBeTrue();
        rig.Ticks(3);

        rig.Of<ZoneEnded>().ShouldBe([new ZoneEnded(1, GroundZoneEndReasons.CasterGone), new ZoneEnded(2, GroundZoneEndReasons.CasterGone)]);
        rig.Zones.Count.ShouldBe(0);
        Move(rig, bystander, 20, 6);
        rig.Ticks(20);
        Hits(rig, victim).Count.ShouldBeLessThanOrEqualTo(burns + 1);   // at most the burn that was already decided
        Hits(rig, bystander).ShouldBeEmpty();
        Triggers(rig, GroundZonePhases.Expire).ShouldBeEmpty();
    }

    [Fact]
    public void A_same_map_warp_of_the_caster_keeps_its_zones()
    {
        var rig = Rig();
        var caster = Player(rig, 2, 2);
        rig.Ticks();
        Place(rig, caster, Tripwire, 8, 2);

        rig.World.Warp(caster, TestCombat.MapId, new GridCell(30, 10)).ShouldBeTrue();
        rig.Ticks(5);

        rig.Zones.Count.ShouldBe(1);
        rig.Of<ZoneEnded>().ShouldBeEmpty();
    }

    // ---- the map instance ----

    [Fact]
    public void A_zone_belongs_to_its_map_instance_and_a_content_reload_drops_it()
    {
        var rig = Rig(moreMaps: [OtherMap()]);
        var caster = Player(rig, 2, 2);
        var walker = Monster(rig, 20, 8);
        var elsewhere = rig.World.Spawn(EntityKind.Monster, OtherMapId, new GridCell(2, 2), Directions.S, e => e.Stats = rig.Catalog.CreateStats(Dummy));
        rig.Ticks();
        Place(rig, caster, Tripwire, 2, 2);   // the same cell as the monster on the other map
        var other = rig.World.GetInstance(OtherMapId);
        for (var i = 0; i < 10; i++) other.Tick();

        other.Systems.OfType<GroundZoneSystem>().Single().Count.ShouldBe(0);   // each instance has its own zones
        other.TryGetEntity(elsewhere, out var untouched).ShouldBeTrue();
        untouched.Vitals!.Hp.ShouldBe(1_000_000);
        rig.Zones.Count.ShouldBe(1);

        rig.Zones.Reload(Game.Server.World.Reload.ServerContent.Build(Db));     // the instance takes new content: its zones go with the old

        rig.Zones.Count.ShouldBe(0);
        Move(rig, walker, 2, 3);
        rig.Ticks(6);
        Hits(rig, walker).ShouldBeEmpty();
        rig.Of<ZoneEnded>().ShouldBeEmpty();   // dropped, not ended: nobody was there to tell
    }

    // ---- safe zones ----

    [Fact]
    public void A_hostile_zone_never_acts_on_a_player_standing_in_a_safe_zone()
    {
        var rig = Rig(grid: TestCombat.Open(40, 12, safe: [new GridRect(0, 0, 9, 12)]));   // x 0..8 is safe
        var safe = Player(rig, 8, 5);
        var open = Player(rig, 10, 5);
        var monster = Monster(rig, 14, 5);
        var guard = Monster(rig, 8, 6);      // a monster in the safe zone is nobody's concern
        var ranger = Player(rig, 12, 9);
        rig.Ticks();

        CastAt(rig, monster, Tripwire, 9, 5);                 // radius 1: x 8..10
        CastAt(rig, monster, Deploy, 9, 5);                   // radius 2, three seconds
        CastAt(rig, ranger, Tripwire, 8, 7);                  // a player's zone, inside the safe zone
        rig.TickUntil(() => rig.Of<ZoneEnded>().Count == 1, 60, "the blast");
        rig.Ticks(3);

        Hits(rig, safe).ShouldBeEmpty();
        Hits(rig, open).Select(d => (d.Source, d.Amount)).ShouldBe([(monster, 5), (monster, DeployDamage)]);
        Hits(rig, guard).Select(d => (d.Source, d.Amount)).ShouldBe([(ranger, 5)]);

        Move(rig, safe, 9, 5);                                 // one step out of the safe zone, still in the tripwire
        rig.Ticks(5);
        Hits(rig, safe).Select(d => d.Amount).ShouldBe([5]);
    }

    [Fact]
    public void Combat_drops_what_a_zone_decided_for_a_player_who_stepped_into_a_safe_zone_meanwhile()
    {
        var rig = Rig(grid: TestCombat.Open(40, 12, safe: [new GridRect(0, 0, 9, 12)]));
        var player = Player(rig, 8, 5);
        var ally = Monster(rig, 12, 5);
        var monster = Monster(rig, 14, 5);
        rig.Ticks();
        var zone = ZoneOf(Tripwire);
        IGameEvent Decided(EntityId target) => new ZoneTriggered(7, GroundZonePhases.Enter, monster, target, zone, new GridCell(9, 5), 1);

        rig.Instance.Events.Publish(Decided(player));   // in the safe zone by the time combat runs it
        rig.Instance.Events.Publish(Decided(ally));     // the caster's own side: not what an enemies zone acts on
        rig.Ticks(3);
        rig.Of<DamageDealt>().ShouldBeEmpty();
        rig.Combat.ZoneRuns.ShouldBe(0);

        Move(rig, player, 9, 5);
        rig.Instance.Events.Publish(Decided(player));
        rig.Ticks(3);
        Hits(rig, player).Select(d => d.Amount).ShouldBe([5]);
        rig.Combat.ZoneRuns.ShouldBe(1);
    }

    // ---- hidden zones (hard rule 11) ----

    [Fact]
    public void A_hidden_zone_may_be_shown_only_to_the_side_it_does_not_act_on()
    {
        static ZonePlaced Zone(bool casterOnPlayerSide, string side, bool hidden) =>
            new(1, new EntityId(1), casterOnPlayerSide, new GridCell(3, 3), 1, side, hidden, 0, 1000, null);

        // A player's trap acts on monsters: players may see it, the monsters' side may not.
        var playersTrap = Zone(true, GroundZoneSides.Enemies, hidden: true);
        (playersTrap.TargetsPlayerSide, playersTrap.MayBeShownTo(true), playersTrap.MayBeShownTo(false)).ShouldBe((false, true, false));
        // A monster's trap acts on players: no player may be told.
        var monstersTrap = Zone(false, GroundZoneSides.Enemies, hidden: true);
        (monstersTrap.TargetsPlayerSide, monstersTrap.MayBeShownTo(true), monstersTrap.MayBeShownTo(false)).ShouldBe((true, false, true));
        // Hidden and for the caster's own side: hidden from that side.
        var playersCache = Zone(true, GroundZoneSides.Allies, hidden: true);
        (playersCache.TargetsPlayerSide, playersCache.MayBeShownTo(true), playersCache.MayBeShownTo(false)).ShouldBe((true, false, true));
        // Not hidden: everybody.
        foreach (var side in GroundZoneSides.All.Ordered)
        foreach (var casterOnPlayerSide in new[] { true, false })
        {
            var open = Zone(casterOnPlayerSide, side, hidden: false);
            (open.MayBeShownTo(true), open.MayBeShownTo(false)).ShouldBe((true, true));
        }
    }

    [Fact]
    public void A_hidden_zone_aimed_at_players_reaches_no_observer_before_or_after_it_goes_off()
    {
        var rig = Rig(aoi: true);
        var player = Player(rig, 8, 5);
        var monster = Monster(rig, 9, 6);
        rig.Ticks();
        var sink = new RecordingSink();
        rig.Get(player).View = sink;
        rig.Ticks(2);
        var entities = rig.Instance.Entities.Count;

        CastAt(rig, monster, PingSpike, 8, 5);   // a monster's hidden trap under the player
        rig.TickUntil(() => Has(rig, player, Rooted), 20, "the trap goes off");
        rig.Ticks(5);

        var placed = rig.Of<ZonePlaced>().Single();
        (placed.Hidden, placed.TargetsPlayerSide, placed.MayBeShownTo(observerOnPlayerSide: true)).ShouldBe((true, true, false));
        // A ground zone is no entity: the AOI, which is all an observer is told of the map, never has one to send.
        rig.Instance.Entities.Count.ShouldBe(entities);
        rig.Instance.Entities.ShouldAllBe(e => e.Kind == EntityKind.Player || e.Kind == EntityKind.Monster);
        var known = new[] { player, monster };
        sink.Snapshots.SelectMany(s => s.Entities).ShouldAllBe(v => known.Contains(v.Id));
        sink.Deltas.SelectMany(d => d.Appeared).ShouldAllBe(v => known.Contains(v.Id));
        sink.Deltas.SelectMany(d => d.Changed).ShouldAllBe(c => known.Contains(c.View.Id));
        sink.Deltas.ShouldAllBe(d => d.Hits == null || d.Hits.Count == 0);   // the trap dealt no damage, so nothing points at its cell
        string.Join("\n", sink.Detailed()).ShouldNotContain("zone", Case.Insensitive);
        // T-1081: zones are shown now, but a hidden one is never kept by the AOI, so no snapshot or delta carries it.
        sink.Snapshots.SelectMany(s => s.Zones!).ShouldBeEmpty();
        sink.Deltas.SelectMany(d => d.Zones!).ShouldBeEmpty();
        sink.Deltas.SelectMany(d => d.ZonesGone!).ShouldBeEmpty();
    }

    [Fact]
    public void Only_the_aoi_hears_ground_zones_and_never_what_they_do()
    {
        // The tripwire (T-1008, narrowed by T-1081 when zones were wired to the client): the AOI alone hears where a zone lies (ZonePlaced, ZoneEnded) and
        // drops a hidden one; the gateway, the view writer and the wire protocol only see the AOI's ZoneView. Nothing that talks to a client touches what a
        // zone does (its compiled effects, its triggers, the request), so no effect, number or hidden trap can leak (hard rule 11).
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Game.sln"))) root = root.Parent;
        root.ShouldNotBeNull();
        string[] wire = ["src/Game.Server/Net", "src/Game.Shared/Protocol"];
        string[] everyTerm = [nameof(ZonePlaced), nameof(ZoneArmed), nameof(ZoneTriggered), nameof(ZoneEnded), nameof(ZoneRequested), "GroundZone", nameof(CompiledZone)];
        string[] whatZonesDo = [nameof(ZoneArmed), nameof(ZoneTriggered), nameof(ZoneRequested), nameof(CompiledZone)];

        var wireFiles = wire.SelectMany(f => Directory.GetFiles(Path.Combine(root.FullName, f), "*.cs", SearchOption.AllDirectories)).ToList();
        var aoiFiles = Directory.GetFiles(Path.Combine(root.FullName, "src/Game.Server/World/Aoi"), "*.cs", SearchOption.AllDirectories);

        wireFiles.Count.ShouldBeGreaterThan(10);
        foreach (var file in wireFiles)
        {
            var text = File.ReadAllText(file);
            foreach (var term in everyTerm) text.ShouldNotContain(term, customMessage: $"{file} mentions {term}");
        }
        foreach (var file in aoiFiles)
        {
            var text = File.ReadAllText(file);
            foreach (var term in whatZonesDo) text.ShouldNotContain(term, customMessage: $"{file} mentions {term}");
        }
        File.ReadAllText(Path.Combine(root.FullName, "src/Game.Server/World/Aoi/AoiSystem.cs")).ShouldContain("if (e.Hidden) return;");
    }

    // ---- order and determinism ----

    private static string Story(ulong seed)
    {
        var rig = Rig(seed: seed);
        var caster = Player(rig, 2, 2);
        var c = Monster(rig, 9, 3);
        var b = Monster(rig, 8, 2);
        var a = Monster(rig, 7, 1);
        rig.Ticks();
        CastAt(rig, caster, Tripwire, 8, 2);
        CastAt(rig, caster, Firewall, 8, 2);
        CastAt(rig, caster, Deploy, 8, 2);
        rig.Ticks(12);
        Move(rig, a, 20, 2);
        rig.Ticks(30);
        return string.Join("\n", rig.Events.Where(e => e.Event is ZonePlaced or ZoneArmed or ZoneTriggered or ZoneEnded or DamageDealt)
            .Select(e => e.Event is ZoneTriggered t ? $"{e.Tick} trigger {t.ZoneId} {t.Phase} {t.Target}" : $"{e.Tick} {e.Event}"));
    }

    [Fact]
    public void Zones_act_in_the_order_they_were_placed_on_entities_by_id_and_the_same_way_every_run()
    {
        var story = Story(1);

        Story(1).ShouldBe(story);
        Story(99).ShouldBe(story);   // no random number is drawn: fixed amounts, no chance
        var lines = story.Split('\n');
        // The tripwire (zone 1) takes the three monsters in entity id order, whatever order they stand in.
        lines.Where(l => l.Contains("trigger 1 enter")).Select(l => l[(l.LastIndexOf(' ') + 1)..]).ShouldBe(["#2", "#3", "#4"]);
        // On a tick where the barrier (zone 2) burns, its three come in the same order.
        lines.Where(l => l.Contains("trigger 2 tick")).Take(3).Select(l => l[(l.LastIndexOf(' ') + 1)..]).ShouldBe(["#2", "#3", "#4"]);
        lines.Count(l => l.Contains("trigger 3 expire")).ShouldBe(1);
        lines.Count(l => l.Contains(nameof(ZonePlaced))).ShouldBe(3);
    }

    // ---- cost ----

    /// <summary>A world that runs only the ground zone system: what it decides goes nowhere, so a zone lies there as it would between two things it does.</summary>
    private static (GameWorld World, MapInstance Instance, GroundZoneSystem System) Bare()
    {
        var system = new GroundZoneSystem(Effects, new ZoneBalanceDef());
        var world = new GameWorld([TestCombat.Open(64, 64)], new SystemPipeline().Add(() => system), 1, new ManualClock(), new ListLog());
        return (world, world.Instances.Single(), system);
    }

    [Fact]
    public void An_instance_with_zones_lying_there_allocates_nothing_per_tick()
    {
        var (world, instance, system) = Bare();
        var caster = world.Spawn(EntityKind.Player, instance.MapId, new GridCell(2, 2), Directions.S, e => e.Stats = Sheet());
        for (var i = 0; i < 50; i++)
            world.Spawn(EntityKind.Player, instance.MapId, new GridCell(4 + i % 10 * 2, 30 + i / 10 * 2), Directions.S, e => e.Stats = Sheet());
        for (var i = 0; i < 20; i++)   // monsters stand in the tripwires and in the filtered zone
            world.Spawn(EntityKind.Monster, instance.MapId, new GridCell(10 + i % 10, 10 + i / 10), Directions.S, e => e.Stats = Sheet());
        instance.Tick();
        instance.Events.Publish(new ZoneRequested(caster, ZoneOf(Tripwire), new GridCell(11, 10), 1, 60000));     // on_enter, monsters inside
        instance.Events.Publish(new ZoneRequested(caster, ZoneOf(GapAnalysis), new GridCell(16, 10), 1, 60000));  // on_enter, filtered: nobody moves
        instance.Events.Publish(new ZoneRequested(caster, ZoneOf(PingSpike), new GridCell(40, 40), 1, 60000));    // on_enter, nobody near
        for (var i = 0; i < 10; i++) instance.Tick();   // placed, armed, and whoever was inside has fired
        system.Count.ShouldBe(3);
        var triggered = system.Triggered;
        triggered.ShouldBeGreaterThan(0);

        var bytes = AllocationProbe.MinAllocatedBytes(() =>
        {
            for (var round = 0; round < 50; round++) instance.Tick();
        });

        bytes.ShouldBe(0);
        system.Count.ShouldBe(3);
        system.Triggered.ShouldBe(triggered);   // they lay there and scanned every tick; nothing new stepped in
    }

    [Fact]
    public void An_instance_without_zones_costs_nothing_whatever_happens_on_it()
    {
        var (world, instance, system) = Bare();
        var a = world.Spawn(EntityKind.Player, instance.MapId, new GridCell(1, 1), Directions.S, e => e.Stats = Sheet());
        var b = world.Spawn(EntityKind.Monster, instance.MapId, new GridCell(2, 1), Directions.S, e => e.Stats = Sheet());
        instance.Tick();
        instance.Tick();
        IGameEvent[] events =
        [
            new MovementStarted(a, new GridCell(1, 1), new GridCell(5, 1), 4), new MovementStopped(a, new GridCell(5, 1), MovementReasons.Arrived),
            new SkillCastStarted(b, "skill.t_slow_bolt", 1, a, null, 2000), new SkillCastEnded(b, "skill.t_slow_bolt", Game.Shared.Protocol.CastResults.Done),
            new EntityDied(b, a, EntityKind.Monster, null, new GridCell(2, 1)), new DamageDealt(a, b, 12, HitResults.Hit, 88),
        ];
        var bus = instance.Events;

        var bytes = AllocationProbe.MinAllocatedBytes(() =>
        {
            for (var round = 0; round < 50; round++)
            {
                foreach (var e in events) bus.Publish(e);
                instance.Tick();
            }
        });

        bytes.ShouldBe(0);
        (system.Count, system.Placed, system.Triggered, system.Ended).ShouldBe((0, 0L, 0L, 0L));
    }
}
