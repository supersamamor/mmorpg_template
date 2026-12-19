using System;
using System.Collections.Generic;
using Game.Shared.Definitions;
using Game.Shared.LiveEvents;
using Game.Shared.Vocabulary;

namespace Game.Shared.RiskModes
{
    /// <summary>Something wrong with a risk mode definition: where (a YAML path inside the definition) and what.</summary>
    public readonly struct RiskModeProblem
    {
        /// <summary>Creates a problem.</summary>
        public RiskModeProblem(string path, string message)
        {
            Path = path;
            Message = message;
        }

        /// <summary>YAML path inside the definition, e.g. <c>bonuses[0].kind</c>.</summary>
        public string Path { get; }

        /// <summary>What is wrong.</summary>
        public string Message { get; }
    }

    /// <summary>One item of a pouch (T-1023): an item id and how many. A pouch holds each item id at most once.</summary>
    public readonly struct PouchStack
    {
        /// <summary>Creates a stack.</summary>
        public PouchStack(string itemId, int quantity)
        {
            ItemId = itemId;
            Quantity = quantity;
        }

        /// <summary>The item (<c>item.*</c>).</summary>
        public string ItemId { get; }

        /// <summary>How many, at least 1.</summary>
        public int Quantity { get; }
    }

    /// <summary>
    /// The rules of risk modes (T-1023, ARCHITECTURE §6.17), pure: what a definition must hold, which bonus kinds a mode may give, how many stacks of its status a
    /// time switched on is worth, and how a pick-up joins a pouch. Nothing here knows the clock, the map or who is playing.
    /// </summary>
    public static class RiskRules
    {
        /// <summary>The most different items a pouch may be given room for.</summary>
        public const int MaxPouchSlots = 100;

        /// <summary>The longest toggle cooldown: an hour.</summary>
        public const int MaxCooldownSeconds = 3600;

        /// <summary>The longest interval between two stacks of the status: a day.</summary>
        public const int MaxIntervalSeconds = 86400;

        /// <summary>
        /// True for a bonus kind a risk mode may give: <c>exp</c>, <c>job_exp</c> and <c>drop_rate</c>, the ones applied to a kill of the character itself.
        /// Not <c>currency</c> (nothing a monster gives is currency, so the pouch could not put it at risk) and not <c>affinity</c> (a bond's, not a character's).
        /// </summary>
        public static bool MayGive(string kind) => kind == BonusKinds.Exp || kind == BonusKinds.JobExp || kind == BonusKinds.DropRate;

        /// <summary>Every problem of a definition. An unknown status is the reference rule's.</summary>
        public static IEnumerable<RiskModeProblem> Problems(RiskModeDef def)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));
            if (string.IsNullOrWhiteSpace(def.Name)) yield return new RiskModeProblem("name", "a risk mode needs a name: the toggle shows it");
            if (string.IsNullOrWhiteSpace(def.Description)) yield return new RiskModeProblem("description", "a risk mode needs a description: what it gives");
            if (string.IsNullOrWhiteSpace(def.RiskText)) yield return new RiskModeProblem("risk_text", "a risk mode needs a risk_text: the player confirms it before switching on");
            if (string.IsNullOrWhiteSpace(def.PouchName)) yield return new RiskModeProblem("pouch_name", "the pouch needs a name");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < def.Bonuses.Count; i++)
            {
                var bonus = def.Bonuses[i];
                if (BonusKinds.IndexOf(bonus.Kind) < 0)
                    yield return new RiskModeProblem("bonuses[" + i + "].kind", "'" + bonus.Kind + "' is not a bonus kind (" + string.Join(", ", BonusKinds.All.Ordered) + ")");
                else if (!MayGive(bonus.Kind))
                    yield return new RiskModeProblem("bonuses[" + i + "].kind", "a risk mode cannot give '" + bonus.Kind + "': only exp, job_exp and drop_rate are a character's own on a kill");
                else if (!seen.Add(bonus.Kind))
                    yield return new RiskModeProblem("bonuses[" + i + "].kind", "'" + bonus.Kind + "' is listed twice");
                if (bonus.Percent < 1 || bonus.Percent > LiveEventRules.MaxPercent)
                    yield return new RiskModeProblem("bonuses[" + i + "].percent", "must be from 1 to " + LiveEventRules.MaxPercent);
            }
            if (def.StatusId != null && (def.StatusIntervalSeconds < 1 || def.StatusIntervalSeconds > MaxIntervalSeconds))
                yield return new RiskModeProblem("status_interval_seconds", "must be from 1 to " + MaxIntervalSeconds + " when a status is named");
            if (def.StatusId == null && def.StatusIntervalSeconds != 0)
                yield return new RiskModeProblem("status_interval_seconds", "is set, but no status_id names the status it would stack");
            if (def.PouchSlots < 1 || def.PouchSlots > MaxPouchSlots)
                yield return new RiskModeProblem("pouch_slots", "must be from 1 to " + MaxPouchSlots);
            if (def.ToggleCooldownSeconds < 0 || def.ToggleCooldownSeconds > MaxCooldownSeconds)
                yield return new RiskModeProblem("toggle_cooldown_seconds", "must be from 0 to " + MaxCooldownSeconds);
        }

        /// <summary>
        /// Puts <paramref name="quantity"/> of <paramref name="itemId"/> into <paramref name="pouch"/>: onto the stack of that item when there is one (stopping at
        /// <see cref="int.MaxValue"/>), else as a new stack while fewer than <paramref name="slots"/> are used. False, and nothing changed, when it has no room.
        /// </summary>
        public static bool TryAdd(List<PouchStack> pouch, string itemId, int quantity, int slots)
        {
            if (pouch == null) throw new ArgumentNullException(nameof(pouch));
            if (string.IsNullOrEmpty(itemId) || quantity < 1) return false;
            for (var i = 0; i < pouch.Count; i++)
            {
                if (!string.Equals(pouch[i].ItemId, itemId, StringComparison.Ordinal)) continue;
                if (pouch[i].Quantity > int.MaxValue - quantity) return false;
                pouch[i] = new PouchStack(itemId, pouch[i].Quantity + quantity);
                return true;
            }
            if (pouch.Count >= slots) return false;
            pouch.Add(new PouchStack(itemId, quantity));
            return true;
        }

        /// <summary>
        /// The percent points of one kind for a character with a mode on: <paramref name="otherPercent"/> (the live events' and any other bonus it carries, already
        /// within the cap) plus the mode's <paramref name="modePercent"/>, cut at <paramref name="cap"/>; never below what it had.
        /// </summary>
        public static int Total(int otherPercent, int modePercent, int cap)
        {
            if (modePercent <= 0) return otherPercent;
            return (int)Math.Max(otherPercent, Math.Min(Math.Max(0, cap), (long)otherPercent + modePercent));
        }
    }
}
