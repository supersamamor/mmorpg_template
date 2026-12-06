using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;

namespace Game.Tests.Server;

/// <summary>
/// T-1005: forced movement. The geometry (<see cref="ForcedMove"/>) on its own, then the effects <c>pull</c> and <c>teleport</c> with a
/// <c>mode</c>, the monster field <c>immovable</c> and the safe-zone rule on the server, all as test content (no sample skill pulls or blinks).
/// Rows are y, columns x; <c>+x</c> is east and <c>+y</c> south.
/// </summary>
public class ForcedMoveTests
{
    private const string Leash = "status.f_leash";

    private static readonly MonsterDef Dummy = TestCombat.Monster("monster.f_dummy", maxHp: 1_000_000, aspd: 0.001);
    private static readonly MonsterDef Statue = Dummy with { Id = "monster.f_statue", Immovable = true };

    private static SkillDef Skill(string id, int range, bool friendly, params EffectDef[] effects) =>
        new() { Id = id, Name = id, Target = new SkillTargetDef { Range = range, Friendly = friendly }, Effects = effects };

    private static AreaEffect Around(int radius, params EffectDef[] effects) => new() { Radius = radius, Effects = effects };

    private static readonly SkillDef[] Skills =
    [
        Skill("skill.f_pull", 12, false, new PullEffect { Cells = 3 }),
        Skill("skill.f_yank", 12, false, new PullEffect { Cells = 20 }),
        Skill("skill.f_push", 12, false, new KnockbackEffect { Cells = 2 }),
        Skill("skill.f_rescue", 12, true, new PullEffect { Cells = 3 }),
        // Everything hostile within 4 cells comes to the caster.
        Skill("skill.f_vortex", 0, false, Around(4, new PullEffect { Cells = 10 })),
        // The same around a ground cell.
        new() { Id = "skill.f_sink", Name = "sink", Target = new SkillTargetDef { Range = 8, Ground = true }, Effects = [Around(3, new PullEffect { Cells = 10 })] },
        // "Teleport behind the target, then hit": the hit lands whether or not the blink found a cell.
        Skill("skill.f_backstab", 8, false, new TeleportEffect { Mode = TeleportModes.BehindTarget }, new DamageEffect { Magic = true, Multiplier = "1" }),
        Skill("skill.f_retreat", 8, false, new TeleportEffect { Mode = TeleportModes.Away, Cells = 3 }),
        Skill("skill.f_hop", 0, true, new TeleportEffect { Mode = TeleportModes.Away, Cells = 2 }),
        Skill("skill.f_leash", 12, false, TestEffects.Apply(Leash, "60000")),
        Skill("skill.f_stun", 12, false, TestEffects.Apply("status.stun", "60000")),
    ];

    // A leash: its applier pulls the bearer one cell every 200 ms.
    private static readonly StatusDef LeashDef = new()
    {
        Id = Leash, Name = "L", Debuff = true, TickIntervalMs = 200, OnTick = [new PullEffect { Cells = 1 }],
    };

    private static readonly Lazy<EffectLibrary> Library = new(() =>
    {
        var sample = TestGrids.SampleContent;
        return new EffectLibrary(sample.Skills.All.Concat(Skills), sample.Items.All, sample.Statuses.All.Append(LeashDef));
    });

    private static CombatRig Rig(MapGrid? grid = null) => new(grid ?? TestCombat.Open(16, 10), [Dummy, Statue], effects: Library.Value);

    /// <summary>Publishes a request and runs two ticks: dispatched at the end of the first, resolved (and the warp applied) in the second.</summary>
    private static void Cast(CombatRig rig, EntityId caster, string skill, EntityId? target = null, GridCell? cell = null)
    {
        rig.Instance.Events.Publish(new SkillRequested(caster, skill, 1, target, cell, rig.Now));
        rig.Ticks(2);
        rig.Of<SkillRefused>().ShouldBeEmpty();
    }

    private static GridCell C(int x, int y) => new(x, y);

