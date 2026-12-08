using System;
using System.Collections.Generic;
using Game.Shared.Definitions;
using Game.Shared.Formulas;
using Game.Shared.Progression;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;

namespace Game.Shared.Skills
{
    /// <summary>
    /// Pure rules of player skills (ARCHITECTURE §6.5, T-502): the reason terms of learning and job change, the weapon rule, and passives.
    /// </summary>
    public static class SkillRules
    {
        /// <summary>The shortest range of a skill that is aimed at something: a negative <c>skill_range</c> never turns it into a skill on the caster.</summary>
        public const int MinAimedRange = 1;

        private static readonly int SkillRangeStat = StatIndex.IndexOf(DerivedStats.SkillRange);
        private static readonly int CooldownModStat = StatIndex.IndexOf(DerivedStats.CooldownMod);
        private static readonly int SpCostModStat = StatIndex.IndexOf(DerivedStats.SpCostMod);
        private static readonly SkillBalanceDef DefaultBounds = new SkillBalanceDef();

        /// <summary>The "Skill reasons" term of a refused skill point spend.</summary>
        public static string ReasonFor(SpendError error)
        {
            switch (error)
            {
                case SpendError.UnknownSkill: return SkillReasons.UnknownSkill;
                case SpendError.NotInSkillTree: return SkillReasons.NotInTree;
                case SpendError.AtMaxSkillLevel: return SkillReasons.AtMaxLevel;
                case SpendError.PrerequisiteNotMet: return SkillReasons.PrerequisiteNotMet;
                case SpendError.NotEnoughPoints: return SkillReasons.NotEnoughPoints;
                default: return SkillReasons.InvalidTarget;
            }
        }

        /// <summary>The "Skill reasons" term of a job change failure.</summary>
        public static string ReasonFor(JobChangeFailureKind kind)
        {
            switch (kind)
            {
                case JobChangeFailureKind.UnknownJob: return SkillReasons.UnknownJob;
                case JobChangeFailureKind.SameJob: return SkillReasons.SameJob;
                case JobChangeFailureKind.WrongParentJob: return SkillReasons.WrongParentJob;
                case JobChangeFailureKind.BaseLevelTooLow: return SkillReasons.BaseLevelTooLow;
                case JobChangeFailureKind.JobLevelTooLow: return SkillReasons.JobLevelTooLow;
                case JobChangeFailureKind.QuestNotCompleted: return SkillReasons.QuestNotCompleted;
                default: return SkillReasons.NotUnlocked;
            }
        }

        /// <summary>The first failure's reason of a refused job change (the order of <see cref="ProgressionRules.CanChangeJob"/>).</summary>
        public static string ReasonFor(JobChangeCheck check) =>
            check.Failures.Count == 0 ? SkillReasons.InvalidTarget : ReasonFor(check.Failures[0].Kind);

