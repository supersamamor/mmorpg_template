using System.Text;
using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Input;
using Game.Client.Core.Net;
using Game.Client.Core.World;
using Game.Content.ClientExport;
using Game.Server.Net;
using Game.Shared.Protocol;
using Game.Shared.Random;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;
using ClientSession = Game.Client.Core.ClientSession;

namespace Game.Tests.Client;

/// <summary>
/// T-1064: walking by a held direction (the floating stick, a held finger, WASD in desktop builds). A direction is snapped to one of 8 with a dead zone and
/// hysteresis, turned into a cell a few steps ahead on walkable cells only, and sent as the usual <c>move</c>: again when it changes or the walk nears its end,
/// never more often than the minimum interval, and a stop within one cell when it is let go.
/// </summary>
public class SteeringTests
{
    private const double Speed = 4;
    private const double Frame = 1.0 / 60;
    private const long OwnId = 1;

    private static readonly MapGrid Grid = TestGrids.Parse(
        "............",
        "............",
        "......#.....",
        "............",
        "............",
        "............");

    private static GridCell C(int x, int y) => new(x, y);

    // ---- the direction: 8 ways, dead zone, hysteresis ----

    [Theory]
    [InlineData(0, -1, 0)]    // up the screen: north
    [InlineData(1, -1, 1)]
    [InlineData(1, 0, 2)]     // right: east
    [InlineData(1, 1, 3)]
    [InlineData(0, 1, 4)]     // down: south
    [InlineData(-1, 1, 5)]
    [InlineData(-1, 0, 6)]
    [InlineData(-1, -1, 7)]
    public void A_stick_points_one_of_eight_directions_in_the_grids_order(double x, double y, int expected)
    {
        var stick = new StickQuantizer();
        stick.Update(x, y, 0.25, 10).ShouldBe(expected);
        GridDirection.Name(expected).ShouldBe(GridDirection.FromStep((int)x, (int)y));
    }

    [Fact]
    public void Inside_the_dead_zone_there_is_no_direction_and_a_held_one_lets_go_a_little_inside_it()
    {
        var stick = new StickQuantizer();
        stick.Update(0.2, 0, 0.25, 10).ShouldBe(-1);
        stick.Update(0, 0, 0.25, 10).ShouldBe(-1);
        stick.Update(0.26, 0, 0.25, 10).ShouldBe(2);
        stick.Update(0.21, 0, 0.25, 10).ShouldBe(2, "held: it lets go only below 80% of the dead zone");
        stick.Update(0.19, 0, 0.25, 10).ShouldBe(-1);
        stick.Update(0.21, 0, 0.25, 10).ShouldBe(-1, "not held: the full dead zone again");
    }

    [Fact]
    public void A_held_direction_stays_past_its_slices_edge_by_the_hysteresis_and_no_further()
    {
        static (double X, double Y) At(double degrees) => (Math.Sin(degrees * Math.PI / 180), -Math.Cos(degrees * Math.PI / 180));

        var fresh = new StickQuantizer();
        var (x, y) = At(25);
        fresh.Update(x, y, 0.25, 10).ShouldBe(1, "25 degrees from north, met fresh, is north-east");

        var held = new StickQuantizer();
        held.Update(0, -1, 0.25, 10).ShouldBe(0);
        foreach (var degrees in new[] { 10.0, 22.6, 30, 32, -32, -25 })
        {
            (x, y) = At(degrees);
            held.Update(x, y, 0.25, 10).ShouldBe(0, $"{degrees} degrees: north is held (22.5 + 10)");
        }
        (x, y) = At(33);
        held.Update(x, y, 0.25, 10).ShouldBe(1, "past 32.5 degrees it turns");
        (x, y) = At(20);
        held.Update(x, y, 0.25, 10).ShouldBe(1, "and now north-east is held on the way back");
        (x, y) = At(12);
        held.Update(x, y, 0.25, 10).ShouldBe(0);

        var none = new StickQuantizer();
        none.Update(0, -1, 0.25, 0).ShouldBe(0);
        (x, y) = At(23);
        none.Update(x, y, 0.25, 0).ShouldBe(1, "with no hysteresis the slice's edge is the edge");
    }

    // ---- WASD ----

