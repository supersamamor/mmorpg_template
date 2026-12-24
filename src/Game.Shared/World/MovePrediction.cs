using System.Collections.Generic;

namespace Game.Shared.World
{
    /// <summary>What a report from the server means for a predicted walk (<see cref="MovePrediction"/>).</summary>
    public enum PredictionVerdict
    {
        /// <summary>Nothing is predicted, or the report is about an older order the server has not replaced yet: nothing to do.</summary>
        Ignored,

        /// <summary>The server walks the predicted way, or another way to the same goal from a cell the walk knows: keep drawing the prediction.</summary>
        Agrees,

        /// <summary>The server's walk ended on the predicted end cell: the prediction may end once it is drawn there too.</summary>
        Arrived,

        /// <summary>
        /// The server does something else: it refused the order, stopped on another cell, was moved, or never answered. The prediction ends and the server's
        /// position is drawn.
        /// </summary>
        Differs,
    }

    /// <summary>
    /// The own character's predicted walk (T-1063, ARCHITECTURE §7). A tap asks the server to walk to a cell, as before; the client also searches the same path
    /// with the same <see cref="Pathfinder"/> on its copy of the map's walkable cells and draws it at once, instead of waiting a round trip, a tick and the render
    /// delay. The server stays the authority: this class only says whether what the server then reports agrees with the drawing. It never decides where the
    /// character is, and nothing it says is sent.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Agreeing.</b> A server step (cell to next) agrees when it is a step of the predicted route, or of the route the server is known to walk; or when it starts
    /// on a cell the walk knows (the route, the route it replaced, a cell the server reported since the tap) and the path from there to the goal begins with that
    /// step: that is the server's own search of the same order from a cell behind the drawing (a tap while walking), and it ends on the same goal. A stop agrees
    /// only on the predicted end cell.
    /// </para>
    /// <para>
    /// <b>Before the first agreement</b> the server may still be walking the order the tap replaced: what does not agree is ignored, not taken as a difference.
    /// A refusal of the goal, or no agreement within the caller's time (<see cref="Expired"/>), is a difference.
    /// </para>
    /// <para>
    /// Pure and deterministic: no clock (time is a parameter), no I/O. After the first use the lists are warm and nothing allocates. Not thread-safe.
    /// </para>
    /// </remarks>
    public sealed class MovePrediction
    {
        // Cells the walk knows besides its route: the route it replaced and the cells the server reported since the tap. Bounded; the oldest goes first.
        private const int KnownCapacity = 64;

        private readonly Pathfinder _pathfinder = new Pathfinder();
        private readonly List<GridCell> _route = new List<GridCell>();
        private readonly List<GridCell> _serverRoute = new List<GridCell>();
        private readonly List<GridCell> _known = new List<GridCell>();
        private readonly List<GridCell> _scratch = new List<GridCell>();
        private MapGrid? _grid;
        private PathLimits _limits;
        private int _taken;
        private double _startedAt;

        /// <summary>True while a walk is predicted.</summary>
        public bool Active { get; private set; }

        /// <summary>True once the server reported something that agrees with the walk (it took the order).</summary>
        public bool Confirmed { get; private set; }

        /// <summary>True once the server's walk ended on <see cref="End"/>.</summary>
        public bool ServerArrived { get; private set; }

        /// <summary>The cell that was asked for (for an attack, the target's cell).</summary>
        public GridCell Goal { get; private set; }

        /// <summary>The last cell of the predicted route; meaningful while <see cref="Active"/>.</summary>
        public GridCell End => _route[_route.Count - 1];

        /// <summary>The predicted route: the cell it starts from, then each cell walked to.</summary>
        public IReadOnlyList<GridCell> Route => _route;

        /// <summary>True when every cell of the route was taken by <see cref="TryTakeNext"/>.</summary>
        public bool AllTaken => _taken >= _route.Count;

        /// <summary>
        /// Predicts a walk from <paramref name="from"/> (the cell the drawn character stands on or is walking to) to <paramref name="goal"/>, with the server's own
        /// search. With <paramref name="reach"/> above 0 the walk ends on the first cell within that many cells (Chebyshev) of the goal, as an attack's walk does.
        /// A prediction already running is replaced, and its cells are kept as known cells. Returns the search's status; anything but
        /// <see cref="PathStatus.Found"/> with at least one step leaves nothing predicted (<see cref="Active"/> false), and the caller draws the server's walk.
        /// </summary>
        /// <param name="grid">The map's walkable cells (the client's copy of the server's grid).</param>
        /// <param name="from">Where the walk starts.</param>
        /// <param name="goal">The cell asked for.</param>
        /// <param name="limits">Search bounds.</param>
        /// <param name="now">The caller's clock, in seconds.</param>
        /// <param name="reach">0 for a walk onto the goal; above 0 for a walk that ends within that many cells of it.</param>
        public PathStatus Start(MapGrid grid, GridCell from, GridCell goal, PathLimits limits, double now, int reach = 0)
        {
            if (Active)
            {
                for (var i = 0; i < _route.Count; i++) Remember(_route[i]);
            }
            else
            {
                _known.Clear();
            }
            _route.Clear();
            _serverRoute.Clear();
            Active = Confirmed = ServerArrived = false;
            _taken = 0;

            if (reach > 0 && GridDistance.Chebyshev(from, goal) <= reach)
            {
                _known.Clear();
                return PathStatus.Found;   // already within reach: nothing to walk
            }
            var status = _pathfinder.FindPath(grid, from, goal, limits, _scratch);
            if (status != PathStatus.Found || _scratch.Count == 0)
            {
                _known.Clear();
                return status;
            }

            _route.Add(from);
            for (var i = 0; i < _scratch.Count; i++)
            {
                _route.Add(_scratch[i]);
                if (reach > 0 && GridDistance.Chebyshev(_scratch[i], goal) <= reach) break;
            }
            _taken = 1;   // the start is where it already is
            _grid = grid;
            _limits = limits;
            _startedAt = now;
            Goal = goal;
            Active = true;
            return status;
        }