        /// <summary>True when the skill has no weapon restriction or <paramref name="weaponType"/> (<c>unarmed</c> without a weapon) is listed.</summary>
        public static bool WeaponAllowed(SkillDef skill, string weaponType)
        {
            if (skill.WeaponTypes.Count == 0) return true;
            for (var i = 0; i < skill.WeaponTypes.Count; i++)
                if (string.Equals(skill.WeaponTypes[i], weaponType, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>
        /// What casting a skill costs in SP: its <c>sp_cost</c> formula at <paramref name="level"/> with the caster's numbers, floored, never below 0. The one rule combat charges by
        /// and the autopilot (T-604) looks ahead with. <paramref name="scratch"/> is overwritten.
        /// </summary>
        public static int SpCost(StatSheet caster, Formula cost, int level, FormulaContext scratch, SkillBalanceDef? bounds = null)
        {
            if (caster == null) throw new ArgumentNullException(nameof(caster));
            scratch.Clear();
            caster.WriteTo(scratch);
            scratch[FormulaSymbols.Default.SlotOf(FormulaVariables.SkillLevel)] = level;
            var value = cost.Evaluate(scratch);
            // sp_cost_mod (T-1006): at 0, the stat nobody modified, the cost is the formula's own number, untouched.
            var mod = caster.Get(SpCostModStat);
            if (mod != 0) value *= ModMultiplier(mod, bounds?.SpCostModMin ?? DefaultBounds.SpCostModMin, bounds?.SpCostModMax ?? DefaultBounds.SpCostModMax);
            return (int)Math.Max(0, Math.Min(Math.Floor(value + 1e-9), int.MaxValue));
        }

        /// <summary>
        /// What casting a skill costs in currency (T-1009): its <c>currency_cost</c> formula at <paramref name="level"/> with the caster's
        /// numbers, floored, never below 0 (a formula that is not a number costs nothing). No stat changes it. The one rule combat checks and
        /// charges by. <paramref name="scratch"/> is overwritten.
        /// </summary>
        public static long CurrencyCost(StatSheet caster, Formula cost, int level, FormulaContext scratch)
        {
            if (caster == null) throw new ArgumentNullException(nameof(caster));
            if (cost == null) throw new ArgumentNullException(nameof(cost));
            scratch.Clear();
            caster.WriteTo(scratch);
            scratch[FormulaSymbols.Default.SlotOf(FormulaVariables.SkillLevel)] = level;
            var value = cost.Evaluate(scratch);
            if (double.IsNaN(value) || value < 1) return 0;
            return (long)Math.Min(Math.Floor(value + 1e-9), MaxCurrencyCost);
        }

        /// <summary>The most a skill can cost in currency, whatever its formula says: far above any price, far inside <see cref="long"/>.</summary>
        public const long MaxCurrencyCost = 1_000_000_000_000L;

        /// <summary>
        /// How long a skill is on cooldown for its caster, in ms (T-1006): its <c>cooldown_ms</c> formula at <paramref name="level"/> with the
        /// caster's numbers, times the caster's <c>cooldown_mod</c> within its bounds, floored, never below 0. <paramref name="scratch"/> is overwritten.
        /// </summary>
        public static long Cooldown(StatSheet caster, Formula cooldown, int level, FormulaContext scratch, SkillBalanceDef? bounds = null)
        {
            if (caster == null) throw new ArgumentNullException(nameof(caster));
            scratch.Clear();
            caster.WriteTo(scratch);
            scratch[FormulaSymbols.Default.SlotOf(FormulaVariables.SkillLevel)] = level;
            var value = Math.Max(0, cooldown.Evaluate(scratch));
            var mod = caster.Get(CooldownModStat);
            if (mod != 0) value *= ModMultiplier(mod, bounds?.CooldownModMin ?? DefaultBounds.CooldownModMin, bounds?.CooldownModMax ?? DefaultBounds.CooldownModMax);
            if (double.IsNaN(value) || value <= 0) return 0;
            return (long)Math.Min(Math.Floor(value + 1e-9), long.MaxValue / 4);
        }

        /// <summary>
        /// A percent stat on a cost or a cooldown as a multiplier (T-1006): (100 + the stat within <paramref name="min"/> ..
        /// <paramref name="max"/>) / 100, never below 0. Exactly 1 at 0.
        /// </summary>
        public static double ModMultiplier(double stat, int min, int max)
        {
            if (double.IsNaN(stat)) return 1;
            var bounded = Math.Min(Math.Max(stat, min), Math.Max(min, max));
            return Math.Max(0, (StatSheet.PercentScale + bounded) / StatSheet.PercentScale);
        }

        /// <summary>
        /// The range a skill reaches for <paramref name="caster"/> (T-1001): <c>target.range</c> plus the caster's <c>skill_range</c> (floored), never
        /// below <see cref="MinAimedRange"/>. A skill on the caster itself (range 0 or less) has no range to extend and stays as it is. The one
        /// rule every range check uses: the walk into range, the check when the skill resolves, the monster AI and the autopilot.
        /// </summary>
        public static int Range(SkillTargetDef target, StatSheet? caster)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (target.Range <= 0 || caster == null) return target.Range;
            return (int)Math.Max(MinAimedRange, Math.Min((long)target.Range + caster.GetInt(SkillRangeStat), int.MaxValue));
        }

        /// <summary>The modifier source of a skill's <c>passive_modifiers</c>: <c>skill:&lt;id&gt;</c>.</summary>
        public static string PassiveSource(string skillId) => "skill:" + skillId;

        /// <summary>
        /// Brings the sheet's passive modifiers in line with the learned levels: for every learned skill that has <c>passive_modifiers</c> the
        /// <c>skill:&lt;id&gt;</c> modifiers are removed and added again with the skill's level (so a level change updates them). Values are formulas of
        /// <c>level</c> and the sheet's own variables. A passive skill, or an active one (T-1022: what a learned skill gives while it is not being cast,
        /// such as the <c>refine_bonus</c> of a skill that opens the refine service).
        /// </summary>
        public static void ApplyPassives(StatSheet sheet, IReadOnlyDictionary<string, int> learned, IProgressionContent content, FormulaContext scratch)
        {
            if (sheet == null) throw new ArgumentNullException(nameof(sheet));
            foreach (var pair in learned)
            {
                if (!content.TryGetSkill(pair.Key, out var skill) || skill == null || !HasPassiveModifiers(skill)) continue;
                ApplyPassive(sheet, skill, pair.Value, scratch);
            }
        }

        /// <summary>Whether learning <paramref name="skill"/> puts modifiers on the sheet: a passive skill, or an active one with <c>passive_modifiers</c> (T-1022).</summary>
        public static bool HasPassiveModifiers(SkillDef skill) => skill != null && (skill.Passive || skill.PassiveModifiers.Count > 0);

        /// <summary>One skill's <c>passive_modifiers</c> at <paramref name="level"/> (0 removes them).</summary>
        public static void ApplyPassive(StatSheet sheet, SkillDef skill, int level, FormulaContext scratch)
        {
            var source = PassiveSource(skill.Id);
            sheet.Modifiers.RemoveBySource(source);
            if (level <= 0) return;
            scratch.Clear();
            sheet.WriteTo(scratch);
            scratch[FormulaSymbols.Default.SlotOf(FormulaVariables.SkillLevel)] = level;
            for (var i = 0; i < skill.PassiveModifiers.Count; i++)
                sheet.Modifiers.Add(source, CompiledModifier.Compile(skill.PassiveModifiers[i]), scratch);
        }
    }

    /// <summary>
    /// A player's skill cooldowns, in the simulated time of the map it is on. Combat keeps <see cref="NowMs"/> current; moving to another map
    /// instance (its own clock) goes through <see cref="Suspend"/> and <see cref="Resume"/>, so a warp neither resets nor lengthens a cooldown.
    /// </summary>
    public sealed class SkillCooldowns
    {
        private readonly Dictionary<string, long> _ready = new Dictionary<string, long>(StringComparer.Ordinal);
        private bool _suspended;

        /// <summary>The map clock at the last update.</summary>
        public long NowMs { get; private set; }

        /// <summary>Skills with a running or stored cooldown.</summary>
        public int Count => _ready.Count;

        /// <summary>Sets the map clock; drops cooldowns that are over.</summary>
        public void Advance(long nowMs)
        {
            NowMs = nowMs;
            if (_suspended || _ready.Count == 0) return;
            List<string>? over = null;
            foreach (var pair in _ready)
                if (pair.Value <= nowMs) (over ??= new List<string>()).Add(pair.Key);
            if (over != null)
                foreach (var id in over) _ready.Remove(id);
        }

        /// <summary>True when the skill may be used (no cooldown left).</summary>
        public bool IsReady(string skillId) => LeftMs(skillId) <= 0;

        /// <summary>Milliseconds left on the skill's cooldown (0 when ready).</summary>
        public long LeftMs(string skillId)
        {
            if (!_ready.TryGetValue(skillId, out var ready)) return 0;
            return _suspended ? ready : Math.Max(0, ready - NowMs);
        }

        /// <summary>Starts the skill's cooldown now.</summary>
        public void Start(string skillId, long durationMs)
        {
            if (durationMs <= 0) _ready.Remove(skillId);
            else _ready[skillId] = NowMs + durationMs;
        }

        /// <summary>100: the whole of a cooldown, in percent.</summary>
        public const double WholePercent = 100;

        /// <summary>
        /// Shortens the running cooldown of <paramref name="skillId"/> (T-1006, <c>reduce_cooldown</c>): first by <paramref name="percent"/>
        /// (0–100) of the time left, floored, then by <paramref name="ms"/>; never below 0. Returns the time now left, or -1 when the skill had
        /// no cooldown running or nothing changed (a ready skill banks nothing).
        /// </summary>
        public long Reduce(string skillId, long ms, double percent)
        {
            var left = LeftMs(skillId);
            if (left <= 0) return -1;
            var share = double.IsNaN(percent) ? 0 : Math.Min(WholePercent, Math.Max(0, percent));
            var next = (long)Math.Floor(left * (WholePercent - share) / WholePercent + 1e-9) - Math.Max(0, ms);
            if (next < 0) next = 0;
            if (next >= left) return -1;
            if (next == 0) _ready.Remove(skillId);
            else _ready[skillId] = _suspended ? next : NowMs + next;
            return next;
        }

        /// <summary>The skills with a cooldown still running, in id order, into <paramref name="into"/> (cleared first).</summary>
        public void RunningIds(List<string> into)
        {
            if (into == null) throw new ArgumentNullException(nameof(into));
            into.Clear();
            foreach (var pair in _ready)
                if (LeftMs(pair.Key) > 0) into.Add(pair.Key);
            into.Sort(StringComparer.Ordinal);
        }

        /// <summary>Leaving a map: the cooldowns become times left.</summary>
        public void Suspend()
        {
            if (_suspended) return;
            _suspended = true;
            var ids = new List<string>(_ready.Keys);
            foreach (var id in ids) _ready[id] = Math.Max(0, _ready[id] - NowMs);
        }

        /// <summary>Arriving on a map whose clock reads <paramref name="nowMs"/>: the times left count from there.</summary>
        public void Resume(long nowMs)
        {
            NowMs = nowMs;
            if (!_suspended) return;
            _suspended = false;
            var ids = new List<string>(_ready.Keys);
            foreach (var id in ids) _ready[id] = nowMs + _ready[id];
        }

        /// <summary>A loaded character's times left (T-702), in place of whatever was there; they count from the first <see cref="Resume"/>.</summary>
        public void Load(IEnumerable<KeyValuePair<string, long>> leftMs)
        {
            if (leftMs == null) throw new ArgumentNullException(nameof(leftMs));
            _ready.Clear();
            _suspended = true;
            foreach (var pair in leftMs)
                if (pair.Value > 0) _ready[pair.Key] = pair.Value;
        }

        /// <summary>Every cooldown still running as (skill, ms left), in id order.</summary>
        public List<KeyValuePair<string, long>> Running()
        {
            var list = new List<KeyValuePair<string, long>>();
            foreach (var pair in _ready)
            {
                var left = LeftMs(pair.Key);
                if (left > 0) list.Add(new KeyValuePair<string, long>(pair.Key, left));
            }
            list.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            return list;
        }
    }
}
