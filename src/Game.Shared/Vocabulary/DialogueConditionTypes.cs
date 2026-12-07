namespace Game.Shared.Vocabulary
{
    /// <summary>Dialogue condition types: the <c>type</c> discriminator of <see cref="Game.Shared.Definitions.DialogueConditionDef"/>. VOCABULARY.md: "Dialogue condition types".</summary>
    public static class DialogueConditionTypes
    {
        /// <summary><c>base_level</c>: the base level is within <c>min</c> and <c>max</c>.</summary>
        public const string BaseLevel = "base_level";

        /// <summary><c>job_level</c>: the job level is within <c>min</c> and <c>max</c>.</summary>
        public const string JobLevel = "job_level";

        /// <summary><c>job_is</c>: the character has this job.</summary>
        public const string JobIs = "job_is";

        /// <summary><c>job_is_not</c>: the character does not have this job.</summary>
        public const string JobIsNot = "job_is_not";

        /// <summary><c>has_item</c>: the bag holds at least <c>quantity</c> of the item (worn pieces do not count).</summary>
        public const string HasItem = "has_item";

        /// <summary><c>has_status</c>: the character has this status active.</summary>
        public const string HasStatus = "has_status";

        /// <summary><c>quest_state</c> (T-602): the quest is in <c>state</c>, a "Quest states" term.</summary>
        public const string QuestState = "quest_state";

        /// <summary><c>quest_step</c> (T-602): the quest is active at step <c>step</c> (1 is the first step).</summary>
        public const string QuestStep = "quest_step";

        /// <summary><c>out_of_combat</c> (T-602): no hit dealt or taken within <c>regen.out_of_combat_delay_ms</c>.</summary>
        public const string OutOfCombat = "out_of_combat";

        /// <summary><c>schedule_active</c> (T-1014): the schedule <c>schedule_id</c> is active now, by the server's calendar.</summary>
        public const string ScheduleActive = "schedule_active";

        /// <summary><c>schedule_inactive</c> (T-1014): the schedule <c>schedule_id</c> is not active now.</summary>
        public const string ScheduleInactive = "schedule_inactive";

        /// <summary><c>has_equipped</c> (T-1017): the character wears the item <c>item_id</c>, or anything in the equipment slot <c>slot</c>, or that item in that slot.</summary>
        public const string HasEquipped = "has_equipped";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(BaseLevel, JobLevel, JobIs, JobIsNot, HasItem, HasStatus, QuestState, QuestStep, OutOfCombat, ScheduleActive, ScheduleInactive, HasEquipped);
    }
}
