using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.Combat;

/// <summary>
/// T-1043: <c>MonsterDef.hit_radius</c> (ARCHITECTURE §4 "Hit radius"). A wide monster's body is the square of cells within its radius of its own cell, and every
/// range to or from it is counted to that square's edge: a player's auto-attack and the walk that leads to it, an aimed skill and its walk, the monster's own attack
/// and its chase, an area, a pull. With radius 0 every one of them is what it was: each case below runs at 0 too, with the distances the server always used.
/// </summary>
public sealed class HitRadiusTests
{
    private static MonsterDef Wide(int radius, bool aggressive = false, double aspd = 0.001) =>
        TestCombat.Monster("monster.wide_" + radius, maxHp: 100_000, aspd: aspd, aggressive: aggressive, aggroRange: aggressive ? 12 : 0, speed: 4) with { HitRadius = radius };

    private static SkillDef Skill(string id, int range, bool ground = false, params EffectDef[] effects) => new()
    {
        Id = id, Name = id, MaxLevel = 5, SpCost = "0", CastTimeMs = "0", CooldownMs = "0",
        Target = new SkillTargetDef { Range = range, Ground = ground }, Effects = effects,
    };

    private static readonly SkillDef[] Skills =
    [
        Skill("skill.r_bolt", 5, effects: new DamageEffect { Magic = true, Multiplier = "1" }),
        Skill("skill.r_slam", 0, effects: new AreaEffect { Radius = 2, Effects = [new DamageEffect { Magic = true, Multiplier = "1" }] }),
        Skill("skill.r_ground", 6, ground: true, effects: new AreaEffect { Radius = 1, Effects = [new DamageEffect { Magic = true, Multiplier = "1" }] }),
        Skill("skill.r_hook", 8, effects: new PullEffect { Cells = 8 }),
    ];

    private static readonly Lazy<EffectLibrary> Library = new(() =>
    {
        var sample = TestGrids.SampleContent;
        return new EffectLibrary(sample.Skills.All.Concat(Skills), sample.Items.All, sample.Statuses.All);
    });

    private static (CombatRig Rig, EntityId Player, EntityId Monster) Pair(int radius, GridCell player, GridCell monster, bool ai = false, bool aggressive = false, double aspd = 0.001)
    {
        var def = Wide(radius, aggressive, aspd);
        var rig = new CombatRig(TestCombat.Open(24, 11), [def], ai: ai, effects: Library.Value, bucketSize: 8, viewRadius: 2);
        var p = rig.AddPlayer(player, TestCombat.PlayerSheet(maxHp: 50_000, hpRegen: 0, spRegen: 0, maxSp: 100));
        var m = rig.AddMonster(def, monster);
        rig.Ticks();
        if (ai)
        {
            // The AI takes a monster up when the spawner announces it.
            rig.Instance.Events.Publish(new Game.Server.World.Monsters.EntitySpawned(m, EntityKind.Monster, def.Id, monster, -1));
            rig.Ticks();
        }
        rig.Progressions.TryGet(p, out var state).ShouldBeTrue();
        foreach (var skill in Skills) state.Skills[skill.Id] = 1;
        return (rig, p, m);
    }

    // ---- the distance itself ----

    [Theory]
    [InlineData(0, 0, 0, 0, 0)]
    [InlineData(5, 0, 0, 0, 5)]     // radius 0 on both: Chebyshev
    [InlineData(5, 3, 0, 0, 5)]
    [InlineData(5, 0, 0, 2, 3)]     // a 5 x 5 body: three steps between the cell and its edge
    [InlineData(3, 3, 0, 2, 1)]     // diagonal: touching
    [InlineData(2, 0, 0, 2, 0)]     // inside the body
    [InlineData(1, 0, 0, 4, 0)]     // never below 0
    [InlineData(7, 0, 1, 2, 4)]     // two bodies
    [InlineData(5, 0, -3, 0, 5)]    // a negative radius counts as 0
    public void Reach_is_the_Chebyshev_distance_less_both_radii_never_below_zero(int dx, int dy, int radiusA, int radiusB, int expected)
    {
        var (a, b) = (new GridCell(10, 10), new GridCell(10 + dx, 10 + dy));
        GridDistance.Reach(a, radiusA, b, radiusB).ShouldBe(expected);
        GridDistance.Reach(b, radiusB, a, radiusA).ShouldBe(expected, "symmetric");
        if (radiusA <= 0) GridDistance.Reach(a, b, radiusB).ShouldBe(expected, "a cell and a body");
        if (radiusA <= 0 && radiusB <= 0) GridDistance.Reach(a, radiusA, b, radiusB).ShouldBe(GridDistance.Chebyshev(a, b), "radius 0 is the distance the server always used");
    }

