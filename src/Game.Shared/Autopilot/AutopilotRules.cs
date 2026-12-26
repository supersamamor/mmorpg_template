using System;
using System.Collections.Generic;
using Game.Shared.Definitions;
using Game.Shared.Progression;
using Game.Shared.Protocol;
using Game.Shared.Quests;
using Game.Shared.Vocabulary;

namespace Game.Shared.Autopilot
{
    /// <summary>Why a <c>start_autopilot</c> is refused: an <see cref="AutopilotReasons"/> term and the quest or skill it is about.</summary>
    public readonly struct AutopilotRefusal
    {
        /// <summary>Creates a refusal.</summary>
        public AutopilotRefusal(string reason, string? quest = null, string? skill = null)
        {
            Reason = reason;
            Quest = quest;
            Skill = skill;
        }

        /// <summary>An <see cref="AutopilotReasons"/> term.</summary>
        public string Reason { get; }

        /// <summary>The quest it is about, if any.</summary>
        public string? Quest { get; }

        /// <summary>The skill it is about, if any.</summary>
        public string? Skill { get; }
    }

    /// <summary>What the server knows of a support run's chosen leader when it starts (T-1097).</summary>
    public readonly struct SupportLeaderFacts
    {
        /// <summary>Creates the facts.</summary>
        public SupportLeaderFacts(bool isSelf, bool sameParty, bool here, bool dead)
        {
            IsSelf = isSelf;
            SameParty = sameParty;
            Here = here;
            Dead = dead;
        }

        /// <summary>The character chose itself.</summary>
        public bool IsSelf { get; }

        /// <summary>Both are in one party.</summary>
        public bool SameParty { get; }

        /// <summary>The leader is a player on the character's map instance.</summary>
        public bool Here { get; }

        /// <summary>The leader is dead.</summary>
        public bool Dead { get; }
    }

    /// <summary>
    /// What the quest autopilot decides from data alone (T-604, ARCHITECTURE §6.4.2): whether a run may start, which objective is next, and which dialogue choice it may pick; and
    /// for auto-battle (T-811, §6.4.3) whether it may start and what it may fight. Pure and
    /// deterministic: no clock, no randomness, no state. The server's <c>AutopilotSystem</c> asks here and then queues the intents a player would send.
    /// </summary>
    public static class AutopilotRules
    {
        /// <summary>Milliseconds in the day <c>autopilot.daily_limit_minutes</c> counts in.</summary>
        public const long DayMs = 24L * 60 * 60 * 1000;

        /// <summary>The daily limit in milliseconds, or <see cref="long.MaxValue"/> without one.</summary>
        public static long DailyLimitMs(AutopilotBalanceDef balance) => balance.DailyLimitMinutes <= 0 ? long.MaxValue : balance.DailyLimitMinutes * 60_000L;

        // ---- starting -----------------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Why a run may not start, or null when it may. Checked in the order of <see cref="AutopilotReasons"/>. <paramref name="usedMs"/> is what today's runs took so far;
        /// <paramref name="skillOf"/> finds a skill definition (null for an unknown id).
        /// </summary>
        public static AutopilotRefusal? CheckStart(AutopilotBalanceDef balance, bool dead, long usedMs, ProgressionState state, QuestRules quests, Func<string, SkillDef?> skillOf,
            IReadOnlyList<string> questIds, IReadOnlyList<SkillLevelRecord> skills)
        {
            if (!balance.Enabled) return new AutopilotRefusal(AutopilotReasons.Disabled);
            if (dead) return new AutopilotRefusal(AutopilotReasons.Dead);
            if (usedMs >= DailyLimitMs(balance)) return new AutopilotRefusal(AutopilotReasons.TimeLimit);
            if (questIds.Count == 0) return new AutopilotRefusal(AutopilotReasons.EmptyQueue);
            if (questIds.Count > balance.MaxQuests) return new AutopilotRefusal(AutopilotReasons.TooManyQuests);
            for (var i = 0; i < questIds.Count; i++)
            {
                var id = questIds[i];
                if (!quests.TryGet(id, out _)) return new AutopilotRefusal(AutopilotReasons.UnknownQuest, quest: id);
                for (var j = 0; j < i; j++)
                    if (string.Equals(questIds[j], id, StringComparison.Ordinal)) return new AutopilotRefusal(AutopilotReasons.DuplicateQuest, quest: id);
                if (!state.ActiveQuests.ContainsKey(id)) return new AutopilotRefusal(AutopilotReasons.NotActive, quest: id);
            }
            return CheckSkills(balance, state, skillOf, skills);
        }

