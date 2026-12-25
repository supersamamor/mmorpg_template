using System;

namespace Game.Shared.Stats
{
    /// <summary>
    /// Natural regeneration arithmetic (ARCHITECTURE §6.8): <c>hp_regen</c> / <c>sp_regen</c> are points per second of simulated time, and the fraction
    /// of a point is carried between steps so the total follows the rate exactly whatever the step length. One copy for the server's combat tick and the
    /// balance duel (T-1083). When regeneration pauses (<c>regen.out_of_combat_delay_ms</c>) is the caller's rule. Allocates nothing.
    /// </summary>
    public static class Regeneration
    {
        /// <summary>As <see cref="StatSheet"/>: a sum of 0.1 steps that is 4.9999999999 means 5.</summary>
        public const double FloorTolerance = 1e-9;

        /// <summary>
        /// <paramref name="current"/> after <paramref name="deltaMs"/> of regeneration at <paramref name="rate"/> points a second, never above
        /// <paramref name="max"/>. Nothing is banked while full or while the rate is not above 0 (the fraction is cleared), nor once max is reached.
        /// </summary>
        public static int Step(ref double fraction, double rate, long deltaMs, int current, int max)
        {
            if (current >= max || !(rate > 0))
            {
                fraction = 0;
                return current;
            }
            var total = fraction + rate * deltaMs / 1000.0;
            var whole = Math.Floor(total + FloorTolerance);
            fraction = Math.Max(0, total - whole);
            var next = (int)Math.Min(max, current + whole);
            if (next >= max) fraction = 0;
            return next;
        }
    }
}