    /// <summary>
    /// A grid from rows: <c>.</c> walkable, <c>o</c> a pit (not walkable, but it does not block the line of sight, so a skill reaches across it),
    /// <c>#</c> a wall (neither).
    /// </summary>
    private static MapGrid Pits(params string[] rows)
    {
        var width = rows[0].Length;
        var cells = new byte[width * rows.Length];
        for (var y = 0; y < rows.Length; y++)
        for (var x = 0; x < width; x++)
            cells[y * width + x] = rows[y][x] == '.' ? CellFlagBits.Walkable : rows[y][x] == 'o' ? (byte)0 : CellFlagBits.BlocksLos;
        return MapGrid.Create(new MapGridFile { MapId = TestCombat.MapId, Width = width, Height = rows.Length, Cells = Convert.ToBase64String(cells) });
    }

    // ---- geometry: pull -------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(6, 0, 3, 3, 0)]     // a straight line: 3 cells west
    [InlineData(6, 0, 20, 1, 0)]    // as far as asked: it stops next to the origin
    [InlineData(0, 5, 2, 0, 3)]     // north
    [InlineData(4, 4, 2, 2, 2)]     // a diagonal
    [InlineData(4, 4, 20, 1, 1)]    // a diagonal, all the way
    [InlineData(5, 2, 20, 1, 0)]    // neither: w, nw, w, nw, re-aimed each cell
    [InlineData(5, 2, 1, 4, 2)]     // its first step
    [InlineData(1, 1, 5, 1, 1)]     // already next to the origin
    [InlineData(0, 0, 5, 0, 0)]     // on the origin
    public void A_pull_goes_toward_the_origin_one_cell_at_a_time_and_stops_next_to_it(int x, int y, int cells, int toX, int toY)
    {
        var grid = TestCombat.Open(8, 8);

        var to = ForcedMove.Pull(grid, C(0, 0), C(x, y), cells);

        to.ShouldBe(C(toX, toY));
        if (x != 0 || y != 0) to.ShouldNotBe(C(0, 0));   // never the origin's own cell
    }

    [Fact]
    public void A_pull_stops_before_a_wall_and_never_cuts_a_corner()
    {
        var grid = TestCombat.Grid([
            "...#....",
            "........",
            "..#.....",
            "........",
        ]);
        ForcedMove.Pull(grid, C(0, 0), C(6, 0), 20).ShouldBe(C(4, 0));   // the wall at (3, 0)
        ForcedMove.Pull(grid, C(0, 0), C(4, 0), 20).ShouldBe(C(4, 0));   // right against it: no move at all
        ForcedMove.Pull(grid, C(1, 1), C(3, 3), 20).ShouldBe(C(3, 3));   // nw to (2, 2) is a wall
        ForcedMove.Pull(grid, C(1, 0), C(3, 2), 20).ShouldBe(C(3, 2));   // nw to (2, 1) would cut the corner of the wall at (2, 2)
        ForcedMove.Pull(grid, C(4, 1), C(4, 3), 20).ShouldBe(C(4, 2));   // beside the walls nothing is in the way
    }

    // ---- geometry: behind the target ------------------------------------------------------------------------------

    [Theory]
    [InlineData(1, 3, 4, 3, 5, 3)]    // from the west: the cell east of the target
    [InlineData(4, 0, 4, 3, 4, 4)]    // from the north
    [InlineData(1, 0, 4, 3, 5, 4)]    // from the north-west, a diagonal
    [InlineData(0, 2, 4, 3, 5, 3)]    // (4, 1) away: the nearest direction is e
    [InlineData(3, 3, 4, 3, 5, 3)]    // standing next to it
    public void Behind_is_the_far_side_of_the_target_along_the_nearest_direction(int cx, int cy, int tx, int ty, int x, int y) =>
        ForcedMove.Behind(TestCombat.Open(8, 8), C(cx, cy), C(tx, ty), Directions.S).ShouldBe(C(x, y));

