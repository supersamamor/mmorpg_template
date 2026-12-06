using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using static Game.Tests.Server.TriggerFixture;

namespace Game.Tests.Server;

/// <summary>
/// T-1008: the effects <c>chain</c> and <c>random</c> on the server, through combat's runner. The skills are the YAML of
/// <see cref="TriggerFixture"/> (ZoneFixture.cs): "Infinite Loop" (a chain with six jumps, each a fifth weaker) and "Canvass &amp; Bid" (one of
/// three debuff flasks by weight), with two probes (a chain among friends, a chain through the damage formula).
/// </summary>
public class ChainRandomTests
{
    private const string InfiniteLoop = "skill.t_infinite_loop";
    private const string Canvass = "skill.t_canvass_bid";
    private const string GroupHug = "skill.t_group_hug";
    private const string Arc = "skill.t_arc";

    private static readonly MonsterDef Dummy = TestCombat.Monster("monster.g_dummy", maxHp: 1_000_000, aspd: 0.001);
    private static readonly MonsterDef Weak = TestCombat.Monster("monster.g_weak", maxHp: 10, aspd: 0.001);
    private static readonly string[] Flasks = [FlaskFire, FlaskIce, FlaskShock];

    private static CombatRig Rig(MapGrid? grid = null, ulong seed = 1) =>
        new(grid ?? TestCombat.Open(40, 12), [Dummy, Weak], TestCombat.Balance(), effects: Effects, seed: seed, content: Db);

    private static EntityId Player(CombatRig rig, int x, int y) =>
        rig.AddPlayer(new GridCell(x, y), TestCombat.PlayerSheet(maxHp: 1000, hpRegen: 0, spRegen: 0, maxSp: 200));

    private static EntityId Monster(CombatRig rig, int x, int y, MonsterDef? def = null) => rig.AddMonster(def ?? Dummy, new GridCell(x, y));

    private static void Cast(CombatRig rig, EntityId caster, string skill, EntityId target, int level = 1)
    {
        rig.Instance.Events.Publish(new SkillRequested(caster, skill, level, target, null, rig.Now));
        rig.Ticks(3);
        rig.Of<SkillRefused>().ShouldBeEmpty();
    }

    private static EffectActor Actor(CombatRig rig, EntityId id)
    {
        var e = rig.Get(id);
        return new EffectActor(id.Value, e.Stats!, e.Cell, e.Facing, e.Dead, e.OnPlayerSide);
    }

    private static void Run(CombatRig rig, EntityId caster, EntityId target, params EffectDef[] effects) =>
        rig.Combat.Runner!.Run(CompiledEffect.CompileList(effects), Actor(rig, caster), target.Value, null, 1);

    private static List<(EntityId Target, int Amount)> Hits(CombatRig rig) => rig.Of<DamageDealt>().Select(d => (d.Target, d.Amount)).ToList();

    // ---- Infinite Loop: a chain ----

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    public void A_chain_hits_its_target_then_jumps_to_the_nearest_not_yet_hit_six_times_each_a_fifth_weaker(ulong seed)
    {
        var rig = Rig(seed: seed);
        var caster = Player(rig, 4, 5);
        var line = Enumerable.Range(0, 8).Select(i => Monster(rig, 10 + i * 2, 5)).ToList();   // two cells apart: within the range of 3
        rig.Ticks();

        Cast(rig, caster, InfiniteLoop, line[0]);

        // The first target and six jumps; each jump leaves from the one hit last, and the one behind it is already hit. 100 × 0.8 per jump, floored.
        Hits(rig).ShouldBe([(line[0], LoopDamage), (line[1], 80), (line[2], 64), (line[3], 51), (line[4], 40), (line[5], 32), (line[6], 26)]);
        rig.Of<DamageDealt>().ShouldAllBe(d => d.Source == caster && d.Result == HitResults.Hit);
        rig.Hp(line[7]).ShouldBe(1_000_000);            // a seventh jump would have reached it
        rig.Of<AreaApplied>().ShouldBeEmpty();          // a chain is no area
        Effects.TryGetSkill(InfiniteLoop, out var skill).ShouldBeTrue();
        var chain = skill.Effects.OfType<CompiledChain>().Single();
        (chain.Jumps, chain.Range, chain.NoFalloff, chain.Children.Count).ShouldBe((6, 3, false, 1));
    }