    [Fact]
    public void The_spawner_gives_a_monster_its_definitions_radius_and_a_player_has_none()
    {
        var def = Wide(2);
        var area = new GridRect(5, 5, 2, 2);
        var rig = new CombatRig(TestCombat.Open(12, 12, [new GridSpawn { MonsterId = def.Id, Area = area, Count = 1, RespawnSeconds = 5 }]), [def]);
        var player = rig.AddPlayer(new GridCell(1, 1));
        rig.Ticks(2);
        var monster = rig.Instance.Entities.Single(e => e.Kind == EntityKind.Monster);
        monster.HitRadius.ShouldBe(2);
        rig.Get(player).HitRadius.ShouldBe(0);
        // It stands on one cell (movement, pathing and spawning know nothing of the body) and the player may walk into the body: nothing is blocked.
        area.Contains(monster.Cell.X, monster.Cell.Y).ShouldBeTrue();
        rig.Send(new MoveTo(player, new GridCell(monster.Cell.X + 1, monster.Cell.Y)));
        rig.TickUntil(() => rig.Get(player).Cell.Equals(new GridCell(monster.Cell.X + 1, monster.Cell.Y)), 200, "walking into the body");
        rig.Get(player).ReachTo(monster).ShouldBe(0);
    }

    // ---- a player's auto-attack and the walk to it ----

    [Theory]
    [InlineData(0, 9)]    // as before: beside the monster's cell
    [InlineData(1, 8)]    // at the edge of a 3 x 3 body
    [InlineData(2, 7)]    // at the edge of a 5 x 5 body
    public void An_auto_attack_walks_to_the_bodys_edge_and_swings_from_there(int radius, int stopsAtX)
    {
        var (rig, player, monster) = Pair(radius, new GridCell(2, 5), new GridCell(10, 5));
        var nearest = int.MaxValue;
        rig.Send(new AttackTarget(player, monster));
        rig.TickUntil(() =>
        {
            nearest = Math.Min(nearest, GridDistance.Chebyshev(rig.Get(player).Cell, rig.Get(monster).Cell));
            return rig.Of<DamageDealt>().Any(d => d.Source == player);
        }, 300, "the first swing");
        rig.Ticks(20);
        rig.Get(player).Cell.ShouldBe(new GridCell(stopsAtX, 5), "it stops where the body's edge is one cell away");
        nearest.ShouldBe(radius + 1, "and never walked into the body");
        rig.Of<AttackRefused>().ShouldBeEmpty();
    }

    // ---- a monster's own attack ----