    /// <summary>
    /// The caster stands west of the target at (3, 2), so "behind" is east. Each row blocks one more cell of the documented order: e, se, ne, s, n,
    /// sw, nw, and last w, the cell in front.
    /// </summary>
    [Theory]
    [InlineData("", 4, 2)]
    [InlineData("e", 4, 3)]
    [InlineData("e se", 4, 1)]
    [InlineData("e se ne", 3, 3)]
    [InlineData("e se ne s", 3, 1)]
    [InlineData("e se ne s n", 2, 3)]
    [InlineData("e se ne s n sw", 2, 1)]
    [InlineData("e se ne s n sw nw", 2, 2)]
    public void A_blocked_cell_behind_falls_back_round_the_target_in_a_fixed_order(string blocked, int x, int y)
    {
        var rows = Enumerable.Range(0, 5).Select(_ => "......".ToCharArray()).ToArray();
        foreach (var name in blocked.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            GridDirection.TryGetStep(name, out var dx, out var dy).ShouldBeTrue();
            rows[2 + dy][3 + dx] = '#';
        }
        var grid = TestCombat.Grid(rows.Select(r => new string(r)).ToArray());

        ForcedMove.Behind(grid, C(0, 2), C(3, 2), Directions.S).ShouldBe(C(x, y));
    }

    [Fact]
    public void Behind_is_nowhere_when_the_target_is_enclosed_or_only_the_casters_own_cell_is_free()
    {
        var enclosed = TestCombat.Grid([
            "......",
            "..###.",
            "..#.#.",
            "..###.",
            "......",
        ]);
        ForcedMove.Behind(enclosed, C(0, 2), C(3, 2), Directions.S).ShouldBeNull();

        var gap = TestCombat.Grid([
            "......",
            "..###.",
            "....#.",
            "..###.",
            "......",
        ]);
        ForcedMove.Behind(gap, C(2, 2), C(3, 2), Directions.S).ShouldBeNull();        // the one free neighbour is where the caster stands
        ForcedMove.Behind(gap, C(0, 2), C(3, 2), Directions.S).ShouldBe(C(2, 2));     // from farther off it is the cell in front
    }

    [Fact]
    public void Behind_at_the_map_edge_and_on_one_cell_with_the_target()
    {
        var grid = TestCombat.Open(6, 6);
        ForcedMove.Behind(grid, C(2, 3), C(5, 3), Directions.S).ShouldBe(C(5, 4));    // e, se and ne of it are off the map: s is next
        ForcedMove.Behind(grid, C(3, 3), C(3, 3), Directions.N).ShouldBe(C(3, 2));    // on one cell: the caster's facing decides
        ForcedMove.Behind(grid, C(3, 3), C(3, 3), "nowhere").ShouldBeNull();
    }

    // ---- geometry: away -------------------------------------------------------------------------------------------

    [Fact]
    public void Away_goes_straight_away_from_the_target_and_stops_before_walls_and_corners()
    {
        var grid = TestCombat.Grid([
            "..........",
            "..........",
            ".......#..",
            "..........",
            "...#......",
            "..........",
        ]);
        ForcedMove.Away(grid, C(1, 1), C(3, 1), Directions.S, 3).ShouldBe(C(6, 1));     // free space: 3 cells east
        ForcedMove.Away(grid, C(1, 1), C(3, 1), Directions.S, 30).ShouldBe(C(9, 1));    // the map edge
        ForcedMove.Away(grid, C(3, 2), C(5, 2), Directions.S, 3).ShouldBe(C(6, 2));     // the wall at (7, 2)
        ForcedMove.Away(grid, C(5, 1), C(4, 2), Directions.N, 3).ShouldBe(C(3, 3));     // sw once; the next step would cut the corner of the wall at (3, 4)
        ForcedMove.Away(grid, C(6, 1), C(5, 2), Directions.N, 3).ShouldBe(C(4, 3));     // sw once, then (3, 4) is the wall itself
        ForcedMove.Away(grid, C(4, 0), C(4, 3), Directions.N, 2).ShouldBe(C(4, 5));     // south
        ForcedMove.Away(grid, C(0, 2), C(4, 3), Directions.N, 2).ShouldBe(C(6, 3));     // (4, 1) away: the nearest direction is e
    }