    [Fact]
    public void A_chain_never_hits_an_entity_twice_and_ends_when_nobody_is_left_in_reach()
    {
        var rig = Rig();
        var caster = Player(rig, 4, 5);
        var first = Monster(rig, 10, 5);
        var below = Monster(rig, 10, 7);    // two cells from the first, and two from the third
        var beside = Monster(rig, 12, 5);   // two cells from the first too, with the higher id
        var far = Monster(rig, 17, 5);      // five cells from anybody
        rig.Ticks();

        Cast(rig, caster, InfiniteLoop, first);

        // A tie in distance goes to the lower entity id; six jumps were allowed, two were possible.
        Hits(rig).ShouldBe([(first, 100), (below, 80), (beside, 64)]);
        rig.Hp(far).ShouldBe(1_000_000);
    }

    [Fact]
    public void A_jump_goes_to_the_nearest_of_the_entity_hit_last_not_of_the_caster_or_the_first_target()
    {
        var rig = Rig();
        var caster = Player(rig, 4, 5);
        var first = Monster(rig, 10, 5);
        var threeAway = Monster(rig, 13, 5);   // the lower id, but farther
        var next = Monster(rig, 11, 5);
        var beyond = Monster(rig, 16, 5);      // six cells from the first target, three from the one before it
        rig.Ticks();

        Cast(rig, caster, InfiniteLoop, first);

        Hits(rig).Select(h => h.Target).ShouldBe([first, next, threeAway, beyond]);
    }

    [Fact]
    public void A_link_that_dies_of_the_chain_still_passes_it_on()
    {
        var rig = Rig();
        var caster = Player(rig, 4, 5);
        var first = Monster(rig, 10, 5, Weak);   // 10 HP
        var second = Monster(rig, 12, 5);
        rig.Ticks();

        Cast(rig, caster, InfiniteLoop, first);

        rig.Get(first).Dead.ShouldBeTrue();
        Hits(rig).Select(h => h.Target).ShouldBe([first, second]);
        rig.Of<EntityDied>().Single().Killer.ShouldBe(caster);
    }

    [Fact]
    public void A_jump_needs_line_of_sight_from_the_link_before_it()
    {
        var rig = Rig(TestCombat.Grid(["............", "............", "......#.....", "............", "............"]));
        var caster = Player(rig, 2, 2);
        var first = Monster(rig, 5, 2);
        var behindWall = Monster(rig, 7, 2);   // two cells from the first, the wall between
        var open = Monster(rig, 3, 2);         // two cells the other way; four from the one behind the wall
        rig.Ticks();

        Cast(rig, caster, InfiniteLoop, first);

        Hits(rig).Select(h => h.Target).ShouldBe([first, open]);
        rig.Hp(behindWall).ShouldBe(1_000_000);
    }

    [Fact]
    public void A_hostile_chain_never_jumps_to_a_player_standing_in_a_safe_zone()
    {
        var rig = Rig(TestCombat.Open(40, 12, safe: [new GridRect(0, 0, 9, 12)]));   // x 0..8 is safe
        var monster = Monster(rig, 20, 5);
        var first = Player(rig, 10, 5);
        var safe = Player(rig, 8, 5);      // two cells from the first, in the safe zone
        var open = Player(rig, 12, 6);
        rig.Ticks();

        Cast(rig, monster, InfiniteLoop, first);

        Hits(rig).Select(h => h.Target).ShouldBe([first, open]);
        rig.Hp(safe).ShouldBe(1000);
    }

    [Fact]
    public void A_chain_started_on_an_ally_stays_on_the_casters_side()
    {
        var rig = Rig();
        var caster = Player(rig, 2, 2);
        var friends = Enumerable.Range(0, 4).Select(i => Player(rig, 10 + i * 2, 5)).ToList();
        var monster = Monster(rig, 11, 5);   // between the first two
        rig.Ticks();
        foreach (var id in friends) rig.Get(id).Vitals!.Hp = 100;

        Cast(rig, caster, GroupHug, friends[0]);

        friends.Select(id => rig.Hp(id)).ShouldBe([125, 125, 125, 100]);   // the first and two jumps
        rig.Of<HpRestored>().Select(h => h.Target).ShouldBe([friends[0], friends[1], friends[2]]);
        rig.Hp(monster).ShouldBe(1_000_000);
    }