        /// <summary>
        /// Why an auto-battle run (T-811) may not start, or null when it may: <c>battle_disabled</c>, <c>dead</c>, <c>time_limit</c> (the quest autopilot's daily limit, shared),
        /// <c>quests_given</c>, <c>unknown_filter</c>, then the skill bar exactly as for a quest run.
        /// </summary>
        public static AutopilotRefusal? CheckBattleStart(AutoBattleBalanceDef battle, AutopilotBalanceDef balance, bool dead, long usedMs, ProgressionState state,
            Func<string, SkillDef?> skillOf, string filter, IReadOnlyList<string> questIds, IReadOnlyList<SkillLevelRecord> skills)
        {
            if (battle == null) throw new ArgumentNullException(nameof(battle));
            if (!battle.Enabled) return new AutopilotRefusal(AutoBattleReasons.BattleDisabled);
            if (dead) return new AutopilotRefusal(AutopilotReasons.Dead);
            if (usedMs >= DailyLimitMs(balance)) return new AutopilotRefusal(AutopilotReasons.TimeLimit);
            if (questIds.Count > 0) return new AutopilotRefusal(AutoBattleReasons.QuestsGiven);
            if (!AutoBattleFilters.All.Contains(filter)) return new AutopilotRefusal(AutoBattleReasons.UnknownFilter);
            return CheckSkills(balance, state, skillOf, skills);
        }

        /// <summary>
        /// Whether auto-battle may fight a monster (T-811): it is at most <c>auto_battle.max_levels_above</c> above the character, is no boss unless the filter is
        /// <c>with_bosses</c>, and under <c>attackers</c> it hit the character lately (<paramref name="hitMe"/>). Retaliation is held to the same rule: the run never fights what the
        /// filter refuses.
        /// </summary>
        public static bool Fights(AutoBattleBalanceDef battle, string filter, int baseLevel, int monsterLevel, bool boss, bool hitMe)
        {
            if (battle == null) throw new ArgumentNullException(nameof(battle));
            if (monsterLevel - baseLevel > battle.MaxLevelsAbove) return false;
            if (boss && filter != AutoBattleFilters.WithBosses) return false;
            return filter != AutoBattleFilters.Attackers || hitMe;
        }

        // ---- support mode (T-1097) ---------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// The day's autopilot time (every mode together) at which support mode ends and may not start: the smaller of <c>autopilot.daily_limit_minutes</c> and
        /// <c>support.daily_limit_minutes</c> (0 is no limit for either), or <see cref="long.MaxValue"/> without one.
        /// </summary>
        public static long SupportLimitMs(SupportBalanceDef support, AutopilotBalanceDef balance)
        {
            if (support == null) throw new ArgumentNullException(nameof(support));
            var own = support.DailyLimitMinutes <= 0 ? long.MaxValue : support.DailyLimitMinutes * 60_000L;
            return Math.Min(own, DailyLimitMs(balance));
        }

