using Game.Server.Events;
using Game.Server.World;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Server;

namespace Game.Tests.World;

/// <summary>
/// T-1063: the own character's predicted walk. The route is the server's own search (the same <see cref="Pathfinder"/> on the same grid), and the server's
/// reports either agree with it or end it: a refusal, a stop on another cell, a forced move, or no answer at all.
/// </summary>
public class MovePredictionTests
{
    private static readonly PathLimits Limits = TestGrids.Roomy;

    // A wall with a gap, so the route bends: the server's tie-breaking decides which way, and the prediction must make the same choice.
    private static readonly MapGrid Walled = TestGrids.Parse(
        "..........",
        "....#.....",
        "....#.....",
        "....#.....",
        "..........",
        "..........");

    private static MovePrediction Started(GridCell from, GridCell goal, int reach = 0, MapGrid? grid = null)
    {
        var prediction = new MovePrediction();
        prediction.Start(grid ?? Walled, from, goal, Limits, 0, reach).ShouldBe(PathStatus.Found);
        prediction.Active.ShouldBeTrue();
        return prediction;
    }

    private static GridCell C(int x, int y) => new(x, y);

    // ---- T-1064: a held direction let go ----

    [Fact]
    public void Stopping_on_the_cell_the_walk_heads_to_keeps_the_cells_it_knew_and_the_servers_stop_there_arrives()
    {
        new MovePrediction().StopAt(C(1, 0), 0).ShouldBeFalse("nothing predicted: nothing to stop");
        var prediction = Started(C(0, 0), C(3, 0));
        prediction.TryTakeNext(out _).ShouldBeTrue();
        prediction.StopAt(C(1, 0), 0.5).ShouldBeTrue();
        prediction.Goal.ShouldBe(C(1, 0));
        prediction.End.ShouldBe(C(1, 0));
        prediction.AllTaken.ShouldBeTrue("the step to it is already drawn");
        prediction.OnServerMove(C(0, 0), C(1, 0)).ShouldBe(PredictionVerdict.Agrees, "the server, behind, walks to the stop from a cell the walk knew");
        prediction.OnServerMove(C(1, 0), null).ShouldBe(PredictionVerdict.Arrived);
        var elsewhere = Started(C(0, 0), C(3, 0));
        elsewhere.StopAt(C(1, 0), 0);
        elsewhere.OnServerMove(C(0, 0), C(1, 0)).ShouldBe(PredictionVerdict.Agrees);
        elsewhere.OnServerMove(C(0, 0), null).ShouldBe(PredictionVerdict.Differs, "a stop on another cell after it agreed: corrected as before");
    }

    // ---- the same route as the server ----

    [Theory]
    [InlineData(0, 2, 9, 2)]
    [InlineData(2, 0, 7, 5)]
    [InlineData(9, 5, 0, 0)]
    [InlineData(3, 3, 5, 3)]
    public void The_route_is_the_cells_the_server_walks(int fromX, int fromY, int toX, int toY)
    {
        var walked = ServerWalk(Walled, C(fromX, fromY), C(toX, toY));
        var prediction = Started(C(fromX, fromY), C(toX, toY));
        prediction.Route.Skip(1).ShouldBe(walked);
        prediction.Route[0].ShouldBe(C(fromX, fromY));
        prediction.End.ShouldBe(C(toX, toY));
    }

    [Fact]
    public void On_a_shipped_map_the_route_is_the_cells_the_server_walks()
    {
        var grid = TestGrids.SampleGrid("map.starter_meadow");
        var walkable = new List<GridCell>();
        for (var y = 0; y < grid.Height; y += 3)
        for (var x = 0; x < grid.Width; x += 3)
            if (grid.IsWalkable(x, y)) walkable.Add(C(x, y));
        var checkedRoutes = 0;
        for (var i = 0; i + 7 < walkable.Count && checkedRoutes < 12; i += 7)
        {
            var from = walkable[i];
            var goal = walkable[(i * 13 + 5) % walkable.Count];
            var prediction = new MovePrediction();
            if (prediction.Start(grid, from, goal, TestGrids.SampleLimits, 0) != PathStatus.Found || !prediction.Active) continue;
            prediction.Route.Skip(1).ShouldBe(ServerWalk(grid, from, goal), $"{from} to {goal}");
            checkedRoutes++;
        }
        checkedRoutes.ShouldBeGreaterThan(5);
    }

