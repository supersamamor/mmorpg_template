using System;
using System.Collections.Generic;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Shared.LiveEvents
{
    /// <summary>Something wrong with a live event definition: where (a YAML path inside the definition) and what.</summary>
    public readonly struct LiveEventProblem
    {
        /// <summary>Creates a problem.</summary>
        public LiveEventProblem(string path, string message)
        {
            Path = path;
            Message = message;
        }

        /// <summary>YAML path inside the definition, e.g. <c>bonuses[1].percent</c>.</summary>
        public string Path { get; }

        /// <summary>What is wrong.</summary>
        public string Message { get; }
    }

    /// <summary>
    /// The rules of live events (T-1015, ARCHITECTURE §6.13), pure: what a definition must hold, how the bonuses of the events active at once add up, and how a
    /// bonus changes an amount or a chance. The server's systems read the sums; nothing here knows the clock or who is playing.
    /// </summary>
    public static class LiveEventRules
    {
        /// <summary>The highest <c>percent</c> of one bonus, and the highest <c>events.max_bonus_percent</c>: ten times the amount.</summary>
        public const int MaxPercent = 1000;

        /// <summary>The longest announcement of an event: what the announcement line holds.</summary>
        public const int MaxAnnouncementLength = AnnouncementKinds.MaxTextLength;

        /// <summary>
        /// Every problem of a definition: a name, bonuses of a known kind with a percent from 1 to <see cref="MaxPercent"/> and no kind twice, announcements of one line
        /// within <see cref="MaxAnnouncementLength"/>. An unknown schedule is the reference rule's.
        /// </summary>
        public static IEnumerable<LiveEventProblem> Problems(LiveEventDef def)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));
            if (string.IsNullOrWhiteSpace(def.Name)) yield return new LiveEventProblem("name", "an event needs a name: players are told it");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < def.Bonuses.Count; i++)
            {
                var bonus = def.Bonuses[i];
                if (BonusKinds.IndexOf(bonus.Kind) < 0)
                    yield return new LiveEventProblem("bonuses[" + i + "].kind", "'" + bonus.Kind + "' is not a bonus kind (" + string.Join(", ", BonusKinds.All.Ordered) + ")");
                else if (!seen.Add(bonus.Kind))
                    yield return new LiveEventProblem("bonuses[" + i + "].kind", "'" + bonus.Kind + "' is listed twice");
                if (bonus.Percent < 1 || bonus.Percent > MaxPercent)
                    yield return new LiveEventProblem("bonuses[" + i + "].percent", "must be from 1 to " + MaxPercent);
            }
            foreach (var problem in Announcement("start_announcement", def.StartAnnouncement)) yield return problem;
            foreach (var problem in Announcement("end_announcement", def.EndAnnouncement)) yield return problem;
        }

        private static IEnumerable<LiveEventProblem> Announcement(string path, string? text)
        {
            if (text == null) yield break;
            if (text.Trim().Length == 0) yield return new LiveEventProblem(path, "is empty: leave it out to say nothing");
            else if (text.Length > MaxAnnouncementLength) yield return new LiveEventProblem(path, "is " + text.Length + " characters; an announcement holds " + MaxAnnouncementLength);
            else if (text.IndexOfAny(new[] { '\n', '\r', '\t' }) >= 0) yield return new LiveEventProblem(path, "must be one line");
        }

        /// <summary>Adds one event's bonuses to <paramref name="sums"/> (one value per "Bonus kinds" term, in order), cutting each at <paramref name="maxPercent"/>.</summary>
        public static void Add(LiveEventDef def, int[] sums, int maxPercent)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));
            if (sums == null) throw new ArgumentNullException(nameof(sums));
            var cap = Math.Max(0, Math.Min(maxPercent, MaxPercent));
            for (var i = 0; i < def.Bonuses.Count; i++)
            {
                var index = BonusKinds.IndexOf(def.Bonuses[i].Kind);
                if (index < 0 || def.Bonuses[i].Percent <= 0) continue;
                sums[index] = (int)Math.Min(cap, (long)sums[index] + def.Bonuses[i].Percent);
            }
        }

        /// <summary>
        /// <paramref name="amount"/> with <paramref name="percent"/> more, rounded down: 100 at 20 is 120, 7 at 20 is 8. At 0 (or below), and for an amount of 0 or
        /// less, the amount itself, so nothing changes while no event is on. Never overflows: the result stops at <see cref="long.MaxValue"/>.
        /// </summary>
        public static long Apply(long amount, int percent)
        {
            if (percent <= 0 || amount <= 0) return amount;
            var whole = amount / 100;
            var rest = amount % 100;
            var extra = whole > long.MaxValue / percent ? long.MaxValue : whole * percent + rest * percent / 100;
            return long.MaxValue - amount < extra ? long.MaxValue : amount + extra;
        }

        /// <summary>A drop chance (0 to 1) with <paramref name="percent"/> more, never above 1. At 0 the chance itself, bit for bit.</summary>
        public static double ApplyChance(double chance, int percent)
        {
            if (percent <= 0) return chance;
            return Math.Min(1.0, chance * (100 + percent) / 100.0);
        }
    }
}