    [Fact]
    public void The_keys_make_eight_directions_and_opposite_keys_cancel()
    {
        KeyStick.Direction(true, false, false, false).ShouldBe(0);
        KeyStick.Direction(true, false, false, true).ShouldBe(1);
        KeyStick.Direction(false, false, false, true).ShouldBe(2);
        KeyStick.Direction(false, true, false, true).ShouldBe(3);
        KeyStick.Direction(false, true, false, false).ShouldBe(4);
        KeyStick.Direction(false, true, true, false).ShouldBe(5);
        KeyStick.Direction(false, false, true, false).ShouldBe(6);
        KeyStick.Direction(true, false, true, false).ShouldBe(7);
        KeyStick.Direction(false, false, false, false).ShouldBe(-1);
        KeyStick.Direction(true, true, false, false).ShouldBe(-1, "W and S cancel");
        KeyStick.Direction(false, false, true, true).ShouldBe(-1, "A and D cancel");
        KeyStick.Direction(true, true, true, true).ShouldBe(-1);
        KeyStick.Direction(true, true, false, true).ShouldBe(2, "W and S cancel and D is left");
    }

    // ---- the cell ahead ----

    [Fact]
    public void The_cell_ahead_is_the_farthest_walkable_one_and_stops_before_a_wall()
    {
        SteerAhead.Target(Grid, C(2, 2), 2, 3).ShouldBe(C(5, 2), "three steps east");
        SteerAhead.Target(Grid, C(4, 2), 2, 3).ShouldBe(C(5, 2), "the wall at (6,2): it stops before it");
        SteerAhead.Target(Grid, C(5, 2), 2, 3).ShouldBeNull("facing the wall: nothing to walk");
        SteerAhead.Target(Grid, C(10, 3), 2, 3).ShouldBe(C(11, 3), "the map's edge stops it too");
        SteerAhead.Target(Grid, C(2, 2), 3, 2).ShouldBe(C(4, 4), "a diagonal");
        SteerAhead.Target(Grid, C(2, 2), 2, 0).ShouldBeNull();
        SteerAhead.Target(Grid, C(2, 2), -1, 3).ShouldBeNull();
    }

    [Fact]
    public void A_diagonal_cuts_no_corner_and_slides_along_the_wall_when_it_cannot_step()
    {
        // From (5,3) north-east: (6,2) is the wall, so the diagonal step is not allowed; it slides east, as far as it may.
        SteerAhead.Target(Grid, C(5, 3), 1, 3).ShouldBe(C(8, 3));
        // From (5,1) south-east would pass the wall's corner at (6,2) diagonally: not allowed, it slides east.
        SteerAhead.Target(Grid, C(5, 1), 3, 3).ShouldBe(C(8, 1));
        // From (4,1) south-east: (5,2) is fine, then (6,3) cuts the corner of (6,2): one step only.
        SteerAhead.Target(Grid, C(4, 1), 3, 3).ShouldBe(C(5, 2));
        // Every cell it names is walkable.
        for (var x = 0; x < Grid.Width; x++)
            for (var y = 0; y < Grid.Height; y++)
                for (var d = 0; d < 8; d++)
                    if (Grid.IsWalkable(x, y) && SteerAhead.Target(Grid, C(x, y), d, 3) is { } cell)
                        Grid.IsWalkable(cell.X, cell.Y).ShouldBeTrue($"({x},{y}) {d}: {cell}");
    }

    // ---- when it sends ----

    private static ClientConfig Config() => new() { SteerLookAheadCells = 3, SteerRetargetCells = 1, SteerMinIntervalSeconds = 0.15 };

    [Fact]
    public void A_held_direction_sends_one_walk_then_again_only_near_its_end_or_on_a_turn()
    {
        var steer = new SteerController(Config());
        var first = steer.Update(2, C(1, 4), Grid, 0);
        first.Kind.ShouldBe(SteerOrderKind.Walk);
        first.Cell.ShouldBe(C(4, 4));
        steer.Update(2, C(1, 4), Grid, 0.5).Kind.ShouldBe(SteerOrderKind.None, "nothing new while it walks");
        steer.Update(2, C(2, 4), Grid, 0.6).Kind.ShouldBe(SteerOrderKind.None, "two cells from the end");
        var on = steer.Update(2, C(3, 4), Grid, 0.7);
        on.Kind.ShouldBe(SteerOrderKind.Walk, "within a cell of the end: the next cells, so it never stops");
        on.Cell.ShouldBe(C(6, 4));
        var turn = steer.Update(4, C(4, 4), Grid, 0.9);
        turn.Kind.ShouldBe(SteerOrderKind.Walk, "a turn goes at once");
        turn.Cell.ShouldBe(C(4, 5), "south: the map ends a row down");
        steer.Sent.ShouldBe(3);
    }