        /// <summary>
        /// T-1064: the walk stops on <paramref name="cell"/>, the cell the drawn walk is heading to (a held direction was let go): the route ends there, the
        /// cells it had are kept as known cells (the server's walk toward the new end from any of them agrees), and the server's stop there arrives. False when
        /// nothing is predicted.
        /// </summary>
        public bool StopAt(GridCell cell, double now)
        {
            if (!Active) return false;
            for (var i = 0; i < _route.Count; i++) Remember(_route[i]);
            for (var i = 0; i < _serverRoute.Count; i++) Remember(_serverRoute[i]);
            _route.Clear();
            _serverRoute.Clear();
            _route.Add(cell);
            _taken = 1;
            _startedAt = now;
            Goal = cell;
            Confirmed = ServerArrived = false;
            return true;
        }

        /// <summary>
        /// Remembers where the server says the character is right now (its last reached cell and the cell it walks to), so that a server walk re-searched from
        /// there can agree. Call it when a prediction starts while the server's walk is not the drawn one.
        /// </summary>
        public void KnowServerCell(GridCell cell, GridCell? next)
        {
            if (!Active) return;
            Remember(cell);
            if (next is { } n) Remember(n);
        }

        /// <summary>The next cell of the route to draw, in order; false when all were taken or nothing is predicted.</summary>
        public bool TryTakeNext(out GridCell cell)
        {
            cell = default;
            if (!Active || _taken >= _route.Count) return false;
            cell = _route[_taken++];
            return true;
        }

        /// <summary>
        /// The server reported the character on <paramref name="cell"/>, walking to <paramref name="next"/> (null: standing). Says whether that agrees with
        /// the prediction. A forced move (knock-back, pull, a warp on the map) is a cell the walk does not know, so it differs once the server took the order.
        /// </summary>
        public PredictionVerdict OnServerMove(GridCell cell, GridCell? next)
        {
            if (!Active) return PredictionVerdict.Ignored;
            if (next is { } n)
            {
                if (IsStep(_route, cell, n) || IsStep(_serverRoute, cell, n)) return Agree();
                if (Knows(cell) && _grid is not null && _pathfinder.FindPath(_grid, cell, Goal, _limits, _scratch) == PathStatus.Found
                    && _scratch.Count > 0 && Same(_scratch[0], n))
                {
                    // The server searched the same order from a cell behind the drawing: its route ends on the same goal. Steps of it agree from now on.
                    _serverRoute.Clear();
                    _serverRoute.Add(cell);
                    _serverRoute.AddRange(_scratch);
                    return Agree();
                }
                if (Confirmed) return PredictionVerdict.Differs;
                Remember(cell);
                Remember(n);
                return PredictionVerdict.Ignored;
            }

            if (Same(cell, End))
            {
                Confirmed = true;
                ServerArrived = true;
                return PredictionVerdict.Arrived;
            }
            if (Confirmed) return PredictionVerdict.Differs;
            Remember(cell);
            return PredictionVerdict.Ignored;
        }

        /// <summary>
        /// The server refused a move to <paramref name="cell"/> (null: the cell is not named). A refusal of the predicted goal is a difference; one of an older
        /// tap is ignored.
        /// </summary>
        public PredictionVerdict OnRefused(GridCell? cell)
        {
            if (!Active) return PredictionVerdict.Ignored;
            if (cell is { } c && !Same(c, Goal)) return PredictionVerdict.Ignored;
            return PredictionVerdict.Differs;
        }

        /// <summary>True when the server has not agreed with the walk within <paramref name="seconds"/> of its start: it did not take the order.</summary>
        public bool Expired(double now, double seconds) => Active && !Confirmed && now - _startedAt > seconds;

        /// <summary>Ends the prediction (it arrived, differed, or the character was reset).</summary>
        public void Cancel()
        {
            Active = Confirmed = ServerArrived = false;
            _route.Clear();
            _serverRoute.Clear();
            _known.Clear();
            _taken = 0;
        }

        private PredictionVerdict Agree()
        {
            Confirmed = true;
            return PredictionVerdict.Agrees;
        }

        private bool Knows(GridCell cell) => IndexOf(_route, cell) >= 0 || IndexOf(_serverRoute, cell) >= 0 || IndexOf(_known, cell) >= 0;

        private void Remember(GridCell cell)
        {
            if (IndexOf(_known, cell) >= 0) return;
            if (_known.Count == KnownCapacity) _known.RemoveAt(0);
            _known.Add(cell);
        }

        private static bool IsStep(List<GridCell> route, GridCell from, GridCell to)
        {
            for (var i = 0; i + 1 < route.Count; i++)
                if (Same(route[i], from) && Same(route[i + 1], to)) return true;
            return false;
        }

        private static int IndexOf(List<GridCell> cells, GridCell cell)
        {
            for (var i = 0; i < cells.Count; i++)
                if (Same(cells[i], cell)) return i;
            return -1;
        }

        private static bool Same(GridCell a, GridCell b) => a.X == b.X && a.Y == b.Y;
    }
}