    [Theory]
    [InlineData(0, 1, true)]
    [InlineData(0, 2, false)]     // as before: out of a range of 1
    [InlineData(2, 3, true)]      // a 5 x 5 body reaches the cell beside its edge
    [InlineData(2, 4, false)]
    [InlineData(1, 2, true)]
    [InlineData(1, 3, false)]
    public void A_monsters_attack_is_in_range_from_its_bodys_edge(int radius, int distance, bool lands)
    {
        var (rig, player, monster) = Pair(radius, new GridCell(10 + distance, 5), new GridCell(10, 5));
        rig.Request(monster, player, range: 1);
        rig.Ticks(3);
        rig.Of<DamageDealt>().Any(d => d.Source == monster && d.Target == player).ShouldBe(lands);
        rig.Of<AttackRefused>().Select(r => r.Reason).ShouldBe(lands ? [] : [AttackReasons.OutOfRange]);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 3)]
    public void A_chasing_monster_stops_with_its_edge_beside_its_target_and_attacks(int radius, int stopsAt)
    {
        var (rig, player, monster) = Pair(radius, new GridCell(18, 5), new GridCell(4, 5), ai: true, aggressive: true, aspd: 2);
        rig.TickUntil(() => rig.Of<DamageDealt>().Any(d => d.Source == monster && d.Target == player), 400, "the monster's first hit");
        rig.Ticks(15);
        GridDistance.Chebyshev(rig.Get(monster).Cell, rig.Get(player).Cell).ShouldBe(stopsAt, "its attack_range of 1 counts from its edge, so it does not walk its body over the player");
    }

    // ---- skills ----

    [Theory]
    [InlineData(0, 11)]   // range 5 to the cell at 16, as before
    [InlineData(2, 9)]    // range 5 to the edge of a 5 x 5 body around 16
    public void An_aimed_skill_walks_until_the_bodys_edge_is_in_range_and_is_used_from_there(int radius, int castsFromX)
    {
        var (rig, player, monster) = Pair(radius, new GridCell(2, 5), new GridCell(16, 5));
        rig.Send(new UseSkill(player, "skill.r_bolt", 0, monster, null));
        rig.TickUntil(() => rig.Of<SkillUsed>().Any(u => u.Caster == player), 300, "the cast");
        rig.Get(player).Cell.ShouldBe(new GridCell(castsFromX, 5));
        rig.Of<SkillRefused>().ShouldBeEmpty();
        rig.Of<DamageDealt>().ShouldContain(d => d.Source == player && d.Target == monster);
    }

    [Theory]
    [InlineData(0, 2, true)]
    [InlineData(0, 3, false)]     // as before: an area of 2 around the caster
    [InlineData(2, 4, true)]      // the body's edge is 2 away
    [InlineData(2, 5, false)]
    public void An_area_reaches_a_body_whose_edge_is_inside_it(int radius, int distance, bool hit)
    {
        var (rig, player, monster) = Pair(radius, new GridCell(4, 5), new GridCell(4 + distance, 5));
        rig.Send(new UseSkill(player, "skill.r_slam", 0, null, null));
        rig.Ticks(4);
        rig.Of<SkillUsed>().ShouldContain(u => u.Caster == player);
        rig.Of<DamageDealt>().Any(d => d.Source == player && d.Target == monster).ShouldBe(hit);
    }

    [Theory]
    [InlineData(0, 1, true)]
    [InlineData(0, 2, false)]
    [InlineData(1, 2, true)]      // an area of 1 around a cell two from the centre of a 3 x 3 body
    [InlineData(1, 3, false)]
    public void A_ground_skills_area_reaches_a_body_whose_edge_is_inside_it(int radius, int distance, bool hit)
    {
        var (rig, player, monster) = Pair(radius, new GridCell(4, 5), new GridCell(10, 5));
        rig.Send(new UseSkill(player, "skill.r_ground", 0, null, new GridCell(10 - distance, 5)));
        rig.Ticks(4);
        rig.Of<SkillUsed>().ShouldContain(u => u.Caster == player);
        rig.Of<DamageDealt>().Any(d => d.Source == player && d.Target == monster).ShouldBe(hit);
    }

    // ---- forced moves ----

    [Theory]
    [InlineData(1, 9)]    // as before: onto the cell next to the origin
    [InlineData(2, 8)]    // a body of radius 1 between them
    [InlineData(3, 7)]
    public void A_pull_ends_at_the_stop_distance_from_its_origin(int stopAt, int endsAtX)
    {
        var grid = TestCombat.Open(20, 5);
        ForcedMove.Pull(grid, new GridCell(10, 2), new GridCell(2, 2), 20, stopAt).ShouldBe(new GridCell(endsAtX, 2));
        ForcedMove.Pull(grid, new GridCell(10, 2), new GridCell(2, 2), 20).ShouldBe(new GridCell(9, 2), "the default is the rule there always was");
        ForcedMove.Pull(grid, new GridCell(10, 2), new GridCell(endsAtX, 2), 20, stopAt).ShouldBe(new GridCell(endsAtX, 2), "one already there stays");
    }

    [Theory]
    [InlineData(0, 5)]    // drawn to the cell beside the player
    [InlineData(2, 7)]    // drawn until its 5 x 5 body's edge is beside the player
    public void A_pulled_wide_monster_stops_with_its_edge_beside_the_puller(int radius, int endsAtX)
    {
        var (rig, player, monster) = Pair(radius, new GridCell(4, 5), new GridCell(12, 5));
        rig.Send(new UseSkill(player, "skill.r_hook", 0, monster, null));
        rig.Ticks(4);
        rig.Of<SkillUsed>().ShouldContain(u => u.Caster == player);
        rig.Get(monster).Cell.ShouldBe(new GridCell(endsAtX, 5));
    }

    // ---- what a formula and a status see ----

    [Fact]
    public void The_distance_between_two_actors_is_edge_to_edge()
    {
        var sheet = TestCombat.PlayerSheet();
        var player = new EffectActor(1, sheet, new GridCell(2, 2), "e", false, true);
        var dragon = new EffectActor(2, sheet, new GridCell(8, 2), "w", false, false, hitRadius: 2);
        var slime = new EffectActor(3, sheet, new GridCell(8, 2), "w", false, false);
        player.DistanceTo(dragon).ShouldBe(4, "the formula variable `distance` and a status's range count to the body");
        dragon.DistanceTo(player).ShouldBe(4);
        player.DistanceTo(slime).ShouldBe(6, "radius 0: as before");
        new EffectActor(4, sheet, default, "e", false, false, hitRadius: -1).HitRadius.ShouldBe(0);
    }
}