    [Fact]
    public void Orders_closer_than_the_minimum_interval_wait_and_the_newest_wins()
    {
        var steer = new SteerController(Config());
        steer.Update(2, C(1, 4), Grid, 0).Kind.ShouldBe(SteerOrderKind.Walk);
        steer.Update(4, C(1, 4), Grid, 0.05).Kind.ShouldBe(SteerOrderKind.None, "too soon");
        steer.Update(0, C(1, 4), Grid, 0.10).Kind.ShouldBe(SteerOrderKind.None, "still too soon");
        var late = steer.Update(0, C(1, 4), Grid, 0.15);
        late.Kind.ShouldBe(SteerOrderKind.Walk);
        late.Cell.ShouldBe(C(1, 1), "the direction held when it may send: north");
    }

    [Fact]
    public void A_wiggled_stick_stays_far_under_the_gateways_message_limit()
    {
        // The gateway's token bucket (GatewayOptions, read only): 20 messages a second on average, a burst of 40.
        const double GatewayPerSecond = 20;
        var config = Config();
        var steer = new SteerController(config);
        var stick = new StickQuantizer();
        var sends = new List<double>();
        var from = C(5, 4);
        for (var t = 0.0; t < 10; t += Frame)
        {
            // A thumb swung back and forth across three directions four times a second, and through the middle (let go) now and then.
            var degrees = 90 + 70 * Math.Sin(2 * Math.PI * 4 * t);
            var length = (int)(t * 3) % 5 == 4 ? 0.1 : 0.9;
            var direction = stick.Update(length * Math.Sin(degrees * Math.PI / 180), -length * Math.Cos(degrees * Math.PI / 180), config.JoystickDeadZone, config.JoystickHysteresisDegrees);
            var order = steer.Update(direction, from, Grid, t);
            if (order.Kind != SteerOrderKind.None) sends.Add(t);
        }
        sends.Count.ShouldBeGreaterThan(10, "it does walk");
        for (var i = 1; i < sends.Count; i++) (sends[i] - sends[i - 1]).ShouldBeGreaterThanOrEqualTo(config.SteerMinIntervalSeconds - 1e-6);
        var mostInASecond = 0;
        for (var i = 0; i < sends.Count; i++) mostInASecond = Math.Max(mostInASecond, sends.Count(s => s >= sends[i] && s < sends[i] + 1));
        mostInASecond.ShouldBeLessThanOrEqualTo((int)Math.Ceiling(1 / config.SteerMinIntervalSeconds));
        mostInASecond.ShouldBeLessThan((int)GatewayPerSecond / 2, "under half of the gateway's rate, so pings and taps fit beside it");
        sends.Count.ShouldBe(steer.Sent);
    }

    [Fact]
    public void Letting_go_sends_one_stop_and_nothing_after()
    {
        var steer = new SteerController(Config());
        steer.Update(-1, C(1, 4), Grid, 0).Kind.ShouldBe(SteerOrderKind.None, "nothing held, nothing walking: nothing to stop");
        steer.Update(2, C(1, 4), Grid, 0).Kind.ShouldBe(SteerOrderKind.Walk);
        steer.Walking.ShouldBeTrue();
        steer.Update(-1, C(2, 4), Grid, 0.05).Kind.ShouldBe(SteerOrderKind.None, "the stop waits for the interval too");
        var stop = steer.Update(-1, C(2, 4), Grid, 0.2);
        stop.Kind.ShouldBe(SteerOrderKind.Stop);
        steer.Walking.ShouldBeFalse();
        steer.Update(-1, C(2, 4), Grid, 0.5).Kind.ShouldBe(SteerOrderKind.None);
    }

    [Fact]
    public void At_a_wall_it_stops_once_and_does_not_ask_again_while_nothing_changes()
    {
        var steer = new SteerController(Config());
        steer.Update(2, C(3, 2), Grid, 0).Cell.ShouldBe(C(5, 2), "the wall at (6,2)");
        steer.Update(2, C(4, 2), Grid, 0.3).Kind.ShouldBe(SteerOrderKind.None, "a cell from the end, but the cells ahead cannot move on: it is on its way");
        steer.Update(2, C(5, 2), Grid, 0.6).Kind.ShouldBe(SteerOrderKind.Stop, "at the wall: one stop");
        for (var t = 0.8; t < 2; t += 0.1) steer.Update(2, C(5, 2), Grid, t).Kind.ShouldBe(SteerOrderKind.None, "and nothing more while it pushes on the wall");
        steer.Update(4, C(5, 2), Grid, 2.1).Cell.ShouldBe(C(5, 5), "a turn away from the wall walks again");

        var turn = new SteerController(Config());
        turn.Update(2, C(4, 1), Grid, 0).Cell.ShouldBe(C(7, 1));
        turn.Update(4, C(6, 1), Grid, 0.3).Kind.ShouldBe(SteerOrderKind.Stop, "turned into the wall while walking: it stops where the walk is");
        for (var t = 0.5; t < 2; t += 0.1) turn.Update(4, C(6, 1), Grid, t).Kind.ShouldBe(SteerOrderKind.None);
    }