    [Fact]
    public void Away_without_a_target_goes_opposite_to_the_casters_facing()
    {
        var grid = TestCombat.Open(8, 8);
        ForcedMove.Away(grid, null, C(4, 4), Directions.E, 3).ShouldBe(C(1, 4));
        ForcedMove.Away(grid, null, C(4, 4), Directions.Ne, 2).ShouldBe(C(2, 6));
        ForcedMove.Away(grid, C(4, 4), C(4, 4), Directions.S, 3).ShouldBe(C(4, 1));     // the target on the caster's own cell: the same rule
        ForcedMove.Away(grid, null, C(4, 4), "nowhere", 3).ShouldBe(C(4, 4));
    }

    [Fact]
    public void A_knockback_still_ends_where_it_did()
    {
        var grid = TestCombat.Grid([
            ".....",
            "..#..",
            ".....",
            ".....",
        ]);
        ForcedMove.Push(grid, C(0, 1), C(1, 1), Directions.E, 3).ShouldBe(C(1, 1));
        ForcedMove.Push(grid, C(0, 3), C(1, 2), Directions.E, 3).ShouldBe(C(1, 2));
        ForcedMove.Push(grid, C(0, 2), C(1, 2), Directions.E, 3).ShouldBe(C(4, 2));
        ForcedMove.Push(grid, C(2, 2), C(2, 2), Directions.S, 5).ShouldBe(C(2, 3));
        KnockbackPath.Destination(grid, C(0, 2), C(1, 2), Directions.E, 3).ShouldBe(C(4, 2));   // the old name gives the same answer
    }

    // ---- server: pull ---------------------------------------------------------------------------------------------

    [Fact]
    public void A_pull_draws_the_target_toward_the_caster_and_raises_Pulled()
    {
        var rig = Rig();
        var player = rig.AddPlayer(C(2, 2));
        var straight = rig.AddMonster(Dummy, C(9, 2));
        var diagonal = rig.AddMonster(Dummy, C(8, 8));
        rig.Ticks();

        Cast(rig, player, "skill.f_pull", straight);
        rig.Get(straight).Cell.ShouldBe(C(6, 2));
        rig.Of<Pulled>().Single().ShouldBe(new Pulled(player, straight, C(9, 2), C(6, 2)));
        rig.Of<EntityEnteredMap>().Count(e => e.Entity == straight && e.Reason == MapChangeReason.Warp).ShouldBe(1);   // the warp path, as for a knockback
        rig.Of<KnockedBack>().ShouldBeEmpty();

        Cast(rig, player, "skill.f_pull", diagonal);
        rig.Get(diagonal).Cell.ShouldBe(C(5, 5));

        Cast(rig, player, "skill.f_yank", straight);
        rig.Get(straight).Cell.ShouldBe(C(3, 2));              // 20 cells asked: it stops next to the caster
        Cast(rig, player, "skill.f_yank", straight);
        rig.Get(straight).Cell.ShouldBe(C(3, 2));
        rig.Of<Pulled>().Count.ShouldBe(3);                    // a pull that moves nothing raises nothing
        rig.Get(player).Cell.ShouldBe(C(2, 2));
    }

    [Fact]
    public void A_pull_is_stopped_by_a_wall_and_by_a_corner()
    {
        var grid = Pits(
            "............",
            "............",
            ".....o......",
            "............",
            "............",
            "....o.......",
            "............");
        var rig = Rig(grid);
        var player = rig.AddPlayer(C(2, 2));
        var walled = rig.AddMonster(Dummy, C(9, 2));
        var cornered = rig.AddMonster(Dummy, C(5, 5));
        rig.Ticks();

        Cast(rig, player, "skill.f_yank", walled);
        rig.Get(walled).Cell.ShouldBe(C(6, 2));                // the pit at (5, 2)

        Cast(rig, player, "skill.f_yank", cornered);
        rig.Get(cornered).Cell.ShouldBe(C(5, 5));              // nw to (4, 4) would cut the corner of the pit at (4, 5): it does not move
        rig.Of<Pulled>().Single().Target.ShouldBe(walled);
    }

