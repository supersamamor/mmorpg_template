using System;
using System.Collections.Generic;

namespace Game.Shared.Progression
{
    /// <summary>
    /// One character's progression: levels, EXP, unspent points, allocated stats and learned skills.
    /// A plain mutable data holder; <see cref="ProgressionRules"/> is the only code that should change it, and it
    /// changes it only when an operation succeeds (a rejected operation leaves the state untouched).
    /// Not thread-safe. Saved and loaded whole (T-702, <c>CharacterState</c>).
    /// </summary>
    public sealed class ProgressionState
    {
        /// <summary>Current base level (starts at 1).</summary>
        public int BaseLevel { get; set; } = 1;

        /// <summary>EXP gathered toward the next base level. Always 0 at the max level (see <see cref="ProgressionRules"/>).</summary>
        public long BaseExp { get; set; }

        /// <summary>Current job id (<c>job.*</c>).</summary>
        public string JobId { get; set; } = string.Empty;

        /// <summary>Current job level (starts at 1, resets on job change).</summary>
        public int JobLevel { get; set; } = 1;

        /// <summary>EXP gathered toward the next job level. Always 0 at the job's max level.</summary>
        public long JobExp { get; set; }

        /// <summary>Unspent stat points.</summary>
        public int StatPoints { get; set; }

        /// <summary>Unspent skill points.</summary>
        public int SkillPoints { get; set; }

        /// <summary>Primary stat id → current base value (allocated points included).</summary>
        public Dictionary<string, int> Stats { get; } = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>Skill id → learned level (&gt; 0).</summary>
        public Dictionary<string, int> Skills { get; } = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>Quest ids the character has completed; written by the quest system (T-602, <c>QuestRules</c>), read by job changes.</summary>
        public HashSet<string> CompletedQuests { get; } = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// Active quests by id: <c>{questId, stepIndex, counters}</c> (ARCHITECTURE §6.4). Written only by <c>Game.Shared.Quests.QuestRules</c> (T-602); kept here so the quest
        /// log travels with the rest of the character.
        /// </summary>
        public Dictionary<string, Quests.QuestProgress> ActiveQuests { get; } = new Dictionary<string, Quests.QuestProgress>(StringComparer.Ordinal);

        /// <summary>The last quest turn-in number given out (<see cref="Quests.QuestProgress.Token"/>). Only goes up, so no number is ever used twice (T-702).</summary>
        public long TurnInSequence { get; set; }

        /// <summary>
        /// Rewards of completed quests the progression host has not paid yet (T-602, T-702): added in the step that completes the quest and removed in the step that pays, so
        /// neither a warp nor a save between the two loses or repeats them.
        /// </summary>
        public List<OwedQuestRewards> OwedRewards { get; } = new List<OwedQuestRewards>();

        /// <summary>
        /// The game day the daily quests' marks are for (T-1016, ARCHITECTURE §6.14): the quest system compares it with the calendar's game day and, when they differ,
        /// resets the daily quests and sets it. 0 before the first day was seen (a new character, or one saved before daily quests existed).
        /// </summary>
        public long DailyQuestDay { get; set; }

        /// <summary>The character's standing on each daily track it has met (T-1016), by track id. Changed only by <c>Game.Shared.Tracks.TrackRules</c> and its host.</summary>
        public Dictionary<string, Tracks.TrackProgress> Tracks { get; } = new Dictionary<string, Tracks.TrackProgress>(StringComparer.Ordinal);

        /// <summary>
        /// The maps the character has been on (T-1019): added to when it arrives on one. The duo bond's teleport takes it only to a map in here. Empty for a
        /// character saved before the set existed: the maps it visits from then on are added.
        /// </summary>
        public HashSet<string> ReachedMaps { get; } = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// The game day the character last cleared each private map on (T-1020), by map id: the lockout of <c>MapDef.lockout: daily</c> compares it with the
        /// calendar's game day. Empty for a character that has cleared none, or was saved before the set existed.
        /// </summary>
        public Dictionary<string, long> DungeonClears { get; } = new Dictionary<string, long>(StringComparer.Ordinal);

        /// <summary>
        /// True while something of the character still waits on the turn-in number <paramref name="token"/>: an active quest's step, or a track's claim being paid.
        /// The bag keeps a paid number for as long (<c>InventoryState.SettledTurnIns</c>).
        /// </summary>
        public bool HoldsTurnIn(long token)
        {
            foreach (var quest in ActiveQuests.Values)
                if (quest.Token == token) return true;
            foreach (var track in Tracks.Values)
                if (track.Pending != null && track.Pending.Token == token) return true;
            return false;
        }

        /// <summary>Job ids unlocked by an <c>unlock_job</c> reward (T-602: applied by the progression host from a completed quest).</summary>
        public HashSet<string> UnlockedJobs { get; } = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// Owned outfits and what shows of them (T-708); changed only by <see cref="Game.Shared.Wardrobe.WardrobeRules"/>. Kept here so it travels and is saved with the rest of the
        /// character; no rule of progression, stats or combat reads it.
        /// </summary>
        public Game.Shared.Wardrobe.WardrobeState Wardrobe { get; } = new Game.Shared.Wardrobe.WardrobeState();

        /// <summary>Learned level of a skill, 0 if not learned.</summary>
        /// <param name="skillId">Skill id.</param>
        public int SkillLevel(string skillId) => Skills.TryGetValue(skillId, out var level) ? level : 0;

        /// <summary>Base value of a primary stat, 0 if not set.</summary>
        /// <param name="statId">Primary stat id.</param>
        public int StatValue(string statId) => Stats.TryGetValue(statId, out var value) ? value : 0;
    }

    /// <summary>The rewards of one completed quest that are not items. None of them can fail.</summary>
    /// <param name="QuestId">The quest.</param>
    /// <param name="BaseExp">Base EXP.</param>
    /// <param name="JobExp">Job EXP.</param>
    /// <param name="StatPoints">Stat points.</param>
    /// <param name="SkillPoints">Skill points.</param>
    /// <param name="UnlockJobs">Job ids unlocked.</param>
    /// <param name="StatusKeys">Compiled <c>apply_status</c> effects to run (<c>QuestRules.RewardKey</c>).</param>
    /// <param name="Outfits">Outfit ids to grant (T-708); null when there are none, and in what was saved before T-708.</param>
    public sealed record OwedQuestRewards(string QuestId, long BaseExp, long JobExp, int StatPoints, int SkillPoints, IReadOnlyList<string> UnlockJobs,
        IReadOnlyList<string> StatusKeys, IReadOnlyList<string>? Outfits = null);
}