    // ---- the drawing stops within one cell ----

    private static WorldView NewWorld()
    {
        var world = new WorldView(new ClientConfig { PredictionConfirmSeconds = 100 });
        world.ApplyWelcome(new WelcomeMessage(1, OwnId, Grid.MapId, 10));
        world.ApplySnapshot(new SnapshotMessage(0, Grid.MapId, OwnId, [new EntityRecord(OwnId, EntityKinds.Player, "job.a", C(0, 4), Directions.E, null, 0)]), 0);
        world.Advance(0);
        return world;
    }

    [Fact]
    public void Let_go_mid_walk_the_drawing_stops_on_the_cell_it_was_heading_to_and_the_servers_stop_there_agrees()
    {
        var world = NewWorld();
        var own = world.Find(OwnId)!;
        world.PredictWalk(Grid, C(6, 4), Speed, new PathLimits(32, 1000), 1).ShouldBeTrue();
        world.Advance(1 + 1.1 / Speed);                       // 1.1 cells along: drawn between (1,4) and (2,4)
        var released = own.X;
        world.SteerFrom.ShouldBe(C(2, 4));
        var stop = world.PredictStop(1 + 1.1 / Speed);
        stop.ShouldBe(C(2, 4));
        for (var t = 1 + 1.1 / Speed; t < 4; t += Frame) world.Advance(t);
        own.X.ShouldBe(2.5, 1e-9);
        (own.X - released).ShouldBeLessThanOrEqualTo(1, "within one cell of where it was let go");
        world.Predicting.ShouldBeTrue("until the server stops there too");

        // The server walked the old order from behind, then took the stop: its steps toward (2,4) agree and its stop there ends the prediction quietly.
        world.ApplyDelta(new DeltaMessage(1, [], [new ChangeRecord(OwnId, ChangedFields.Cell | ChangedFields.Next | ChangedFields.Speed, C(1, 4), null, C(2, 4), Speed, null)], []), 4);
        world.ApplyDelta(new DeltaMessage(2, [], [new ChangeRecord(OwnId, ChangedFields.Cell | ChangedFields.Next | ChangedFields.Speed, C(2, 4), null, null, 0, null)], []), 4.1);
        world.Advance(4.2);
        world.Predicting.ShouldBeFalse();
        world.PredictionCorrections.ShouldBe(0);
        own.X.ShouldBe(2.5, 1e-9);
    }

    [Fact]
    public void Without_a_prediction_the_stop_is_the_cell_the_server_walks_to()
    {
        var world = NewWorld();
        world.ApplyDelta(new DeltaMessage(1, [], [new ChangeRecord(OwnId, ChangedFields.Cell | ChangedFields.Next | ChangedFields.Speed, C(0, 4), null, C(1, 4), Speed, null)], []), 1);
        world.SteerFrom.ShouldBe(C(1, 4));
        world.PredictStop(1).ShouldBe(C(1, 4));
        var standing = NewWorld();
        standing.PredictStop(1).ShouldBe(C(0, 4), "standing: a move to its own cell stops it where it is");
    }

    // ---- the session sends the usual move ----

    [Fact]
    public void A_steer_sends_the_usual_move_predicted_without_the_tap_marker_and_a_stop_sends_a_move_to_the_next_cell()
    {
        var (session, socket) = Playing();
        socket.Push(new StatsMessage(0, [], [new DerivedRecord(DerivedStats.MoveSpeed, 4)]));
        session.Update(1, 1);
        var from = session.World.SteerFrom!.Value;
        var direction = Enumerable.Range(0, 8).First(d => SteerAhead.Target(session.SteerGrid!, from, d, 3) is { } far && GridDistance.Chebyshev(from, far) == 3);
        var target = SteerAhead.Target(session.SteerGrid!, from, direction, 3)!.Value;
        session.Steer(target, 1);
        socket.Sent.Last().ShouldBe($$"""{"type":"move","cell":[{{target.X}},{{target.Y}}]}""");
        session.World.Predicting.ShouldBeTrue("it starts at once, as a tap does");
        session.Ui.Marker.ShouldBeNull("no tap marker for a held direction");

        session.Update(1 + 0.3 / 4, 1 + 0.3 / 4);
        session.StopSteer(1 + 0.3 / 4);
        var next = new GridCell(from.X + GridDirection.StepXOf(direction), from.Y + GridDirection.StepYOf(direction));
        socket.Sent.Last().ShouldBe($$"""{"type":"move","cell":[{{next.X}},{{next.Y}}]}""");
        session.World.PredictedRoute[^1].ShouldBe(next);
    }

