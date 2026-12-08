using System;
using System.Collections.Generic;
using Game.Shared.Definitions;
using Game.Shared.LiveEvents;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Shared.Duo
{
    /// <summary>Something wrong with the <c>duo</c> section of <c>balance.yaml</c>: where (a YAML path from <c>duo</c>) and what.</summary>
    public readonly struct DuoProblem
    {
        /// <summary>Creates a problem.</summary>
        public DuoProblem(string path, string message)
        {
            Path = path;
            Message = message;
        }

        /// <summary>YAML path, e.g. <c>duo.levels[1].affinity</c>.</summary>
        public string Path { get; }

        /// <summary>What is wrong.</summary>
        public string Message { get; }
    }

    /// <summary>
    /// A bond's affinity as the rules change it (T-1019): the total, the game day the day's points are of, those points (before any bonus), and the game day of the
    /// last check-in (<see cref="DuoRules.NoDay"/> before the first).
    /// </summary>
    public sealed class DuoAffinity
    {
        /// <summary>The bond's affinity: never below 0, never above the last level's.</summary>
        public long Affinity { get; set; }

        /// <summary>The game day <see cref="DayPoints"/> are of.</summary>
        public long Day { get; set; }

        /// <summary>The points counted on <see cref="Day"/>, before any bonus: never above <c>duo.affinity.daily_cap</c>.</summary>
        public int DayPoints { get; set; }

        /// <summary>The game day of the last check-in, or <see cref="DuoRules.NoDay"/>.</summary>
        public long CheckInDay { get; set; } = DuoRules.NoDay;
    }

    /// <summary>
    /// The duo bond's rules (T-1019, ARCHITECTURE §6.16), pure: what the <c>duo</c> section must hold, what a profile card may say, which level an affinity is, what a
    /// level unlocks, and how points become affinity under the daily cap and a live event's bonus. Nothing here knows who plays, the clock or the database.
    /// </summary>
    public static class DuoRules
    {
        /// <summary>"No game day yet": the check-in day of a bond that never checked in.</summary>
        public const long NoDay = -1;

        /// <summary>The longest option list, and the most tags a card may be allowed.</summary>
        public const int MaxOptions = 32;

        /// <summary>The longest option, level or teleport name, in characters.</summary>
        public const int MaxNameLength = 24;

        /// <summary>The longest option id, in characters.</summary>
        public const int MaxIdLength = 40;

        /// <summary>The largest page size of the discover list.</summary>
        public const int MaxPageSize = 20;

        /// <summary>Every problem of the section, in a fixed order; none for a section that can run. Ids of other definitions (the status, the skill) are checked by the validator.</summary>
        public static IEnumerable<DuoProblem> Problems(DuoBalanceDef duo)
        {
            if (duo == null) throw new ArgumentNullException(nameof(duo));
            foreach (var p in Options("duo.playstyles", duo.Playstyles, DuoOptionPrefixes.Playstyle)) yield return p;
            foreach (var p in Options("duo.shifts", duo.Shifts, DuoOptionPrefixes.Shift)) yield return p;
            foreach (var p in Options("duo.voices", duo.Voices, DuoOptionPrefixes.Voice)) yield return p;
            foreach (var p in Options("duo.tags", duo.Tags, DuoOptionPrefixes.Tag)) yield return p;
            if (duo.MaxTags < 0 || duo.MaxTags > MaxOptions) yield return new DuoProblem("duo.max_tags", "must be from 0 to " + MaxOptions + ".");
            if (duo.AskTimeoutMs <= 0) yield return new DuoProblem("duo.ask_timeout_ms", "must be above 0.");
            if (duo.RebondCooldownMs < 0) yield return new DuoProblem("duo.rebond_cooldown_ms", "must not be negative.");
            if (duo.Range < 0) yield return new DuoProblem("duo.range", "must not be negative.");
            if (duo.DiscoverPageSize < 1 || duo.DiscoverPageSize > MaxPageSize) yield return new DuoProblem("duo.discover_page_size", "must be from 1 to " + MaxPageSize + ".");
            if (duo.Affinity.PerKill < 0) yield return new DuoProblem("duo.affinity.per_kill", "must not be negative.");
            if (duo.Affinity.CheckIn < 0) yield return new DuoProblem("duo.affinity.check_in", "must not be negative.");
            if (duo.Affinity.DailyCap <= 0) yield return new DuoProblem("duo.affinity.daily_cap", "must be above 0.");
            for (var i = 0; i < duo.Levels.Count; i++)
            {
                var level = duo.Levels[i];
                var at = "duo.levels[" + i + "]";
                if (level == null)
                {
                    yield return new DuoProblem(at, "must not be empty.");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(level.Name) || level.Name.Length > MaxNameLength)
                    yield return new DuoProblem(at + ".name", "a level needs a name of at most " + MaxNameLength + " characters.");
                if (i == 0 && level.Affinity != 0) yield return new DuoProblem(at + ".affinity", "the first level starts at 0: a new bond is of that level.");
                if (i > 0 && duo.Levels[i - 1] != null && level.Affinity <= duo.Levels[i - 1].Affinity)
                    yield return new DuoProblem(at + ".affinity", "each level starts above the one before it.");
            }
            var levels = Math.Max(1, duo.Levels.Count);
            if (duo.ExpStatus != null && (duo.ExpStatus.Level < 1 || duo.ExpStatus.Level > levels))
                yield return new DuoProblem("duo.exp_status.level", "must be a level the bond has (1 to " + levels + ").");
            if (duo.Teleport != null)
            {
                if (duo.Teleport.Level < 1 || duo.Teleport.Level > levels) yield return new DuoProblem("duo.teleport.level", "must be a level the bond has (1 to " + levels + ").");
                if (string.IsNullOrWhiteSpace(duo.Teleport.Name) || duo.Teleport.Name.Length > MaxNameLength)
                    yield return new DuoProblem("duo.teleport.name", "the teleport needs a name of at most " + MaxNameLength + " characters.");
                if (duo.Teleport.CooldownMs < 0) yield return new DuoProblem("duo.teleport.cooldown_ms", "must not be negative.");
            }
            if (duo.Revive != null)
            {
                if (duo.Revive.Level < 1 || duo.Revive.Level > levels) yield return new DuoProblem("duo.revive.level", "must be a level the bond has (1 to " + levels + ").");
                if (duo.Revive.CooldownMs < 0) yield return new DuoProblem("duo.revive.cooldown_ms", "must not be negative.");
            }
        }

        private static IEnumerable<DuoProblem> Options(string path, IReadOnlyList<DuoOptionDef> options, string prefix)
        {
            if (options.Count > MaxOptions) yield return new DuoProblem(path, "at most " + MaxOptions + " options.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < options.Count; i++)
            {
                var option = options[i];
                var at = path + "[" + i + "]";
                if (option == null)
                {
                    yield return new DuoProblem(at, "must not be empty.");
                    continue;
                }
                if (!IsOptionId(option.Id, prefix))
                    yield return new DuoProblem(at + ".id", "an option id is '" + prefix + "' and lower-case letters, digits or underscores, at most " + MaxIdLength + " characters in all.");
                else if (!seen.Add(option.Id)) yield return new DuoProblem(at + ".id", "'" + option.Id + "' is listed twice.");
                if (string.IsNullOrWhiteSpace(option.Name) || option.Name.Length > MaxNameLength)
                    yield return new DuoProblem(at + ".name", "an option needs a name of at most " + MaxNameLength + " characters.");
            }
        }

        private static bool IsOptionId(string? id, string prefix)
        {
            if (id == null || id.Length <= prefix.Length || id.Length > MaxIdLength || !id.StartsWith(prefix, StringComparison.Ordinal)) return false;
            for (var i = prefix.Length; i < id.Length; i++)
            {
                var c = id[i];
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_')) return false;
            }
            return true;
        }

        // ---- the profile card -----------------------------------------------------------------------------------------------------------------

        /// <summary>A card that says nothing and is not looking: what a character has before it fills one in.</summary>
        public static DuoCardRecord EmptyCard { get; } = new DuoCardRecord(null, null, null, Array.Empty<string>(), false);

        /// <summary>
        /// Null when <paramref name="card"/> may be stored: each of playstyle, shift and voice is absent or one of the content's options, every tag is one of the
        /// content's, none twice, at most <c>duo.max_tags</c> of them. Otherwise <see cref="DuoReasons.InvalidCard"/>. There is no free text to check.
        /// </summary>
        public static string? CheckCard(DuoBalanceDef duo, DuoCardRecord? card)
        {
            if (duo == null) throw new ArgumentNullException(nameof(duo));
            if (card == null) return DuoReasons.InvalidCard;
            if (!Known(duo.Playstyles, card.Playstyle) || !Known(duo.Shifts, card.Shift) || !Known(duo.Voices, card.Voice)) return DuoReasons.InvalidCard;
            var tags = card.Tags;
            if (tags == null || tags.Count > duo.MaxTags) return DuoReasons.InvalidCard;
            for (var i = 0; i < tags.Count; i++)
            {
                if (tags[i] == null || !Has(duo.Tags, tags[i])) return DuoReasons.InvalidCard;
                for (var j = 0; j < i; j++)
                    if (string.Equals(tags[i], tags[j], StringComparison.Ordinal)) return DuoReasons.InvalidCard;
            }
            return null;
        }

        /// <summary>
        /// <paramref name="card"/> as the content of today reads it: an option the content no longer has is left out (a stored card outlives a content change), tags
        /// beyond <c>duo.max_tags</c> and repeated ones are dropped, the tags in the content's order.
        /// </summary>
        public static DuoCardRecord Clean(DuoBalanceDef duo, DuoCardRecord? card)
        {
            if (duo == null) throw new ArgumentNullException(nameof(duo));
            if (card == null) return EmptyCard;
            var tags = new List<string>();
            for (var i = 0; i < duo.Tags.Count && tags.Count < duo.MaxTags; i++)
                if (card.Tags != null && Contains(card.Tags, duo.Tags[i].Id)) tags.Add(duo.Tags[i].Id);
            return new DuoCardRecord(Has(duo.Playstyles, card.Playstyle) ? card.Playstyle : null, Has(duo.Shifts, card.Shift) ? card.Shift : null,
                Has(duo.Voices, card.Voice) ? card.Voice : null, tags, card.Looking);
        }

        private static bool Known(IReadOnlyList<DuoOptionDef> options, string? id) => id == null || Has(options, id);

        private static bool Has(IReadOnlyList<DuoOptionDef> options, string? id)
        {
            if (id == null) return false;
            for (var i = 0; i < options.Count; i++)
                if (string.Equals(options[i].Id, id, StringComparison.Ordinal)) return true;
            return false;
        }

        private static bool Contains(IReadOnlyList<string> list, string id)
        {
            for (var i = 0; i < list.Count; i++)
                if (string.Equals(list[i], id, StringComparison.Ordinal)) return true;
            return false;
        }

        // ---- levels and unlocks ---------------------------------------------------------------------------------------------------------------

        /// <summary>The level (1-based) of a bond with <paramref name="affinity"/>: the highest whose start it has reached; 1 when the content lists no levels.</summary>
        public static int LevelOf(DuoBalanceDef duo, long affinity)
        {
            if (duo == null) throw new ArgumentNullException(nameof(duo));
            var level = 1;
            for (var i = 1; i < duo.Levels.Count; i++)
                if (affinity >= duo.Levels[i].Affinity) level = i + 1;
            return level;
        }

        /// <summary>The most affinity a bond holds: the last level's start (0 when the content lists no levels: nothing is left to earn).</summary>
        public static long MaxAffinity(DuoBalanceDef duo)
        {
            if (duo == null) throw new ArgumentNullException(nameof(duo));
            return duo.Levels.Count == 0 ? 0 : Math.Max(0, duo.Levels[duo.Levels.Count - 1].Affinity);
        }

        /// <summary>The level (1-based) that unlocks <paramref name="unlock"/> (a "Duo unlocks" term), or 0 when the content has none of it.</summary>
        public static int UnlockLevel(DuoBalanceDef duo, string unlock)
        {
            if (duo == null) throw new ArgumentNullException(nameof(duo));
            switch (unlock)
            {
                case DuoUnlocks.ExpStatus: return duo.ExpStatus == null ? 0 : duo.ExpStatus.Level;
                case DuoUnlocks.Teleport: return duo.Teleport == null ? 0 : duo.Teleport.Level;
                case DuoUnlocks.Revive: return duo.Revive == null ? 0 : duo.Revive.Level;
                default: return 0;
            }
        }

        /// <summary>True when a bond of <paramref name="level"/> has <paramref name="unlock"/>.</summary>
        public static bool Unlocked(DuoBalanceDef duo, string unlock, int level)
        {
            var needs = UnlockLevel(duo, unlock);
            return needs > 0 && level >= needs;
        }

        // ---- affinity -------------------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Counts <paramref name="points"/> (before any bonus) on <paramref name="gameDay"/> and returns the affinity gained. A day other than the state's starts the
        /// day's points at 0 (the daily reset: the calendar's game day, so a bond away over several days starts anew once). Of the points, only what the
        /// daily cap still has room for counts; what counts is raised by <paramref name="bonusPercent"/> (the live events' <c>affinity</c> bonus:
        /// <see cref="LiveEventRules.Apply"/>), and the total stops at the last level's start. Never negative.
        /// </summary>
        public static long Earn(DuoBalanceDef duo, DuoAffinity state, long gameDay, int points, int bonusPercent)
        {
            if (duo == null) throw new ArgumentNullException(nameof(duo));
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (state.Day != gameDay)
            {
                state.Day = gameDay;
                state.DayPoints = 0;
            }
            var room = Math.Max(0, duo.Affinity.DailyCap - state.DayPoints);
            var counted = Math.Min(Math.Max(0, points), room);
            if (counted == 0) return 0;
            state.DayPoints += counted;
            var max = MaxAffinity(duo);
            var before = Math.Min(Math.Max(0, state.Affinity), max);
            var gain = Math.Min(LiveEventRules.Apply(counted, Math.Max(0, bonusPercent)), max - before);
            state.Affinity = before + gain;
            return gain;
        }

        /// <summary>
        /// The check-in of <paramref name="gameDay"/>: the first of a game day counts <c>duo.affinity.check_in</c> points (<see cref="Earn"/>: the cap and the bonus
        /// apply) and marks the day; a later one changes nothing. True for the first, with what it gained (0 when the cap was full already).
        /// </summary>
        public static bool CheckIn(DuoBalanceDef duo, DuoAffinity state, long gameDay, int bonusPercent, out long gained)
        {
            if (duo == null) throw new ArgumentNullException(nameof(duo));
            if (state == null) throw new ArgumentNullException(nameof(state));
            gained = 0;
            if (state.CheckInDay == gameDay) return false;
            state.CheckInDay = gameDay;
            gained = Earn(duo, state, gameDay, duo.Affinity.CheckIn, bonusPercent);
            return true;
        }
    }
}
