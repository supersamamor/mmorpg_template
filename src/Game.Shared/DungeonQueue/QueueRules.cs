using System;
using System.Collections.Generic;
using Game.Shared.Definitions;
using Game.Shared.LiveEvents;
using Game.Shared.Vocabulary;

namespace Game.Shared.DungeonQueue
{
    /// <summary>Something wrong with a queue's content: where (a YAML path) and what.</summary>
    public readonly struct QueueProblem
    {
        /// <summary>Creates a problem.</summary>
        public QueueProblem(string path, string message)
        {
            Path = path;
            Message = message;
        }

        /// <summary>YAML path, e.g. <c>queue.composition[1].role</c>.</summary>
        public string Path { get; }

        /// <summary>What is wrong.</summary>
        public string Message { get; }
    }

    /// <summary>One character of a queued unit as the matching sees it: a number and its job's role.</summary>
    public readonly struct QueueSeat
    {
        /// <summary>Creates a seat.</summary>
        public QueueSeat(long id, string role)
        {
            Id = id;
            Role = role;
        }

        /// <summary>The character's number (its entity id).</summary>
        public long Id { get; }

        /// <summary>A "Job roles" term.</summary>
        public string Role { get; }
    }

    /// <summary>
    /// The dungeon queue's rules (T-1021, ARCHITECTURE §5.3.2), pure: what the content must hold, when a role is in short supply, and which queued units fill
    /// a composition. Nothing here knows the clock, the world or who plays; the same input gives the same answer.
    /// </summary>
    public static class QueueRules
    {
        /// <summary>The shortest and longest <c>queue.confirm_timeout_ms</c>.</summary>
        public const int MinConfirmMs = 5000, MaxConfirmMs = 300000;

        /// <summary>The shortest and longest <c>queue.enter_timeout_ms</c>.</summary>
        public const int MinEnterMs = 5000, MaxEnterMs = 600000;

        /// <summary>The bonus kinds a short-role bonus may raise: what a run pays.</summary>
        public static readonly VocabularySet ShortRoleBonusKinds = new VocabularySet(BonusKinds.Currency, BonusKinds.DropRate);

        /// <summary>Every problem of a map's <c>queue</c> by itself; <paramref name="maxPlayers"/> is the map's.</summary>
        public static IEnumerable<QueueProblem> Problems(MapQueueDef queue, int maxPlayers)
        {
            if (queue == null) throw new ArgumentNullException(nameof(queue));
            if (queue.Composition.Count == 0) yield return new QueueProblem("queue.composition", "a queue needs a composition: the slots of a full group");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            long total = 0;
            for (var i = 0; i < queue.Composition.Count; i++)
            {
                var slot = queue.Composition[i];
                if (!QueueSlotRoles.All.Contains(slot.Role))
                    yield return new QueueProblem("queue.composition[" + i + "].role", "'" + slot.Role + "' is not a queue slot role (" + string.Join(", ", QueueSlotRoles.All.Ordered) + ")");
                else if (!seen.Add(slot.Role))
                    yield return new QueueProblem("queue.composition[" + i + "].role", "'" + slot.Role + "' is listed twice");
                if (slot.Count < 1) yield return new QueueProblem("queue.composition[" + i + "].count", "must be 1 or more");
                else total += slot.Count;
            }
            if (total > maxPlayers) yield return new QueueProblem("queue.composition", "has " + total + " slots; the map's max_players is " + maxPlayers);
            if (queue.MinLevel < 1) yield return new QueueProblem("queue.min_level", "must be 1 or more");
            if (queue.MaxLevel < 0 || (queue.MaxLevel != 0 && queue.MaxLevel < queue.MinLevel))
                yield return new QueueProblem("queue.max_level", "must be 0 (no upper end) or at least min_level");
        }