    [Fact]
    public void A_pull_in_an_area_draws_every_target_toward_the_areas_center()
    {
        var rig = Rig();
        var player = rig.AddPlayer(C(6, 5));
        var east = rig.AddMonster(Dummy, C(10, 5));
        var north = rig.AddMonster(Dummy, C(6, 2));
        var corner = rig.AddMonster(Dummy, C(9, 8));
        var beside = rig.AddMonster(Dummy, C(5, 5));
        var outside = rig.AddMonster(Dummy, C(12, 5));
        rig.Ticks();

        Cast(rig, player, "skill.f_vortex");                    // around the caster
        rig.Get(east).Cell.ShouldBe(C(7, 5));
        rig.Get(north).Cell.ShouldBe(C(6, 4));
        rig.Get(corner).Cell.ShouldBe(C(7, 6));
        rig.Get(beside).Cell.ShouldBe(C(5, 5));
        rig.Get(outside).Cell.ShouldBe(C(12, 5));
        rig.Of<Pulled>().Select(p => p.Target).ShouldBe([north, corner, east]);   // by distance from the center, then id

        Cast(rig, player, "skill.f_sink", cell: C(10, 5));      // around a ground cell: toward that cell, not toward the caster
        rig.Get(outside).Cell.ShouldBe(C(11, 5));
        rig.Get(east).Cell.ShouldBe(C(9, 5));
        rig.Get(corner).Cell.ShouldBe(C(9, 5));                // from (7, 6): e, then ne, and it is next to the center
        rig.Get(north).Cell.ShouldBe(C(6, 4));                 // outside the area
    }

    [Fact]
    public void An_immovable_monster_is_neither_pulled_nor_knocked_back()
    {
        var rig = Rig();
        var player = rig.AddPlayer(C(2, 2));
        var statue = rig.AddMonster(Statue, C(5, 2));
        var dummy = rig.AddMonster(Dummy, C(12, 8));
        rig.Ticks();

        Cast(rig, player, "skill.f_pull", statue);
        Cast(rig, player, "skill.f_push", statue);
        Cast(rig, player, "skill.f_vortex");                    // in an area too (the dummy stands outside it)
        rig.Get(statue).Cell.ShouldBe(C(5, 2));
        rig.Of<Pulled>().ShouldBeEmpty();
        rig.Of<KnockedBack>().ShouldBeEmpty();
        rig.Of<SkillUsed>().Count.ShouldBe(3);                  // the skills ran: the move alone did nothing

        Cast(rig, player, "skill.f_pull", dummy);               // the same skills move an ordinary monster
        Cast(rig, player, "skill.f_push", dummy);
        rig.Of<Pulled>().Single().Target.ShouldBe(dummy);
        rig.Of<KnockedBack>().Single().Target.ShouldBe(dummy);
    }

    [Fact]
    public void A_pulled_walker_ends_its_walk_with_warped_and_stays_where_it_was_pulled_to()
    {
        var rig = Rig();
        var monster = rig.AddMonster(Dummy, C(1, 5));
        var walker = rig.AddPlayer(C(6, 5));
        rig.Ticks();
        rig.Send(new MoveTo(walker, C(15, 5)));
        rig.TickUntil(() => rig.Of<CellReached>().Count > 0, 50, "the first step");

        Cast(rig, monster, "skill.f_pull", walker);

        var pulled = rig.Of<Pulled>().Single();
        pulled.Source.ShouldBe(monster);
        pulled.To.ShouldBe(new GridCell(pulled.From.X - 3, 5));
        rig.Ticks(2);
        rig.Of<MovementStopped>().Single(m => m.Entity == walker).ShouldBe(new MovementStopped(walker, pulled.To, MovementReasons.Warped));
        rig.Ticks(20);
        rig.Get(walker).Cell.ShouldBe(pulled.To);               // it does not walk on from the old cell
    }

    [Fact]
    public void A_pull_ignores_prevents_move()
    {
        var rig = Rig();
        var player = rig.AddPlayer(C(2, 2));
        var monster = rig.AddMonster(Dummy, C(9, 2));
        rig.Ticks();
        Cast(rig, player, "skill.f_stun", monster);
        rig.Get(monster).CannotMove.ShouldBeTrue();

        Cast(rig, player, "skill.f_pull", monster);

        rig.Get(monster).Cell.ShouldBe(C(6, 2));
    }

