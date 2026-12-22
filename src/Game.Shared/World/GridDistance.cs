using System;

namespace Game.Shared.World
{
    /// <summary>Distances in cells. Ranges and AoE use Chebyshev distance (ARCHITECTURE §4).</summary>
    public static class GridDistance
    {
        /// <summary>Chebyshev distance: the number of 8-direction steps ignoring obstacles, <c>max(|dx|, |dy|)</c>.</summary>
        public static int Chebyshev(GridCell a, GridCell b)
        {
            var dx = Math.Abs((long)a.X - b.X);
            var dy = Math.Abs((long)a.Y - b.Y);
            var d = dx > dy ? dx : dy;
            return d > int.MaxValue ? int.MaxValue : (int)d;
        }

        /// <summary>
        /// The distance between two bodies (T-1043, "hit radius"): the Chebyshev distance of their cells less both radii, never below 0. A body of
        /// radius <c>r</c> is the square of cells within <c>r</c> of its own cell, so this is how many steps lie between the two squares' edges
        /// (1: they touch). With both radii 0 it is <see cref="Chebyshev"/>. A negative radius counts as 0.
        /// </summary>
        public static int Reach(GridCell a, int radiusA, GridCell b, int radiusB)
        {
            var d = (long)Chebyshev(a, b) - Math.Max(0, radiusA) - Math.Max(0, radiusB);
            return d < 0 ? 0 : (int)d;
        }

        /// <summary>The distance from a cell to a body of <paramref name="radius"/> around <paramref name="body"/>: <see cref="Reach(GridCell, int, GridCell, int)"/> with a point.</summary>
        public static int Reach(GridCell cell, GridCell body, int radius) => Reach(cell, 0, body, radius);

        /// <summary>True if <paramref name="b"/> is within <paramref name="range"/> cells (Chebyshev, inclusive) of <paramref name="a"/>.</summary>
        public static bool InRange(GridCell a, GridCell b, int range) => range >= 0 && Chebyshev(a, b) <= range;
    }
}