    [Fact]
    public void An_attack_walk_ends_on_the_first_cell_within_reach()
    {
        var prediction = Started(C(0, 4), C(9, 4), reach: 2);
        prediction.End.ShouldBe(C(7, 4));
        new MovePrediction().Start(Walled, C(0, 4), C(2, 4), Limits, 0, reach: 2).ShouldBe(PathStatus.Found);   // already within reach: nothing to walk
        var inReach = new MovePrediction();
        inReach.Start(Walled, C(0, 4), C(2, 4), Limits, 0, reach: 2);
        inReach.Active.ShouldBeFalse();
    }

    [Fact]
    public void Nothing_is_predicted_without_a_path()
    {
        var prediction = new MovePrediction();
        prediction.Start(Walled, C(0, 0), C(4, 2), Limits, 0).ShouldBe(PathStatus.GoalNotWalkable);
        prediction.Active.ShouldBeFalse();
        prediction.Start(Walled, C(0, 0), C(9, 5), new PathLimits(3, 1000), 0).ShouldBe(PathStatus.TooLong);
        prediction.Active.ShouldBeFalse();
        prediction.Start(Walled, C(0, 0), C(0, 0), Limits, 0);
        prediction.Active.ShouldBeFalse();   // already there
    }

    [Fact]
    public void The_cells_are_taken_in_order_once()
    {
        var prediction = Started(C(0, 4), C(3, 4));
        var taken = new List<GridCell>();
        while (prediction.TryTakeNext(out var cell)) taken.Add(cell);
        taken.ShouldBe([C(1, 4), C(2, 4), C(3, 4)]);
        prediction.AllTaken.ShouldBeTrue();
    }

    // ---- agreeing ----

    [Fact]
    public void The_servers_steps_on_the_route_agree_and_its_stop_on_the_end_arrives()
    {
        var prediction = Started(C(0, 4), C(3, 4));
        prediction.Confirmed.ShouldBeFalse();
        prediction.OnServerMove(C(0, 4), C(1, 4)).ShouldBe(PredictionVerdict.Agrees);
        prediction.Confirmed.ShouldBeTrue();
        prediction.OnServerMove(C(1, 4), C(2, 4)).ShouldBe(PredictionVerdict.Agrees);
        prediction.OnServerMove(C(2, 4), C(3, 4)).ShouldBe(PredictionVerdict.Agrees);
        prediction.ServerArrived.ShouldBeFalse();
        prediction.OnServerMove(C(3, 4), null).ShouldBe(PredictionVerdict.Arrived);
        prediction.ServerArrived.ShouldBeTrue();
    }

    [Fact]
    public void A_late_answer_still_agrees_before_the_time_runs_out()
    {
        var prediction = Started(C(0, 4), C(3, 4));
        prediction.Expired(0.9, 1).ShouldBeFalse();
        prediction.OnServerMove(C(0, 4), C(1, 4)).ShouldBe(PredictionVerdict.Agrees);
        prediction.Expired(5, 1).ShouldBeFalse();   // confirmed: the time limit is for the first answer only
    }

    [Fact]
    public void No_answer_in_time_means_the_server_did_not_take_the_order()
    {
        var prediction = Started(C(0, 4), C(3, 4));
        prediction.Expired(1.01, 1).ShouldBeTrue();
    }

    [Fact]
    public void A_server_walk_searched_from_a_cell_behind_the_drawing_agrees()
    {
        // The drawing was ahead on an eastward walk and turned north-east from (3, 4); the server took the new order on (1, 4), two cells behind,
        // and its own search from there may take another way to the same goal.
        var prediction = Started(C(0, 4), C(6, 4));
        prediction.OnServerMove(C(0, 4), C(1, 4)).ShouldBe(PredictionVerdict.Agrees);
        prediction.Start(Walled, C(3, 4), C(8, 0), Limits, 1);
        prediction.Active.ShouldBeTrue();
        var server = new List<GridCell>();
        new Pathfinder().FindPath(Walled, C(1, 4), C(8, 0), Limits, server).ShouldBe(PathStatus.Found);
        prediction.OnServerMove(C(1, 4), server[0]).ShouldBe(PredictionVerdict.Agrees);
        var from = server[0];
        for (var i = 1; i < server.Count; i++)
        {
            prediction.OnServerMove(from, server[i]).ShouldBe(PredictionVerdict.Agrees, $"step to {server[i]}");
            from = server[i];
        }
        prediction.OnServerMove(C(8, 0), null).ShouldBe(PredictionVerdict.Arrived);
    }

    [Fact]
    public void Before_the_server_took_the_order_its_older_walk_is_ignored()
    {
        // The server is still on an older walk (north) when the tap predicts east from (0, 4).
        var prediction = Started(C(0, 4), C(3, 4));
        prediction.OnServerMove(C(0, 5), C(0, 4)).ShouldBe(PredictionVerdict.Ignored);
        prediction.OnServerMove(C(0, 5), null).ShouldBe(PredictionVerdict.Ignored);   // that older walk ended
        prediction.Active.ShouldBeTrue();
        prediction.OnServerMove(C(0, 4), C(1, 4)).ShouldBe(PredictionVerdict.Agrees);
    }