        /// <summary>
        /// Why a support run (T-1097) may not start, or null when it may: <c>support_disabled</c>, <c>dead</c>, <c>time_limit</c> (<see cref="SupportLimitMs"/>), <c>mixed_modes</c>
        /// (quests or a battle filter given too), then the leader (<c>leader_is_self</c>, <c>not_in_party</c>, <c>leader_away</c>, <c>leader_dead</c>), the chosen heal share
        /// (<c>heal_below_out_of_range</c>; null is the content's default) and the skills exactly as for the other modes. The leader's facts are the server's.
        /// </summary>
        public static AutopilotRefusal? CheckSupportStart(SupportBalanceDef support, AutopilotBalanceDef balance, bool dead, long usedMs, ProgressionState state,
            Func<string, SkillDef?> skillOf, bool mixed, SupportLeaderFacts leader, int? healBelow, IReadOnlyList<SkillLevelRecord> skills)
        {
            if (support == null) throw new ArgumentNullException(nameof(support));
            if (!support.Enabled) return new AutopilotRefusal(SupportReasons.SupportDisabled);
            if (dead) return new AutopilotRefusal(AutopilotReasons.Dead);
            if (usedMs >= SupportLimitMs(support, balance)) return new AutopilotRefusal(AutopilotReasons.TimeLimit);
            if (mixed) return new AutopilotRefusal(SupportReasons.MixedModes);
            if (leader.IsSelf) return new AutopilotRefusal(SupportReasons.LeaderIsSelf);
            if (!leader.SameParty) return new AutopilotRefusal(SupportReasons.NotInParty);
            if (!leader.Here) return new AutopilotRefusal(SupportReasons.LeaderAway);
            if (leader.Dead) return new AutopilotRefusal(SupportReasons.LeaderDead);
            if (healBelow is int share && (share < support.HealBelowMinPercent || share > support.HealBelowMaxPercent))
                return new AutopilotRefusal(SupportReasons.HealBelowOutOfRange);
            return CheckSkills(balance, state, skillOf, skills);
        }

        /// <summary>
        /// The anti-leech guard (T-1097): a follower in support mode shares its party's EXP for a kill at <paramref name="nowMs"/> only if it healed or buffed somebody within
        /// <c>support.share_window_ms</c> before (<paramref name="lastSupportMs"/>; null when it has not yet).
        /// </summary>
        public static bool EarnsShare(SupportBalanceDef support, long? lastSupportMs, long nowMs)
        {
            if (support == null) throw new ArgumentNullException(nameof(support));
            return lastSupportMs is long last && nowMs - last <= support.ShareWindowMs;
        }

        private static AutopilotRefusal? CheckSkills(AutopilotBalanceDef balance, ProgressionState state, Func<string, SkillDef?> skillOf, IReadOnlyList<SkillLevelRecord> skills)
        {
            if (skills.Count > balance.MaxSkills) return new AutopilotRefusal(AutopilotReasons.TooManySkills);
            for (var i = 0; i < skills.Count; i++)
            {
                var id = skills[i].Skill;
                var def = skillOf(id);
                if (def == null) return new AutopilotRefusal(AutopilotReasons.UnknownSkill, skill: id);
                var learned = state.SkillLevel(id);
                if (learned < 1) return new AutopilotRefusal(AutopilotReasons.NotLearned, skill: id);
                if (def.Passive) return new AutopilotRefusal(AutopilotReasons.PassiveSkill, skill: id);
                if (skills[i].Level > learned) return new AutopilotRefusal(AutopilotReasons.LevelTooHigh, skill: id);
            }
            return null;
        }

        // ---- objectives ---------------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// The index of the objective to play now, or -1 when none is left. In list order, but first the ones the autopilot can play (<c>kill</c>, <c>collect</c>, <c>reach</c>), then the
        /// ones it must leave to the player (<see cref="PauseFor"/>), then <c>talk</c>, which only counts once everything else of the step is met.
        /// </summary>
        public static int NextObjective(IReadOnlyList<QuestObjectiveDef> objectives, IReadOnlyList<int> counters)
        {
            var best = -1;
            var bestClass = int.MaxValue;
            for (var i = 0; i < objectives.Count; i++)
            {
                if (counters[i] >= QuestRules.Need(objectives[i])) continue;
                var kind = objectives[i] is TalkObjective ? 2 : PauseFor(objectives[i]) != null ? 1 : 0;
                if (kind >= bestClass) continue;
                best = i;
                bestClass = kind;
            }
            return best;
        }