        /// <summary>Every problem of the <c>queue</c> section of <c>balance.yaml</c> by itself.</summary>
        public static IEnumerable<QueueProblem> Problems(QueueBalanceDef balance)
        {
            if (balance == null) throw new ArgumentNullException(nameof(balance));
            if (balance.ConfirmTimeoutMs < MinConfirmMs || balance.ConfirmTimeoutMs > MaxConfirmMs)
                yield return new QueueProblem("queue.confirm_timeout_ms", "must be from " + MinConfirmMs + " to " + MaxConfirmMs + ".");
            if (balance.EnterTimeoutMs < MinEnterMs || balance.EnterTimeoutMs > MaxEnterMs)
                yield return new QueueProblem("queue.enter_timeout_ms", "must be from " + MinEnterMs + " to " + MaxEnterMs + ".");
            if (balance.ShortRoleBonus == null) yield break;
            var bonus = balance.ShortRoleBonus;
            if (string.IsNullOrWhiteSpace(bonus.Name)) yield return new QueueProblem("queue.short_role_bonus.name", "needs a name: players are shown it.");
            if (bonus.Bonuses.Count == 0) yield return new QueueProblem("queue.short_role_bonus.bonuses", "needs at least one bonus.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < bonus.Bonuses.Count; i++)
            {
                var path = "queue.short_role_bonus.bonuses[" + i + "]";
                if (!ShortRoleBonusKinds.Contains(bonus.Bonuses[i].Kind))
                    yield return new QueueProblem(path + ".kind", "'" + bonus.Bonuses[i].Kind + "' is not one of " + string.Join(", ", ShortRoleBonusKinds.Ordered) + ".");
                else if (!seen.Add(bonus.Bonuses[i].Kind))
                    yield return new QueueProblem(path + ".kind", "'" + bonus.Bonuses[i].Kind + "' is listed twice.");
                if (bonus.Bonuses[i].Percent < 1 || bonus.Bonuses[i].Percent > LiveEventRules.MaxPercent)
                    yield return new QueueProblem(path + ".percent", "must be from 1 to " + LiveEventRules.MaxPercent + ".");
            }
        }

        /// <summary>How many slots <paramref name="composition"/> has in all.</summary>
        public static int Size(IReadOnlyList<QueueSlotDef> composition)
        {
            var total = 0;
            for (var i = 0; i < composition.Count; i++) total += Math.Max(0, composition[i].Count);
            return total;
        }

        /// <summary>How many slots of <paramref name="role"/> the composition names (0 for a role it does not name; <c>any</c> for the free slots).</summary>
        public static int Need(IReadOnlyList<QueueSlotDef> composition, string role)
        {
            for (var i = 0; i < composition.Count; i++)
                if (string.Equals(composition[i].Role, role, StringComparison.Ordinal)) return Math.Max(0, composition[i].Count);
            return 0;
        }

        /// <summary>
        /// True when <paramref name="role"/> is in short supply: the composition names it, and its share of the characters queued (<paramref name="queuedOfRole"/>
        /// of <paramref name="queued"/>) is below its share of the composition's slots, or none of it is queued. With one tank among five slots, tanks are short
        /// while fewer than one in five of the queued are tanks.
        /// </summary>
        public static bool IsShort(IReadOnlyList<QueueSlotDef> composition, string role, int queuedOfRole, int queued)
        {
            if (string.Equals(role, QueueSlotRoles.Any, StringComparison.Ordinal)) return false;
            var need = Need(composition, role);
            if (need <= 0) return false;
            if (queuedOfRole <= 0) return true;
            return (long)queuedOfRole * Size(composition) < (long)need * queued;
        }

        /// <summary>True when <paramref name="level"/> is in the queue's range.</summary>
        public static bool LevelFits(MapQueueDef queue, int level) => level >= queue.MinLevel && (queue.MaxLevel == 0 || level <= queue.MaxLevel);

        /// <summary>True when the seats of one unit fit the composition by themselves: each takes a slot of its role, else a free one.</summary>
        public static bool Fits(IReadOnlyList<QueueSlotDef> composition, IReadOnlyList<QueueSeat> unit)
        {
            var left = Slots(composition);
            return Take(left, unit);
        }

        /// <summary>
        /// The units that make a full group, as indexes into <paramref name="units"/> in ascending order, or null when the composition cannot be filled.
        /// <paramref name="units"/> are in queue order (the longest waiting first); a unit is a character alone or a party that queued together, taken whole or
        /// not at all. First come first served: units are taken in order, each seat on a slot of its own role while one is free, else on an <c>any</c> slot; a
        /// unit that does not fit, that would be the second party (two parties are never merged), or one of whose characters <paramref name="blocked"/> says may
        /// not meet a character already taken, is passed over. When the pass from the first unit leaves a slot empty, the same pass is tried from the second
        /// unit, then the third: a unit nobody can be grouped with does not hold up those behind it.
        /// </summary>
        public static IReadOnlyList<int>? Fill(IReadOnlyList<QueueSlotDef> composition, IReadOnlyList<IReadOnlyList<QueueSeat>> units, Func<long, long, bool>? blocked = null)
        {
            if (composition == null) throw new ArgumentNullException(nameof(composition));
            if (units == null) throw new ArgumentNullException(nameof(units));
            var size = Size(composition);
            if (size == 0) return null;
            var people = 0;
            for (var i = 0; i < units.Count; i++) people += units[i].Count;
            if (people < size) return null;
            for (var start = 0; start < units.Count; start++)
            {
                var left = Slots(composition);
                var chosen = new List<int>();
                var taken = new List<long>();
                var filled = 0;
                var party = false;
                for (var i = start; i < units.Count && filled < size; i++)
                {
                    var unit = units[i];
                    if (unit.Count == 0 || (unit.Count > 1 && party) || filled + unit.Count > size) continue;
                    if (blocked != null && Meets(unit, taken, blocked)) continue;
                    var trial = new Dictionary<string, int>(left, StringComparer.Ordinal);
                    if (!Take(trial, unit)) continue;
                    left = trial;
                    chosen.Add(i);
                    for (var s = 0; s < unit.Count; s++) taken.Add(unit[s].Id);
                    filled += unit.Count;
                    party |= unit.Count > 1;
                }
                if (filled == size) return chosen;
            }
            return null;
        }

        private static Dictionary<string, int> Slots(IReadOnlyList<QueueSlotDef> composition)
        {
            var left = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < composition.Count; i++)
            {
                left.TryGetValue(composition[i].Role, out var have);
                left[composition[i].Role] = have + Math.Max(0, composition[i].Count);
            }
            return left;
        }

        private static bool Take(Dictionary<string, int> left, IReadOnlyList<QueueSeat> unit)
        {
            for (var i = 0; i < unit.Count; i++)
            {
                if (left.TryGetValue(unit[i].Role, out var own) && own > 0) left[unit[i].Role] = own - 1;
                else if (left.TryGetValue(QueueSlotRoles.Any, out var free) && free > 0) left[QueueSlotRoles.Any] = free - 1;
                else return false;
            }
            return true;
        }

        private static bool Meets(IReadOnlyList<QueueSeat> unit, List<long> taken, Func<long, long, bool> blocked)
        {
            for (var i = 0; i < unit.Count; i++)
                for (var t = 0; t < taken.Count; t++)
                    if (blocked(unit[i].Id, taken[t]) || blocked(taken[t], unit[i].Id)) return true;
            return false;
        }
    }
}
