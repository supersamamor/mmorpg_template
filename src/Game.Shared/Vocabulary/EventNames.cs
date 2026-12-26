namespace Game.Shared.Vocabulary
{
    /// <summary>Event bus event names. VOCABULARY.md: "Events (event bus)".</summary>
    public static class EventNames
    {
        /// <summary><c>EntitySpawned</c>: EntitySpawned event.</summary>
        public const string EntitySpawned = "EntitySpawned";

        /// <summary><c>EntityDied</c>: EntityDied event.</summary>
        public const string EntityDied = "EntityDied";

        /// <summary><c>MonsterKilled</c>: MonsterKilled event.</summary>
        public const string MonsterKilled = "MonsterKilled";

        /// <summary><c>DamageDealt</c>: DamageDealt event.</summary>
        public const string DamageDealt = "DamageDealt";

        /// <summary><c>ItemAcquired</c>: ItemAcquired event.</summary>
        public const string ItemAcquired = "ItemAcquired";

        /// <summary><c>ItemUsed</c>: ItemUsed event.</summary>
        public const string ItemUsed = "ItemUsed";

        /// <summary><c>ItemEquipped</c>: ItemEquipped event.</summary>
        public const string ItemEquipped = "ItemEquipped";

        /// <summary><c>NpcTalked</c>: NpcTalked event.</summary>
        public const string NpcTalked = "NpcTalked";

        /// <summary><c>ZoneEntered</c>: ZoneEntered event.</summary>
        public const string ZoneEntered = "ZoneEntered";

        /// <summary><c>LevelUp</c>: LevelUp event.</summary>
        public const string LevelUp = "LevelUp";

        /// <summary><c>JobLevelUp</c>: JobLevelUp event.</summary>
        public const string JobLevelUp = "JobLevelUp";

        /// <summary><c>JobChanged</c>: JobChanged event.</summary>
        public const string JobChanged = "JobChanged";

        /// <summary><c>SkillLearned</c>: SkillLearned event.</summary>
        public const string SkillLearned = "SkillLearned";

        /// <summary><c>QuestStarted</c>: QuestStarted event.</summary>
        public const string QuestStarted = "QuestStarted";

        /// <summary><c>QuestStepCompleted</c>: QuestStepCompleted event.</summary>
        public const string QuestStepCompleted = "QuestStepCompleted";

        /// <summary><c>QuestCompleted</c>: QuestCompleted event.</summary>
        public const string QuestCompleted = "QuestCompleted";

        /// <summary><c>StatusApplied</c>: StatusApplied event.</summary>
        public const string StatusApplied = "StatusApplied";

        /// <summary><c>StatusExpired</c>: StatusExpired event.</summary>
        public const string StatusExpired = "StatusExpired";

        /// <summary><c>EntityEnteredMap</c>: an entity was added to a map instance (spawn or warp arrival).</summary>
        public const string EntityEnteredMap = "EntityEnteredMap";

        /// <summary><c>EntityLeftMap</c>: an entity was removed from a map instance (despawn or warp departure).</summary>
        public const string EntityLeftMap = "EntityLeftMap";

        /// <summary><c>WarpRejected</c>: a warp was refused (unknown map or unwalkable target cell); the entity stayed.</summary>
        public const string WarpRejected = "WarpRejected";

        /// <summary><c>MovementStarted</c>: an entity began walking a new path (also when it is re-pathed mid-walk).</summary>
        public const string MovementStarted = "MovementStarted";

        /// <summary><c>CellReached</c>: a walking entity fully reached a cell.</summary>
        public const string CellReached = "CellReached";

        /// <summary><c>MovementStopped</c>: an entity stopped walking, with a reason.</summary>
        public const string MovementStopped = "MovementStopped";

        /// <summary><c>MoveRejected</c>: a move request was refused, with a reason; the entity did not change course.</summary>
        public const string MoveRejected = "MoveRejected";

        /// <summary><c>AggroGained</c>: a monster took a target (reason: an <c>AggroReasons</c> term).</summary>
        public const string AggroGained = "AggroGained";

        /// <summary><c>AggroLost</c>: a monster dropped its target and heads home (reason: an <c>AggroReasons</c> term).</summary>
        public const string AggroLost = "AggroLost";

        /// <summary><c>MonsterReturned</c>: a monster that gave up arrived back on its home cell; combat resets its damage shares and may heal it.</summary>
        public const string MonsterReturned = "MonsterReturned";

        /// <summary><c>AttackRequested</c>: a monster decided to auto-attack its target; combat resolves it.</summary>
        public const string AttackRequested = "AttackRequested";

        /// <summary><c>AttackRefused</c>: an attack request or intent was dropped (reason: an <c>AttackReasons</c> term).</summary>
        public const string AttackRefused = "AttackRefused";

        /// <summary><c>AttackStarted</c>: a player's auto-attack was accepted or switched target.</summary>
        public const string AttackStarted = "AttackStarted";

        /// <summary><c>AttackStopped</c>: a player's auto-attack ended (reason: an <c>AttackReasons</c> term).</summary>
        public const string AttackStopped = "AttackStopped";

        /// <summary><c>ExpGained</c>: a player earned base and job EXP from a kill.</summary>
        public const string ExpGained = "ExpGained";

        /// <summary><c>ExpLost</c>: a player lost base EXP on death.</summary>
        public const string ExpLost = "ExpLost";

        /// <summary><c>PlayerRespawned</c>: a dead player came back at the respawn point.</summary>
        public const string PlayerRespawned = "PlayerRespawned";

        /// <summary><c>ItemDropped</c>: a monster's drop became a ground item.</summary>
        public const string ItemDropped = "ItemDropped";

        /// <summary><c>ItemExpired</c>: a ground item disappeared after its lifetime.</summary>
        public const string ItemExpired = "ItemExpired";

        /// <summary><c>ItemUnequipped</c>: a player took an equipped item off (or another item displaced it).</summary>
        public const string ItemUnequipped = "ItemUnequipped";

        /// <summary><c>ItemDiscarded</c>: a player put an item from its inventory on the ground.</summary>
        public const string ItemDiscarded = "ItemDiscarded";

        /// <summary><c>ItemRefused</c>: the inventory refused an item intent; nothing changed.</summary>
        public const string ItemRefused = "ItemRefused";

        /// <summary><c>InventoryChanged</c>: a player's inventory, equipment or weight limit changed (what the owner is sent).</summary>
        public const string InventoryChanged = "InventoryChanged";

        /// <summary><c>CardInserted</c>: a player socketed a card into an equipment entry.</summary>
        public const string CardInserted = "CardInserted";

        /// <summary><c>ItemRefined</c>: a player tried to refine an equipment entry (success, or a failure that kept, lowered or broke it).</summary>
        public const string ItemRefined = "ItemRefined";

        /// <summary><c>StatusRemoved</c>: a status ended before its time (reason: a <c>StatusEndReasons</c> term).</summary>
        public const string StatusRemoved = "StatusRemoved";

        /// <summary><c>HpRestored</c>: a <c>heal</c> effect restored HP.</summary>
        public const string HpRestored = "HpRestored";

        /// <summary><c>SpRestored</c>: a <c>restore_sp</c> effect restored SP.</summary>
        public const string SpRestored = "SpRestored";

        /// <summary><c>KnockedBack</c>: a <c>knockback</c> effect pushed an entity (a same-map warp follows in phase 3).</summary>
        public const string KnockedBack = "KnockedBack";

        /// <summary><c>Teleported</c>: a <c>teleport</c> effect sent its caster somewhere (a warp follows in phase 3).</summary>
        public const string Teleported = "Teleported";

        /// <summary><c>SummonRequested</c>: a <c>summon</c> effect asks the spawner for monsters owned by its caster.</summary>
        public const string SummonRequested = "SummonRequested";

        /// <summary><c>MonsterSummoned</c>: the spawner created a summoned monster for its owner.</summary>
        public const string MonsterSummoned = "MonsterSummoned";

        /// <summary><c>AreaApplied</c>: an <c>area</c> effect ran its children on the entities in its square.</summary>
        public const string AreaApplied = "AreaApplied";

        /// <summary><c>SkillCastStarted</c>: a caster began casting a skill (cast time above 0).</summary>
        public const string SkillCastStarted = "SkillCastStarted";

        /// <summary><c>SkillRequested</c>: a caster finished casting (or has no cast time); combat resolves the skill.</summary>
        public const string SkillRequested = "SkillRequested";

        /// <summary><c>SkillUsed</c>: a skill resolved and its effects ran.</summary>
        public const string SkillUsed = "SkillUsed";

        /// <summary><c>SkillRefused</c>: a skill request was dropped (reason: a <c>SkillReasons</c> term).</summary>
        public const string SkillRefused = "SkillRefused";

        /// <summary>
        /// <c>SkillCostRequested</c> (T-1009): a player's cast ended on a skill with a <c>currency_cost</c>; combat asks the inventory to take
        /// the currency.
        /// </summary>
        public const string SkillCostRequested = "SkillCostRequested";

        /// <summary><c>SkillCostResolved</c> (T-1009): the inventory took a skill's currency cost, or refused to (the bag no longer holds it).</summary>
        public const string SkillCostResolved = "SkillCostResolved";

        /// <summary><c>SkillCastEnded</c>: a cast ended: done, cancelled or interrupted.</summary>
        public const string SkillCastEnded = "SkillCastEnded";

        /// <summary><c>SkillCooldownStarted</c>: a player's skill went on cooldown.</summary>
        public const string SkillCooldownStarted = "SkillCooldownStarted";

        /// <summary><c>SkillLearnRefused</c>: a learn_skill intent was refused.</summary>
        public const string SkillLearnRefused = "SkillLearnRefused";

        /// <summary><c>JobChangeRefused</c>: a change_job intent was refused.</summary>
        public const string JobChangeRefused = "JobChangeRefused";

        /// <summary><c>StatRaised</c> (T-503): a raise_stat spent stat points on a primary stat.</summary>
        public const string StatRaised = "StatRaised";

        /// <summary><c>StatRaiseRefused</c> (T-503): a raise_stat intent was refused.</summary>
        public const string StatRaiseRefused = "StatRaiseRefused";

        /// <summary><c>StatsReset</c> (T-503): a reset_stats effect put every allocated stat back and refunded the points.</summary>
        public const string StatsReset = "StatsReset";

        /// <summary><c>SkillsReset</c> (T-503): a reset_skills effect dropped every learned skill and refunded the points.</summary>
        public const string SkillsReset = "SkillsReset";

        /// <summary><c>DialogueShown</c> (T-601): a player's dialogue is at a node (the server sends it to the player).</summary>
        public const string DialogueShown = "DialogueShown";

        /// <summary><c>DialogueEnded</c> (T-601): a dialogue (and any service it opened) ended, for a <c>DialogueEndReasons</c> term.</summary>
        public const string DialogueEnded = "DialogueEnded";

        /// <summary><c>DialogueRefused</c> (T-601): a talk or dialogue_choice was refused, for a <c>DialogueReasons</c> term.</summary>
        public const string DialogueRefused = "DialogueRefused";

        /// <summary><c>ServiceOpened</c> (T-601): an <c>open_service</c> action opened an NPC service for a player.</summary>
        public const string ServiceOpened = "ServiceOpened";

        /// <summary>
        /// <c>ServiceRequested</c> (T-1022): an <c>open_service</c> effect ran: combat asks the dialogue system to open a service for its caster, with
        /// no NPC. Answered with <c>ServiceOpened</c> (its <c>Npc</c> is no entity).
        /// </summary>
        public const string ServiceRequested = "ServiceRequested";

        /// <summary><c>ShopOpened</c> (T-603): the <c>shop</c> service opened a shop for a player, with its priced stock (what the owner is sent as <c>shop</c>).</summary>
        public const string ShopOpened = "ShopOpened";

        /// <summary><c>QuestStartRequested</c> (T-601): a <c>start_quest</c> action asked for a quest to start. Nobody handles it until T-602.</summary>
        public const string QuestStartRequested = "QuestStartRequested";

        /// <summary><c>SavePointSet</c> (T-601): a <c>set_save_point</c> action moved a player's save point.</summary>
        public const string SavePointSet = "SavePointSet";

        /// <summary><c>DialogueEffectsRequested</c> (T-601): a <c>run_effects</c> action asks combat to run an effect list on a player.</summary>
        public const string DialogueEffectsRequested = "DialogueEffectsRequested";

        /// <summary><c>DialogueItemsRequested</c> (T-601): a choice's <c>take_item</c> / <c>give_item</c> actions ask the inventory to apply them as one transaction.</summary>
        public const string DialogueItemsRequested = "DialogueItemsRequested";

        /// <summary><c>DialogueItemsResolved</c> (T-601): the inventory applied or refused a <c>DialogueItemsRequested</c>.</summary>
        public const string DialogueItemsResolved = "DialogueItemsResolved";

        /// <summary><c>QuestProgressed</c> (T-602): an objective counter of a player's active quest moved, or its turn-in is held (a full bag) or no longer held.</summary>
        public const string QuestProgressed = "QuestProgressed";

        /// <summary><c>QuestAbandoned</c> (T-602): a player dropped an active quest (<c>abandon_quest</c>); its progress is gone and nothing came back.</summary>
        public const string QuestAbandoned = "QuestAbandoned";

        /// <summary><c>QuestRefused</c> (T-602): a quest start or abandon was refused, for a <c>QuestReasons</c> term; nothing changed.</summary>
        public const string QuestRefused = "QuestRefused";

        /// <summary><c>QuestItemsRequested</c> (T-602): a step's turn-in asks the inventory to take its consumed items and give the item and currency rewards as one transaction.</summary>
        public const string QuestItemsRequested = "QuestItemsRequested";

        /// <summary><c>QuestItemsResolved</c> (T-602): the inventory applied or refused a <c>QuestItemsRequested</c>.</summary>
        public const string QuestItemsResolved = "QuestItemsResolved";

        /// <summary><c>QuestRewardsRequested</c> (T-602): a completed quest's EXP, points, job unlocks and statuses, for combat (the progression host) to apply.</summary>
        public const string QuestRewardsRequested = "QuestRewardsRequested";

        /// <summary><c>OutfitGranted</c> (T-708): a player owns an outfit it did not own before.</summary>
        public const string OutfitGranted = "OutfitGranted";

        /// <summary><c>WardrobeChanged</c> (T-708): a player chose what shows in an outfit slot, or turned the hide switch.</summary>
        public const string WardrobeChanged = "WardrobeChanged";

        /// <summary><c>OutfitRefused</c> (T-708): a <c>set_outfit</c> was refused; nothing changed.</summary>
        public const string OutfitRefused = "OutfitRefused";

        /// <summary><c>QuestRewarded</c> (T-602): combat paid a completed quest's EXP, points and job unlocks (and statuses).</summary>
        public const string QuestRewarded = "QuestRewarded";

        /// <summary><c>QuestMarkersChanged</c> (T-602): the NPCs with a quest to offer or turn in changed for a player.</summary>
        public const string QuestMarkersChanged = "QuestMarkersChanged";

        /// <summary><c>AutopilotChanged</c> (T-604): what a player's quest autopilot is doing changed.</summary>
        public const string AutopilotChanged = "AutopilotChanged";

        /// <summary><c>AutopilotRefused</c> (T-604): a <c>start_autopilot</c> was refused; nothing changed.</summary>
        public const string AutopilotRefused = "AutopilotRefused";

        /// <summary><c>AdminActionApplied</c>: staff changed something through the admin API (T-804); raised on the admin event bus after the change is made and audited.</summary>
        public const string AdminActionApplied = "AdminActionApplied";

        /// <summary><c>PartyKillCredit</c> (T-902): party members near a kill get kill credit for it (the quest system counts their <c>kill</c> objectives).</summary>
        public const string PartyKillCredit = "PartyKillCredit";

        /// <summary><c>TradeAsked</c> (T-903): a player asked another on its map instance to trade; the asked one is told.</summary>
        public const string TradeAsked = "TradeAsked";

        /// <summary><c>TradeNoticed</c> (T-903): news about an ask for one player (sent, declined, expired).</summary>
        public const string TradeNoticed = "TradeNoticed";

        /// <summary><c>TradeChanged</c> (T-903): an open trade's offers, locks or confirms changed (or it opened); both sides are told.</summary>
        public const string TradeChanged = "TradeChanged";

        /// <summary><c>TradeRefused</c> (T-903): a trade intent was refused; nothing changed.</summary>
        public const string TradeRefused = "TradeRefused";

        /// <summary><c>TradeClosed</c> (T-903): an open trade ended for a player, with a "Trade ends" term.</summary>
        public const string TradeClosed = "TradeClosed";

        /// <summary><c>TradeSwapRequested</c> (T-903): both confirmed the same offers; the inventory swaps them on its next tick, all or nothing.</summary>
        public const string TradeSwapRequested = "TradeSwapRequested";

        /// <summary><c>TradeSwapResolved</c> (T-903): the inventory swapped a trade's offers, or refused (nothing moved).</summary>
        public const string TradeSwapResolved = "TradeSwapResolved";

        /// <summary><c>ItemsTraded</c> (T-903): two players swapped what they offered (items with their entry ids, currency); for quests, logs and audits.</summary>
        public const string ItemsTraded = "ItemsTraded";

        /// <summary><c>DamageAbsorbed</c> (T-1002): a status's <c>absorb</c> pool soaked damage before its bearer's HP.</summary>
        public const string DamageAbsorbed = "DamageAbsorbed";

        /// <summary><c>DamageRedirected</c> (T-1002): a <c>redirect</c> status sent a share of its bearer's damage to its applier.</summary>
        public const string DamageRedirected = "DamageRedirected";

        /// <summary><c>DeathPrevented</c> (T-1002): damage would have killed an entity; a status's <c>on_lethal</c> kept it at 1 HP.</summary>
        public const string DeathPrevented = "DeathPrevented";

        /// <summary>
        /// <c>InterruptRequested</c> (T-1003): an <c>interrupt</c> effect landed on an entity whose casts combat does not run (a monster); the
        /// monster AI answers with <c>SkillCastEnded</c> and <c>SkillInterrupted</c> if it is casting.
        /// </summary>
        public const string InterruptRequested = "InterruptRequested";

        /// <summary><c>SkillInterrupted</c> (T-1003): an <c>interrupt</c> effect ended an entity's running cast: who did it, to whom, which skill.</summary>
        public const string SkillInterrupted = "SkillInterrupted";

        /// <summary>
        /// <c>TauntRequested</c> (T-1004): a <c>taunt</c> effect landed on a monster of the wild side; the monster AI, which owns a monster's
        /// target, makes it fight the source for the duration unless the monster resists.
        /// </summary>
        public const string TauntRequested = "TauntRequested";

        /// <summary><c>Pulled</c> (T-1005): a <c>pull</c> effect drew an entity toward its source (a same-map warp follows in phase 3).</summary>
        public const string Pulled = "Pulled";

        /// <summary>
        /// <c>TriggerFired</c> (T-1006): the trigger system decided that a trigger of an entity fires (its event came, its chance and cooldown
        /// let it, the caps had room); combat runs its effects on its next tick.
        /// </summary>
        public const string TriggerFired = "TriggerFired";

        /// <summary><c>TriggerRunStarted</c> (T-1006): combat starts running a fired trigger's effects; every event up to <c>TriggerRunEnded</c> is their doing and fires no trigger.</summary>
        public const string TriggerRunStarted = "TriggerRunStarted";

        /// <summary><c>TriggerRunEnded</c> (T-1006): the effects of the trigger named by the last <c>TriggerRunStarted</c> have run.</summary>
        public const string TriggerRunEnded = "TriggerRunEnded";

        /// <summary>
        /// <c>AuraCovered</c> (T-1007): the aura system decided that an aura's bearer covers an entity (or covers it at another level, or in
        /// place of another bearer); combat holds the aura's status on it on its next tick.
        /// </summary>
        public const string AuraCovered = "AuraCovered";

        /// <summary><c>AuraUncovered</c> (T-1007): no aura covers the entity with that status any more; combat ends it (<c>aura_ended</c>) on its next tick.</summary>
        public const string AuraUncovered = "AuraUncovered";

        /// <summary>
        /// <c>ZoneRequested</c> (T-1008): a <c>zone</c> effect ran: combat asks the ground zone system to place the zone. Not the map's
        /// <c>ZoneEntered</c>, which is about a map zone (a safe zone).
        /// </summary>
        public const string ZoneRequested = "ZoneRequested";

        /// <summary><c>ZonePlaced</c> (T-1008): the ground zone system placed a ground zone (it may have ended an older one for a cap).</summary>
        public const string ZonePlaced = "ZonePlaced";

        /// <summary><c>ZoneArmed</c> (T-1008): a ground zone's <c>arm_delay_ms</c> is over: it acts from now on.</summary>
        public const string ZoneArmed = "ZoneArmed";

        /// <summary>
        /// <c>ZoneTriggered</c> (T-1008): the ground zone system decided that a ground zone acts (a "Ground zone phases" term: on an entity that
        /// entered, on one inside at a tick, or at its end); combat runs the effects on its next tick.
        /// </summary>
        public const string ZoneTriggered = "ZoneTriggered";

        /// <summary><c>ZoneEnded</c> (T-1008): a ground zone is gone, for a "Ground zone end reasons" term.</summary>
        public const string ZoneEnded = "ZoneEnded";

        /// <summary><c>ScheduleStarted</c> (T-1014): a schedule became active on this instance's calendar view.</summary>
        public const string ScheduleStarted = "ScheduleStarted";

        /// <summary><c>ScheduleEnded</c> (T-1014): a schedule stopped being active.</summary>
        public const string ScheduleEnded = "ScheduleEnded";

        /// <summary><c>DailyReset</c> (T-1014): a new game day began (the calendar's <c>daily_reset</c> time passed).</summary>
        public const string DailyReset = "DailyReset";

        /// <summary><c>WeeklyReset</c> (T-1014): a new game week began (the first daily reset of <c>week_starts</c>).</summary>
        public const string WeeklyReset = "WeeklyReset";

        /// <summary><c>LiveEventStarted</c> (T-1015): a live event (<c>event.*</c>) became active on this instance: its schedule started.</summary>
        public const string LiveEventStarted = "LiveEventStarted";

        /// <summary><c>LiveEventEnded</c> (T-1015): a live event stopped being active on this instance.</summary>
        public const string LiveEventEnded = "LiveEventEnded";

        /// <summary><c>DailyQuestsReset</c> (T-1016): a character's daily quests were reset for a new game day: completed marks gone, copies in progress dropped.</summary>
        public const string DailyQuestsReset = "DailyQuestsReset";

        /// <summary><c>MonsterSlain</c> (T-1017): a monster entered a safe zone of a map whose <c>safe_zone_monsters</c> is <c>slay</c> and died, credited to no one.</summary>
        public const string MonsterSlain = "MonsterSlain";

        /// <summary><c>BossPhaseChanged</c> (T-1018): a monster's HP first fell to or below a phase threshold of its definition: the phase fired.</summary>
        public const string BossPhaseChanged = "BossPhaseChanged";

        /// <summary><c>TrackChanged</c> (T-1016): a character's daily tracks changed (points, a claim, a voucher, a new day); it carries what the owner is shown.</summary>
        public const string TrackChanged = "TrackChanged";

        /// <summary><c>TrackRefused</c> (T-1016): a milestone claim or a voucher was refused; nothing changed.</summary>
        public const string TrackRefused = "TrackRefused";

        /// <summary><c>DuoCheckedIn</c> (T-1019): two bonded players, near each other, checked in; the quest system counts their <c>duo_check_in</c> objectives.</summary>
        public const string DuoCheckedIn = "DuoCheckedIn";

        /// <summary><c>DuoRefused</c> (T-1019): the duo system refused a check-in, a teleport or a revive, with a "Duo reasons" term.</summary>
        public const string DuoRefused = "DuoRefused";

        /// <summary><c>DuoSkillRequested</c> (T-1019): the duo system asks combat to run a skill's effects for a player on its partner (the revive).</summary>
        public const string DuoSkillRequested = "DuoSkillRequested";

        /// <summary><c>DungeonCleared</c> (T-1020): every monster a private map lists in <c>clear_monster_ids</c> has died in one instance; the players present get the credit.</summary>
        public const string DungeonCleared = "DungeonCleared";

        /// <summary><c>InstanceClosing</c> (T-1020): a private instance closes (an "Instance close reasons" term); the players inside are sent to its exit.</summary>
        public const string InstanceClosing = "InstanceClosing";

        /// <summary><c>CurrencyRewardRequested</c> (T-1021): a system asks the inventory, which alone keeps the bags, to add currency to a player's (a dungeon's clear reward).</summary>
        public const string CurrencyRewardRequested = "CurrencyRewardRequested";

        /// <summary><c>RiskChanged</c> (T-1023): a player's risk mode or pouch changed; carries what the owner is sent as <c>risk</c>.</summary>
        public const string RiskChanged = "RiskChanged";

        /// <summary><c>RiskModeRefused</c> (T-1023): a risk mode toggle was refused, with a "Risk reasons" term; nothing changed.</summary>
        public const string RiskModeRefused = "RiskModeRefused";

        /// <summary><c>StatusHoldRequested</c> (T-1023): a system asks combat, which alone changes statuses, to hold a status on a player at a number of stacks, with no timer.</summary>
        public const string StatusHoldRequested = "StatusHoldRequested";

        /// <summary><c>StallOpened</c> (T-1024): a player opened a vending stall on its cell.</summary>
        public const string StallOpened = "StallOpened";

        /// <summary><c>StallClosed</c> (T-1024): a player's vending stall closed, with a "Stall ends" term.</summary>
        public const string StallClosed = "StallClosed";

        /// <summary><c>StallChanged</c> (T-1024): a player's own stall, proceeds or rules changed; carries what the owner is sent as <c>stall</c>.</summary>
        public const string StallChanged = "StallChanged";

        /// <summary><c>StallShown</c> (T-1024): a player asked for a stall's listings (or just bought from it); carries what it is sent as <c>stall_shown</c>.</summary>
        public const string StallShown = "StallShown";

        /// <summary><c>StallRefused</c> (T-1024): a stall intent was refused, with a "Stall reasons" term; nothing changed.</summary>
        public const string StallRefused = "StallRefused";

        /// <summary><c>StallSold</c> (T-1024): a buyer bought units of a listing: the items, the price, the tax and both permanent ids, for logs and dupe audits.</summary>
        public const string StallSold = "StallSold";

        /// <summary><c>ChannelsShown</c> (T-1025): a player asked for the channels of its map, or a switch of its was refused; carries what it is sent as <c>channels</c>.</summary>
        public const string ChannelsShown = "ChannelsShown";

        /// <summary><c>ChannelRefused</c> (T-1025): a channel intent was refused, with a "Channel reasons" term; nothing changed.</summary>
        public const string ChannelRefused = "ChannelRefused";

        /// <summary><c>ChannelSwitched</c> (T-1025): a player left this channel of a map for another, by its own choice or by following its duo partner; raised on the channel it left.</summary>
        public const string ChannelSwitched = "ChannelSwitched";

        /// <summary><c>InstanceCompleted</c> (T-1026): what a private instance was made for is done (a war's match ended); its cleared grace starts.</summary>
        public const string InstanceCompleted = "InstanceCompleted";

        /// <summary><c>WarPointChanged</c> (T-1026): a capture point of a match has another holder (or none).</summary>
        public const string WarPointChanged = "WarPointChanged";

        /// <summary><c>WarMatchEnded</c> (T-1026): a guild war's match ended on this instance: the winner (or a tie), the scores and who was inside.</summary>
        public const string WarMatchEnded = "WarMatchEnded";

        /// <summary><c>PremiumBalanceChanged</c> (T-1053): an account's premium currency changed (or was read for a new game): the account and its whole balance, for the client's display.</summary>
        public const string PremiumBalanceChanged = "PremiumBalanceChanged";

        /// <summary><c>PremiumShortfall</c> (T-1053, ADR-008 R17): a refund could not take all it granted because it was spent already: the account, the order and what is unrecovered, for staff.</summary>
        public const string PremiumShortfall = "PremiumShortfall";

        /// <summary><c>SupportShareChanged</c> (T-1097): whether a follower in support mode shares its party's EXP changed (the anti-leech guard, <c>support.share_window_ms</c>); combat holds it.</summary>
        public const string SupportShareChanged = "SupportShareChanged";

        /// <summary>Every term in this category, in documentation order.</summary>
        public static readonly VocabularySet All = new VocabularySet(
            EntitySpawned,
            EntityDied,
            MonsterKilled,
            DamageDealt,
            ItemAcquired,
            ItemUsed,
            ItemEquipped,
            NpcTalked,
            ZoneEntered,
            LevelUp,
            JobLevelUp,
            JobChanged,
            SkillLearned,
            QuestStarted,
            QuestStepCompleted,
            QuestCompleted,
            StatusApplied,
            StatusExpired,
            EntityEnteredMap,
            EntityLeftMap,
            WarpRejected,
            MovementStarted,
            CellReached,
            MovementStopped,
            MoveRejected,
            AggroGained,
            AggroLost,
            MonsterReturned,
            AttackRequested,
            AttackRefused,
            AttackStarted,
            AttackStopped,
            ExpGained,
            ExpLost,
            PlayerRespawned,
            ItemDropped,
            ItemExpired,
            ItemUnequipped,
            ItemDiscarded,
            ItemRefused,
            InventoryChanged,
            CardInserted,
            ItemRefined,
            StatusRemoved,
            HpRestored,
            SpRestored,
            KnockedBack,
            Teleported,
            SummonRequested,
            MonsterSummoned,
            AreaApplied,
            SkillCastStarted,
            SkillRequested,
            SkillUsed,
            SkillRefused,
            SkillCostRequested,
            SkillCostResolved,
            SkillCastEnded,
            SkillCooldownStarted,
            SkillLearnRefused,
            JobChangeRefused,
            StatRaised,
            StatRaiseRefused,
            StatsReset,
            SkillsReset,
            DialogueShown,
            DialogueEnded,
            DialogueRefused,
            ServiceOpened,
            ServiceRequested,
            ShopOpened,
            QuestStartRequested,
            SavePointSet,
            DialogueEffectsRequested,
            DialogueItemsRequested,
            DialogueItemsResolved,
            QuestProgressed,
            QuestAbandoned,
            QuestRefused,
            QuestItemsRequested,
            QuestItemsResolved,
            QuestRewardsRequested,
            QuestRewarded,
            QuestMarkersChanged,
            AutopilotChanged,
            AutopilotRefused,
            OutfitGranted,
            WardrobeChanged,
            OutfitRefused,
            AdminActionApplied,
            PartyKillCredit,
            TradeAsked,
            TradeNoticed,
            TradeChanged,
            TradeRefused,
            TradeClosed,
            TradeSwapRequested,
            TradeSwapResolved,
            ItemsTraded,
            DamageAbsorbed,
            DamageRedirected,
            DeathPrevented,
            InterruptRequested,
            SkillInterrupted,
            TauntRequested,
            Pulled,
            TriggerFired,
            TriggerRunStarted,
            TriggerRunEnded,
            AuraCovered,
            AuraUncovered,
            ZoneRequested,
            ZonePlaced,
            ZoneArmed,
            ZoneTriggered,
            ZoneEnded,
            ScheduleStarted,
            ScheduleEnded,
            DailyReset,
            WeeklyReset,
            LiveEventStarted,
            LiveEventEnded,
            DailyQuestsReset,
            TrackChanged,
            TrackRefused,
            MonsterSlain,
            BossPhaseChanged,
            DuoCheckedIn,
            DuoRefused,
            DuoSkillRequested,
            DungeonCleared,
            InstanceClosing,
            CurrencyRewardRequested,
            RiskChanged,
            RiskModeRefused,
            StatusHoldRequested,
            StallOpened,
            StallClosed,
            StallChanged,
            StallShown,
            StallRefused,
            StallSold,
            ChannelsShown,
            ChannelRefused,
            ChannelSwitched,
            InstanceCompleted,
            WarPointChanged,
            WarMatchEnded,
            PremiumBalanceChanged,
            PremiumShortfall,
            SupportShareChanged);
    }
}