        /// <summary>The pause an objective means because only the player may do it (<see cref="AutopilotPauses"/>), or null for one the autopilot plays.</summary>
        public static string? PauseFor(QuestObjectiveDef objective)
        {
            switch (objective)
            {
                case LevelObjective _: return AutopilotPauses.NeedsLevel;
                case JobObjective _: return AutopilotPauses.NeedsJob;
                case EquipObjective _: return AutopilotPauses.NeedsEquip;
                case UseItemObjective _: return AutopilotPauses.NeedsItemUse;
                case KillObjective _:
                case CollectObjective _:
                case ReachObjective _:
                case TalkObjective _: return null;
                default: return AutopilotPauses.NoSource;   // an objective type this build cannot play
            }
        }

        // ---- dialogue -----------------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// The choice to pick at a node, by its original index, or null when nothing is safe. <paramref name="shown"/> are the indices on screen; at a node that shows none the answer is
        /// 0 (its plain "continue") or null.
        /// </summary>
        /// <remarks>
        /// <para>A choice is <b>wanted</b> when it starts a ticked quest (it has actions, and every one of them is <c>start_quest</c> for a ticked quest) or is about turning one in (it has no
        /// action at all and one of its conditions is <c>quest_step</c>, or <c>quest_state</c> <c>active</c>, of a ticked quest). The first wanted choice on screen is picked.</para>
        /// <para>Otherwise the first <b>plain</b> choice (no action at all) that leads, over plain choices and continues only, to a node with a wanted choice. A choice with any other action
        /// (a service, effects such as a reset, a save point, an item given or taken, a quest that was not ticked) is never picked, whatever it leads to.</para>
        /// </remarks>
        public static int? ChooseDialogue(DialogueDef dialogue, string nodeKey, IReadOnlyList<int> shown, ICollection<string> ticked)
        {
            if (dialogue == null) throw new ArgumentNullException(nameof(dialogue));
            if (!dialogue.Nodes.TryGetValue(nodeKey, out var node)) return null;
            if (shown.Count == 0)
                return node.Next != null && Leads(dialogue, node.Next, ticked, new HashSet<string>(StringComparer.Ordinal) { nodeKey }) ? 0 : (int?)null;
            for (var i = 0; i < shown.Count; i++)
                if (shown[i] >= 0 && shown[i] < node.Choices.Count && IsWanted(node.Choices[shown[i]], ticked)) return shown[i];
            for (var i = 0; i < shown.Count; i++)
            {
                if (shown[i] < 0 || shown[i] >= node.Choices.Count) continue;
                var choice = node.Choices[shown[i]];
                if (choice.Actions.Count == 0 && choice.Next != null && Leads(dialogue, choice.Next, ticked, new HashSet<string>(StringComparer.Ordinal) { nodeKey })) return shown[i];
            }
            return null;
        }

        private static bool IsWanted(DialogueChoiceDef choice, ICollection<string> ticked)
        {
            if (choice.Actions.Count > 0)
            {
                for (var i = 0; i < choice.Actions.Count; i++)
                    if (!(choice.Actions[i] is StartQuestAction start) || !ticked.Contains(start.QuestId)) return false;
                return true;
            }
            for (var i = 0; i < choice.Conditions.Count; i++)
            {
                if (choice.Conditions[i] is QuestStepCondition step && ticked.Contains(step.QuestId)) return true;
                if (choice.Conditions[i] is QuestStateCondition state && state.State == QuestStates.Active && ticked.Contains(state.QuestId)) return true;
            }
            return false;
        }

        /// <summary>True when a wanted choice can be reached from the node over plain choices and continues (conditions are not looked at: the server checks them when it shows a node).</summary>
        private static bool Leads(DialogueDef dialogue, string nodeKey, ICollection<string> ticked, HashSet<string> seen)
        {
            if (!seen.Add(nodeKey) || !dialogue.Nodes.TryGetValue(nodeKey, out var node)) return false;
            for (var i = 0; i < node.Choices.Count; i++)
                if (IsWanted(node.Choices[i], ticked)) return true;
            if (node.Choices.Count == 0) return node.Next != null && Leads(dialogue, node.Next, ticked, seen);
            for (var i = 0; i < node.Choices.Count; i++)
                if (node.Choices[i].Actions.Count == 0 && node.Choices[i].Next is { } next && Leads(dialogue, next, ticked, seen)) return true;
            return false;
        }
    }
}