    // ---- server: teleport with a mode -----------------------------------------------------------------------------

    [Fact]
    public void Behind_target_puts_the_caster_behind_its_target_and_the_rest_of_the_skill_runs()
    {
        var rig = Rig();
        var player = rig.AddPlayer(C(2, 4));
        var monster = rig.AddMonster(Dummy, C(6, 4));
        rig.Ticks();

        Cast(rig, player, "skill.f_backstab", monster);

        rig.Get(player).Cell.ShouldBe(C(7, 4));
        rig.Of<Teleported>().Single().ShouldBe(new Teleported(player, TestCombat.MapId, C(7, 4)));
        rig.Of<EntityEnteredMap>().Count(e => e.Entity == player && e.Reason == MapChangeReason.Warp).ShouldBe(1);
        rig.Of<DamageDealt>().Count(d => d.Source == player && d.Target == monster).ShouldBe(1);
        rig.Get(monster).Cell.ShouldBe(C(6, 4));

        Cast(rig, player, "skill.f_backstab", monster);         // again, now from the east: behind is the west side
        rig.Get(player).Cell.ShouldBe(C(5, 4));
    }

    [Fact]
    public void Behind_target_takes_the_next_free_cell_round_the_target_when_the_one_behind_is_blocked()
    {
        var grid = Pits(
            "..........",
            "..........",
            "......o...",
            "......o...",
            "..........");
        var rig = Rig(grid);
        var player = rig.AddPlayer(C(1, 2));
        var monster = rig.AddMonster(Dummy, C(5, 2));
        rig.Ticks();

        Cast(rig, player, "skill.f_backstab", monster);

        rig.Get(player).Cell.ShouldBe(C(6, 1));                 // e and se are pits: ne is next in the order
        rig.Of<Teleported>().Single().Cell.ShouldBe(C(6, 1));
    }

    [Fact]
    public void Behind_target_leaves_the_caster_where_it_is_when_the_target_is_enclosed_and_the_skill_still_hits()
    {
        var grid = Pits(
            "..........",
            "....ooo...",
            "....o.o...",
            "....ooo...",
            "..........");
        var rig = Rig(grid);
        var player = rig.AddPlayer(C(1, 2));
        var monster = rig.AddMonster(Dummy, C(5, 2));
        rig.Ticks();

        Cast(rig, player, "skill.f_backstab", monster);

        rig.Of<DamageDealt>().Count(d => d.Source == player && d.Target == monster).ShouldBe(1);   // the blink found no cell; the hit lands all the same
        rig.Of<SkillUsed>().Count.ShouldBe(1);
        rig.Get(player).Cell.ShouldBe(C(1, 2));
        rig.Of<Teleported>().ShouldBeEmpty();
    }

    [Fact]
    public void Away_moves_the_caster_straight_away_from_its_target_until_a_wall()
    {
        var grid = TestCombat.Grid([
            "............",
            "............",
            "#...........",
            "............",
        ]);
        var rig = Rig(grid);
        var player = rig.AddPlayer(C(5, 1));
        var monster = rig.AddMonster(Dummy, C(3, 1));
        var walled = rig.AddPlayer(C(2, 2));
        var other = rig.AddMonster(Dummy, C(4, 2));
        rig.Ticks();

        Cast(rig, player, "skill.f_retreat", monster);
        rig.Get(player).Cell.ShouldBe(C(8, 1));                 // free space: all 3 cells
        rig.Of<Teleported>().Single().ShouldBe(new Teleported(player, TestCombat.MapId, C(8, 1)));
        rig.Get(monster).Cell.ShouldBe(C(3, 1));

        Cast(rig, walled, "skill.f_retreat", other);
        rig.Get(walled).Cell.ShouldBe(C(1, 2));                 // the wall at (0, 2) stops it after one
        Cast(rig, walled, "skill.f_retreat", other);
        rig.Get(walled).Cell.ShouldBe(C(1, 2));
        rig.Of<Teleported>().Count.ShouldBe(2);                 // a blink that moves nothing raises nothing
    }