    [Fact]
    public void Falloff_is_an_expression_and_scales_damage_that_goes_through_the_damage_formula()
    {
        List<int> Arcs(int level)
        {
            var rig = Rig();
            var caster = Player(rig, 4, 5);
            var targets = Enumerable.Range(0, 3).Select(i => Monster(rig, 10 + i * 3, 5)).ToList();
            rig.Ticks();
            Cast(rig, caster, Arc, targets[0], level);
            Hits(rig).Select(h => h.Target).ShouldBe(targets);
            return Hits(rig).Select(h => h.Amount).ToList();
        }

        var weak = Arcs(1);     // falloff 0.5 + 1 × 0.1
        weak[0].ShouldBeGreaterThan(10);
        ((double)weak[1]).ShouldBe(weak[0] * 0.6, 1.0);
        ((double)weak[2]).ShouldBe(weak[0] * 0.36, 1.0);

        var even = Arcs(5);     // falloff 1: every link takes the same
        even.ShouldBe([weak[0], weak[0], weak[0]]);
    }

    // ---- Canvass & Bid: a random pick ----

    private static List<string> Flasks60(ulong seed)
    {
        var rig = Rig(seed: seed);
        var caster = Player(rig, 4, 5);
        var target = Monster(rig, 10, 5);
        rig.Ticks();
        for (var i = 0; i < 60; i++) Cast(rig, caster, Canvass, target);
        var applied = rig.Of<StatusApplied>().Where(s => s.Target == target).Select(s => s.StatusId).ToList();
        applied.Count.ShouldBe(60);   // exactly one choice per cast
        applied.ShouldAllBe(id => Flasks.Contains(id));
        return applied;
    }

    [Fact]
    public void A_random_pick_is_the_same_for_the_same_seed_and_differs_between_seeds()
    {
        var first = Flasks60(7);

        Flasks60(7).ShouldBe(first);
        Flasks60(8).ShouldNotBe(first);
        first.Distinct().Count().ShouldBe(3);   // sixty casts saw every flask
    }

    [Fact]
    public void A_random_pick_follows_its_weights()
    {
        var rig = Rig(seed: 12345);
        var caster = Player(rig, 4, 5);
        var target = Monster(rig, 10, 5);
        rig.Ticks();
        Effects.TryGetSkill(Canvass, out var skill).ShouldBeTrue();
        var random = skill.Effects.OfType<CompiledRandom>().Single();
        random.Weights.ShouldBe(FlaskWeights);
        random.TotalWeight.ShouldBe(10);
        const int Casts = 10_000;

        for (var i = 0; i < Casts; i++) rig.Combat.Runner!.Run(skill.Effects, Actor(rig, caster), target.Value, null, 1);
        rig.Ticks();

        var counts = Flasks.Select(id => rig.Of<StatusApplied>().Count(s => s.StatusId == id)).ToList();
        counts.Sum().ShouldBe(Casts);
        for (var i = 0; i < Flasks.Length; i++)   // five, three and two in ten; a standard deviation is at most 50 picks
            ((double)counts[i]).ShouldBe(Casts * FlaskWeights[i] / 10.0, 250.0, Flasks[i]);
    }

    [Fact]
    public void A_choice_may_be_empty_and_a_random_in_an_area_picks_for_each_entity()
    {
        var rig = Rig(seed: 5);
        var caster = Player(rig, 4, 5);
        var a = Monster(rig, 10, 5);
        var b = Monster(rig, 11, 5);
        rig.Ticks();
        var coin = new RandomEffect { Choices = [new RandomChoiceDef(), new RandomChoiceDef { Effects = [new DamageEffect { Amount = "7" }] }] };

        for (var i = 0; i < 200; i++) Run(rig, caster, a, new AreaEffect { Radius = 3, Effects = [coin] });
        rig.Ticks();

        var hits = Hits(rig);
        hits.ShouldAllBe(h => h.Amount == 7);
        var onA = hits.Count(h => h.Target == a);
        var onB = hits.Count(h => h.Target == b);
        onA.ShouldBeInRange(60, 140);   // half of 200, give or take
        onB.ShouldBeInRange(60, 140);
        // One draw per entity, not one per area: the two do not get the same picks.
        rig.TimedOf<DamageDealt>().Count.ShouldBe(onA + onB);
        (onA + onB).ShouldBeLessThan(400);
        hits.Select(h => h.Target).Chunk(2).ShouldContain(pair => pair.Length == 2 && pair[0] == pair[1]);
    }
}