    [Fact]
    public void The_steering_settings_are_read_and_kept_in_range()
    {
        var config = new ClientConfig();
        config.JoystickEnabled.ShouldBeTrue();
        config.JoystickSwapSides.ShouldBeFalse();
        config.SteerLookAheadCells.ShouldBe(3);
        config.ApplyArgs(["--set", "joystick_enabled=0", "--set", "joystick_swap_sides=1", "--set", "joystick_dead_zone=2", "--set", "joystick_hysteresis_degrees=40",
            "--set", "steer_look_ahead_cells=0", "--set", "steer_min_interval_seconds=0.01", "--set", "joystick_radius_dp=500", "--set", "hold_move_seconds=0.3"]);
        config.JoystickEnabled.ShouldBeFalse();
        config.JoystickSwapSides.ShouldBeTrue();
        config.JoystickDeadZone.ShouldBe(0.9);
        config.JoystickHysteresisDegrees.ShouldBe(22.5);
        config.SteerLookAheadCells.ShouldBe(1);
        config.SteerMinIntervalSeconds.ShouldBe(0.1, "never more than one a tick");
        config.JoystickRadiusDp.ShouldBe(96);
        config.HoldMoveSeconds.ShouldBe(0.3);
        config.ApplyJson("""{"joystick_enabled": true}"""u8);
        config.JoystickEnabled.ShouldBeTrue();
    }

    [Fact]
    public void The_players_stick_choices_are_kept_on_the_device_and_otherwise_the_builds_default_applies()
    {
        var config = new ClientConfig { JoystickEnabled = true, JoystickSwapSides = false };
        var none = Game.Client.Core.Ui.UserPreferences.Parse("{}"u8);
        none.EffectiveJoystick(config).ShouldBeTrue();
        none.EffectiveStickRight(config).ShouldBeFalse();
        Encoding.UTF8.GetString(none.ToJson()).ShouldNotContain("joystick");
        none.Joystick = false;
        none.StickRight = true;
        var back = Game.Client.Core.Ui.UserPreferences.Parse(none.ToJson());
        back.EffectiveJoystick(config).ShouldBeFalse();
        back.EffectiveStickRight(config).ShouldBeTrue();
    }

    // ---- helpers ----

    private sealed class ScriptedSocket : IClientSocket
    {
        public readonly Queue<SocketEvent> Events = new();
        public readonly List<string> Sent = new();

        public void Open(string url) { }

        public void Send(byte[] utf8) => Sent.Add(Encoding.UTF8.GetString(utf8));

        public void Close() { }

        public bool TryDequeue(out SocketEvent socketEvent) => Events.TryDequeue(out socketEvent);

        public void Push(ServerMessage message) => Events.Enqueue(new SocketEvent(SocketEventKind.Message, message));
    }

    private static (ClientSession Session, ScriptedSocket Socket) Playing()
    {
        var file = ClientBundleExporter.Export(TestGrids.SampleContent);
        DisplayBundle.TryRead(file.FileBytes, out var bundle, out _).ShouldBe(BundleStatus.Ok);
        var socket = new ScriptedSocket();
        var session = new ClientSession(new ClientConfig { AllowCleartext = true }, bundle!, socket, new Pcg32Random(1));
        session.Login("Ada", 0);
        socket.Events.Enqueue(new SocketEvent(SocketEventKind.Opened));
        socket.Push(new WelcomeMessage(1, OwnId, "map.starter_meadow", 10, null, "secret-token"));
        socket.Push(new SnapshotMessage(1, "map.starter_meadow", OwnId, [new EntityRecord(OwnId, EntityKinds.Player, "job.wanderer", C(5, 5), Directions.N, null, 0)],
            new VitalsRecord(40, 40, 10, 10)));
        session.Update(0, 0);
        session.Connection.Phase.ShouldBe(ConnectionPhase.Online);
        socket.Sent.Clear();
        return (session, socket);
    }
}