    // ---- differing ----

    [Fact]
    public void Another_way_after_the_server_took_the_order_differs()
    {
        var prediction = Started(C(0, 4), C(3, 4));
        prediction.OnServerMove(C(0, 4), C(1, 4)).ShouldBe(PredictionVerdict.Agrees);
        prediction.OnServerMove(C(1, 4), C(1, 3)).ShouldBe(PredictionVerdict.Differs);   // a re-path to another goal (a chase that followed its target)
    }

    [Fact]
    public void A_stop_on_another_cell_differs_once_the_order_was_taken()
    {
        var prediction = Started(C(0, 4), C(5, 4));
        prediction.OnServerMove(C(0, 4), C(1, 4)).ShouldBe(PredictionVerdict.Agrees);
        prediction.OnServerMove(C(2, 4), null).ShouldBe(PredictionVerdict.Differs);   // stunned or rooted on (2, 4)
    }

    [Fact]
    public void A_forced_move_differs()
    {
        var prediction = Started(C(0, 4), C(5, 4));
        prediction.OnServerMove(C(0, 4), C(1, 4)).ShouldBe(PredictionVerdict.Agrees);
        prediction.OnServerMove(C(1, 1), null).ShouldBe(PredictionVerdict.Differs);   // knocked back three cells
    }

    [Fact]
    public void A_refusal_of_the_goal_differs_and_one_of_an_older_tap_is_ignored()
    {
        var prediction = Started(C(0, 4), C(5, 4));
        prediction.OnRefused(C(2, 2)).ShouldBe(PredictionVerdict.Ignored);
        prediction.OnRefused(C(5, 4)).ShouldBe(PredictionVerdict.Differs);
        prediction.OnRefused(null).ShouldBe(PredictionVerdict.Differs);
    }

    [Fact]
    public void Cancelled_it_ignores_everything()
    {
        var prediction = Started(C(0, 4), C(5, 4));
        prediction.Cancel();
        prediction.Active.ShouldBeFalse();
        prediction.OnServerMove(C(3, 3), null).ShouldBe(PredictionVerdict.Ignored);
        prediction.OnRefused(null).ShouldBe(PredictionVerdict.Ignored);
        prediction.Expired(100, 1).ShouldBeFalse();
        prediction.TryTakeNext(out _).ShouldBeFalse();
    }

    [Fact]
    public void Once_warm_predicting_and_comparing_allocate_nothing()
    {
        var prediction = Started(C(0, 4), C(9, 4));
        prediction.OnServerMove(C(5, 4), C(6, 3));
        AllocationProbe.MinAllocatedBytes(() =>
        {
            prediction.Start(Walled, C(0, 4), C(9, 4), Limits, 0);
            while (prediction.TryTakeNext(out _)) { }
            prediction.OnServerMove(C(0, 4), C(1, 4));
            prediction.OnServerMove(C(5, 4), C(6, 3));
            prediction.OnServerMove(C(9, 4), null);
        }).ShouldBe(0);
    }

    // ---- helpers ----

    /// <summary>The cells the server's movement system reaches walking a player from <paramref name="from"/> to <paramref name="goal"/>.</summary>
    private static List<GridCell> ServerWalk(MapGrid grid, GridCell from, GridCell goal)
    {
        var pipeline = new SystemPipeline().Add(() => new MovementSystem(Limits));
        var world = new GameWorld([grid], pipeline, 1, new ManualClock(), new ListLog());
        var instance = world.GetInstance(grid.MapId);
        var id = world.Spawn(EntityKind.Player, grid.MapId, from, Directions.S);
        instance.Tick();
        instance.TryGetEntity(id, out var entity).ShouldBeTrue();
        var sheet = new StatSheet(DerivedStatFormulas.Compile(TestGrids.SampleContent.Formulas));
        sheet.Base.BaseLevel = 1;
        entity!.Stats = sheet;
        var reached = new List<GridCell>();
        instance.Events.Subscribe<CellReached>(e => reached.Add(e.Cell));
        world.TryEnqueue(new MoveTo(id, goal)).ShouldBe(EnqueueResult.Accepted);
        for (var i = 0; i < 2000 && !(entity.Cell.X == goal.X && entity.Cell.Y == goal.Y); i++) instance.Tick();
        instance.Tick();   // events are dispatched on the tick after they were raised
        instance.Tick();
        return reached;
    }
}