    [Fact]
    public void Away_without_a_target_moves_the_caster_opposite_to_its_facing()
    {
        var rig = Rig();
        var player = rig.AddPlayer(C(6, 5));
        rig.Ticks();
        rig.Get(player).Facing = Directions.E;

        Cast(rig, player, "skill.f_hop");
        rig.Get(player).Cell.ShouldBe(C(4, 5));

        rig.Get(player).Facing = Directions.Se;
        Cast(rig, player, "skill.f_hop");
        rig.Get(player).Cell.ShouldBe(C(2, 3));
    }

    // ---- server: safe zones ---------------------------------------------------------------------------------------

    [Fact]
    public void A_player_in_a_safe_zone_is_not_moved_by_the_other_side()
    {
        var rig = Rig(TestCombat.Open(16, 10, safe: [new GridRect(10, 0, 6, 10)]));
        var monster = rig.AddMonster(Dummy, C(2, 5));
        var player = rig.AddPlayer(C(8, 5));
        var sheltered = rig.AddPlayer(C(12, 3));
        rig.Ticks();

        // A hostile skill and a hostile area never reach a player in a safe zone (as before T-1005).
        rig.Instance.Events.Publish(new SkillRequested(monster, "skill.f_pull", 1, sheltered, null, rig.Now));
        rig.Ticks(2);
        rig.Of<SkillRefused>().Single().Reason.ShouldBe(SkillReasons.SafeZone);
        rig.Get(sheltered).Cell.ShouldBe(C(12, 3));

        // A status that pulls on every tick: it works outside the zone and stops moving its bearer once the bearer stands in it.
        Cast2(rig, monster, "skill.f_leash", player);
        rig.TickUntil(() => rig.Of<Pulled>().Count > 0, 20, "the first pull of the leash");
        rig.Of<Pulled>().ShouldAllBe(p => p.Source == monster && p.Target == player);
        rig.Ticks();
        rig.Get(player).Cell = C(12, 5);
        var before = rig.Of<Pulled>().Count;
        rig.Ticks(20);
        rig.Of<Pulled>().Count.ShouldBe(before);
        rig.Get(player).Cell.ShouldBe(C(12, 5));
        rig.Get(player).Statuses!.Find(Leash).ShouldNotBeNull();   // the status is still there: only the move is refused
    }

    [Fact]
    public void A_blink_may_enter_a_safe_zone_and_an_ally_may_pull_a_player_who_stands_in_one()
    {
        var rig = Rig(TestCombat.Open(16, 10, safe: [new GridRect(10, 0, 6, 10)]));
        var monster = rig.AddMonster(Dummy, C(6, 5));
        var player = rig.AddPlayer(C(8, 5));
        var friend = rig.AddPlayer(C(14, 2));
        rig.Ticks();

        Cast2(rig, player, "skill.f_retreat", monster);
        rig.Get(player).Cell.ShouldBe(C(11, 5));                // the caster's own move: into the zone
        rig.Of<Teleported>().Single().Cell.ShouldBe(C(11, 5));

        rig.Get(player).Cell = C(8, 2);
        Cast2(rig, player, "skill.f_rescue", friend);
        rig.Get(friend).Cell.ShouldBe(C(11, 2));                // its own side moves it, in the zone or not
        rig.Of<Pulled>().Single().ShouldBe(new Pulled(player, friend, C(14, 2), C(11, 2)));
    }

    /// <summary>As <see cref="Cast"/>, without the check that no skill was ever refused (the test above refused one on purpose).</summary>
    private static void Cast2(CombatRig rig, EntityId caster, string skill, EntityId target)
    {
        var refused = rig.Of<SkillRefused>().Count;
        rig.Instance.Events.Publish(new SkillRequested(caster, skill, 1, target, null, rig.Now));
        rig.Ticks(2);
        rig.Of<SkillRefused>().Count.ShouldBe(refused);
    }
}
