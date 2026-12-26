using Game.Shared.Definitions;
using Game.Shared.Vocabulary;

namespace Game.Tests.Definitions;

public class VocabularyTests
{
    // Expected values are copied from docs/VOCABULARY.md, in document order.
    public static TheoryData<string, VocabularySet, string[]> Categories => new()
    {
        { "Id namespaces", IdPrefixes.All, ["job.", "skill.", "item.", "monster.", "status.", "quest.", "npc.", "dialogue.", "shop.", "outfit.", "schedule.", "event.", "track.", "risk_mode.", "war.", "premium.", "map.", "drop.", "exp."] },
        { "Asset key prefixes", AssetKeyPrefixes.All, ["model.", "anim.", "scene.", "tex.", "mat.", "vfx.", "sprite.", "icon.", "ui.", "portrait.", "sfx.", "music.", "font.", "ambience."] },
        { "Asset plan kinds", AssetPlanKinds.All, ["model", "scene", "animation", "vfx", "sfx", "ambience", "music"] },   // T-1085
        { "Asset routes", AssetRoutes.All, ["meshy", "elevenlabs", "hand", "code", "cc0", "placeholder_ok"] },
        { "Asset plan statuses", AssetPlanStatuses.All, ["needs_design", "designed", "generated", "in_game"] },
        { "Audio buses", AudioBuses.All, ["music", "sfx", "ui", "ambient"] },
        { "Audio default categories", AudioCategories.Fixed, ["monster.aggro", "monster.hit", "monster.die", "item.use", "item.equip", "ui.tap", "ui.open", "ui.close", "ui.error"] },
        { "Directions", Directions.All, ["n", "ne", "e", "se", "s", "sw", "w", "nw"] },
        { "Cell flags", CellFlags.All, ["walkable", "blocks_los"] },
        { "Map object types", MapObjectTypes.All, ["spawn", "warp", "npc", "zone"] },
        { "Zone kinds", ZoneKinds.All, ["safe", "pvp", "checkpoint", "stall", "camera", "capture", "team_base"] },   // T-1026: capture, team_base;   // T-1017: checkpoint; T-1024: stall; T-1043: camera
        { "Safe zone monster rules", SafeZoneMonsterRules.All, ["ignore", "slay"] },   // T-1017
        { "Map instance modes", MapInstanceModes.All, ["shared", "party", "duo", "war"] },   // T-1026: war;   // T-1020; duo: T-1021
        { "Instance lockouts", InstanceLockouts.All, ["none", "daily"] },
        { "Instance reasons", InstanceReasons.All, ["party_too_large", "instance_full", "locked_out", "in_combat", "instances_busy", "no_bond", "partner_away", "no_match"] },   // T-1026: no_match
        { "Instance close reasons", InstanceCloseReasons.All, ["expired", "empty", "cleared"] },
        { "Appearance option namespaces", AppearanceIdPrefixes.All, ["face.", "hair.", "skin.", "haircolor."] },
        { "Genders", Genders.All, ["male", "female"] },
        { "Appearance colour roles", AppearanceColorRoles.All, ["skin", "hair", "cloth"] },
        { "Attach points", AttachPoints.All, ["head", "face", "mouth", "back", "hand_r", "hand_l"] },
        { "Animation ids", AnimationIds.All, ["idle", "walk", "attack", "cast", "hit", "die", "sit", "pick_up"] },
        { "Primary stats", PrimaryStats.All, ["str", "agi", "vit", "int", "dex", "luk"] },
        { "Derived stats", DerivedStats.All, ["max_hp", "max_sp", "atk", "matk", "def", "mdef", "hit", "flee", "crit", "aspd", "move_speed", "cast_time_mod", "hp_regen", "sp_regen", "weight_limit", "crit_damage", "damage_dealt", "damage_taken", "heal_power", "heal_taken", "skill_range", "threat", "cooldown_mod", "sp_cost_mod", "shop_buy_mod", "shop_sell_mod", "item_power", "item_cooldown_mod", "exp_gain", "refine_bonus"] },
        { "Modifier ops", ModifierOps.All, ["flat", "percent", "override"] },
        { "Elements", Elements.All, ["neutral", "fire", "water", "earth", "wind", "holy", "shadow", "poison", "ghost", "undead"] },
        { "Races", MonsterRaces.All, ["formless", "beast", "plant", "insect", "fish", "demon", "undead", "humanoid", "dragon", "angel"] },
        { "Sizes", MonsterSizes.All, ["small", "medium", "large"] },
        { "Effect types", EffectTypes.All, ["damage", "heal", "restore_sp", "apply_status", "remove_status", "modify_stat", "knockback", "teleport", "summon", "area", "reset_stats", "reset_skills", "interrupt", "taunt", "pull", "reduce_cooldown", "zone", "chain", "random", "revive", "open_service"] },
        { "Trigger events", TriggerEvents.All, ["hit", "crit", "kill", "skill_used", "status_tick", "damaged", "interrupted_other", "weakness_hit", "boss_phase"] },
        { "Trigger targets", TriggerTargets.All, ["self", "other", "party"] },
        { "Aura sides", AuraSides.All, ["party", "enemies"] },
        { "Ground zone sides", GroundZoneSides.All, ["enemies", "allies"] },
        { "Ground zone phases", GroundZonePhases.All, ["enter", "tick", "expire"] },
        { "Ground zone end reasons", GroundZoneEndReasons.All, ["expired", "spent", "replaced", "caster_gone"] },
        { "Trigger variables", FormulaVariables.TriggerEvent, ["event_amount", "event_sp_cost"] },
        { "Teleport modes", TeleportModes.All, ["behind_target", "away"] },
        { "Outfit slots", OutfitSlots.All, ["head", "face", "body", "back", "feet"] },
        { "Outfit reasons", OutfitReasons.All, ["unknown_slot", "unknown_outfit", "not_owned", "slot_not_covered", "wrong_gender"] },
        { "Equipment slots", EquipSlots.All, ["head_top", "head_mid", "head_low", "body", "weapon", "shield", "garment", "footgear", "accessory_1", "accessory_2"] },
        { "Weapon types", WeaponTypes.All, ["unarmed", "dagger", "sword_1h", "sword_2h", "spear", "axe", "mace", "staff", "bow", "knuckle"] },
        { "Item kinds", ItemKinds.All, ["consumable", "equip", "card", "material", "quest", "ammo"] },
        { "Quest objective types", QuestObjectiveTypes.All, ["kill", "collect", "talk", "reach", "level", "job", "use_item", "equip", "refine", "duo_check_in", "clear_dungeon"] },   // T-1020: clear_dungeon
        { "Reward types", RewardTypes.All, ["exp", "item", "currency", "skill_point", "stat_point", "unlock_job", "status", "outfit"] },
        { "Dialogue condition types", DialogueConditionTypes.All, ["base_level", "job_level", "job_is", "job_is_not", "has_item", "has_status", "quest_state", "quest_step", "out_of_combat", "schedule_active", "schedule_inactive", "has_equipped"] },
        { "Weekdays", Weekdays.All, ["mon", "tue", "wed", "thu", "fri", "sat", "sun"] },   // T-1014
        { "Quest states", QuestStates.All, ["not_started", "available", "active", "completed"] },
        { "Quest reasons", QuestReasons.All, ["unknown_quest", "already_active", "already_completed", "base_level_too_low", "wrong_job", "quest_not_completed", "too_many_active", "not_active", "inventory_full", "too_heavy", "missing_item"] },
        { "Quest changes", QuestChanges.All, ["accepted", "progress", "step_done", "completed", "abandoned"] },
        { "Quest markers", QuestMarkers.All, ["offer", "turn_in"] },
        { "Autopilot modes", AutopilotModes.All, ["running", "paused", "off"] },
        { "Autopilot activities", AutopilotActivities.All, ["travelling", "hunting", "gathering", "talking", "waiting", "fighting", "returning", "following", "healing", "buffing", "assisting"] },
        { "Autopilot reasons", AutopilotReasons.All, ["disabled", "dead", "time_limit", "empty_queue", "too_many_quests", "unknown_quest", "duplicate_quest", "not_active", "too_many_skills", "unknown_skill", "not_learned", "passive_skill", "level_too_high", "instance"] },
        { "Autopilot pauses", AutopilotPauses.All, ["needs_level", "needs_job", "needs_equip", "needs_item_use", "no_source", "unreachable", "no_progress", "no_safe_choice"] },
        { "Autopilot stops", AutopilotStops.All, ["finished", "stopped", "manual_input", "died", "logout", "disconnected", "bag_full", "time_limit", "quest_abandoned", "low_hp", "left_area", "nothing_to_fight", "leader_left_map", "left_party", "leader_died", "leader_lost"] },
        { "Auto-battle filters", AutoBattleFilters.All, ["nearby", "attackers", "with_bosses"] },
        { "Auto-battle reasons", AutoBattleReasons.All, ["battle_disabled", "unknown_filter", "quests_given"] },
        { "Support reasons", SupportReasons.All, ["support_disabled", "mixed_modes", "not_in_party", "leader_is_self", "leader_away", "leader_dead", "heal_below_out_of_range"] },
        { "Dialogue action types", DialogueActionTypes.All, ["start_quest", "set_save_point", "run_effects", "take_item", "give_item", "open_service"] },
        { "Service ids", ServiceIds.All, ["refine", "shop", "storage", "vending"] },
        { "Dialogue reasons", DialogueReasons.All, ["target_gone", "invalid_target", "dead", "no_dialogue", "unreachable", "cancelled", "invalid_choice", "busy", "missing_item", "inventory_full", "too_heavy", "cannot_afford", "too_soon"] },
        { "Dialogue end reasons", DialogueEndReasons.All, ["finished", "closed", "moved_away", "warped", "died", "replaced", "npc_gone", "disconnected"] },
        { "Monster AI states", AiStates.All, ["idle", "wander", "chase", "attack", "return"] },
        { "Aggro reasons", AggroReasons.All, ["sighted", "attacked", "taunted", "threat", "taunt_ended", "target_gone", "leash", "unreachable"] },
        { "Events", EventNames.All, ["EntitySpawned", "EntityDied", "MonsterKilled", "DamageDealt", "ItemAcquired", "ItemUsed", "ItemEquipped", "NpcTalked", "ZoneEntered", "LevelUp", "JobLevelUp", "JobChanged", "SkillLearned", "QuestStarted", "QuestStepCompleted", "QuestCompleted", "StatusApplied", "StatusExpired", "EntityEnteredMap", "EntityLeftMap", "WarpRejected", "MovementStarted", "CellReached", "MovementStopped", "MoveRejected", "AggroGained", "AggroLost", "MonsterReturned", "AttackRequested", "AttackRefused", "AttackStarted", "AttackStopped", "ExpGained", "ExpLost", "PlayerRespawned", "ItemDropped", "ItemExpired", "ItemUnequipped", "ItemDiscarded", "ItemRefused", "InventoryChanged", "CardInserted", "ItemRefined", "StatusRemoved", "HpRestored", "SpRestored", "KnockedBack", "Teleported", "SummonRequested", "MonsterSummoned", "AreaApplied", "SkillCastStarted", "SkillRequested", "SkillUsed", "SkillRefused", "SkillCostRequested", "SkillCostResolved", "SkillCastEnded", "SkillCooldownStarted", "SkillLearnRefused", "JobChangeRefused", "StatRaised", "StatRaiseRefused", "StatsReset", "SkillsReset", "DialogueShown", "DialogueEnded", "DialogueRefused", "ServiceOpened", "ServiceRequested", "ShopOpened", "QuestStartRequested", "SavePointSet", "DialogueEffectsRequested", "DialogueItemsRequested", "DialogueItemsResolved", "QuestProgressed", "QuestAbandoned", "QuestRefused", "QuestItemsRequested", "QuestItemsResolved", "QuestRewardsRequested", "QuestRewarded", "QuestMarkersChanged", "AutopilotChanged", "AutopilotRefused", "OutfitGranted", "WardrobeChanged", "OutfitRefused", "AdminActionApplied", "PartyKillCredit", "TradeAsked", "TradeNoticed", "TradeChanged", "TradeRefused", "TradeClosed", "TradeSwapRequested", "TradeSwapResolved", "ItemsTraded", "DamageAbsorbed", "DamageRedirected", "DeathPrevented", "InterruptRequested", "SkillInterrupted", "TauntRequested", "Pulled", "TriggerFired", "TriggerRunStarted", "TriggerRunEnded", "AuraCovered", "AuraUncovered", "ZoneRequested", "ZonePlaced", "ZoneArmed", "ZoneTriggered", "ZoneEnded", "ScheduleStarted", "ScheduleEnded", "DailyReset", "WeeklyReset", "LiveEventStarted", "LiveEventEnded", "DailyQuestsReset", "TrackChanged", "TrackRefused", "MonsterSlain", "BossPhaseChanged", "DuoCheckedIn", "DuoRefused", "DuoSkillRequested", "DungeonCleared", "InstanceClosing", "CurrencyRewardRequested", "RiskChanged", "RiskModeRefused", "StatusHoldRequested", "StallOpened", "StallClosed", "StallChanged", "StallShown", "StallRefused", "StallSold", "ChannelsShown", "ChannelRefused", "ChannelSwitched", "InstanceCompleted", "WarPointChanged", "WarMatchEnded", "PremiumBalanceChanged", "PremiumShortfall", "SupportShareChanged"] },   // the last three: T-1023
        { "Attack reasons", AttackReasons.All, ["attacker_dead", "target_dead", "target_gone", "out_of_range", "no_line_of_sight", "safe_zone", "invalid_target", "unreachable", "cancelled", "overweight", "cannot_attack"] },
        { "Skill reasons", SkillReasons.All, ["caster_dead", "target_dead", "target_gone", "out_of_range", "no_line_of_sight", "safe_zone", "invalid_target", "cannot_use_skills", "not_learned", "level_too_high", "passive_skill", "not_enough_sp", "cannot_afford", "on_cooldown", "wrong_weapon", "unknown_skill", "not_in_tree", "at_max_level", "prerequisite_not_met", "not_enough_points", "unknown_job", "same_job", "wrong_parent_job", "base_level_too_low", "job_level_too_low", "quest_not_completed", "not_unlocked"] },
        { "Stat reasons", StatReasons.All, ["unknown_stat", "invalid_amount", "at_max_value", "not_enough_points", "dead"] },
        { "Status end reasons", StatusEndReasons.All, ["removed", "died", "warped", "depleted", "broken", "aura_ended"] },
        { "Item reasons", ItemReasons.All, ["item_gone", "not_yours", "unreachable", "cancelled", "too_heavy", "inventory_full", "not_usable", "cooldown", "not_equipment", "wrong_slot", "level_too_low", "wrong_job", "not_equipped", "item_equipped", "invalid_quantity", "not_a_card", "card_does_not_fit", "no_free_socket", "not_refinable", "at_max_refine", "missing_material", "reset_in_combat", "reset_dead", "nothing_to_reset", "service_required", "out_of_range", "not_in_stock", "quantity_limit", "cannot_afford", "not_sellable", "currency_full", "dead", "pouch_full", "stall_open"] },   // pouch_full: T-1023
        { "Weight states", WeightStates.All, ["normal", "burdened", "overweight"] },
        { "Inventory changes", InventoryChanges.All, ["picked_up", "used", "equipped", "unequipped", "dropped", "weight", "card_inserted", "refined", "exchanged", "quest", "shop_buy", "shop_sell", "staff", "traded", "guild_founded", "guild_storage", "storage", "skill_cost", "reward", "banked", "stall_fee", "stall_sold", "stall_bought", "stall_collected"] },   // banked: T-1023
        { "Refine failures", RefineFailures.All, ["keep", "down", "break"] },
        { "Refine results", RefineResults.All, ["success", "keep", "down", "break"] },
        { "Hit results", HitResults.All, ["hit", "crit", "miss", "status", "immune", "absorbed", "redirected"] },
        { "Currency", Currencies.All, ["currency", "premium_currency"] },
        { "Premium ledger kinds", PremiumLedgerKinds.All, ["grant", "spend", "revoke"] },   // T-1053
        { "Premium ledger reasons", PremiumReasons.All, ["store_order", "ad_reward", "pass_reward", "staff_grant", "staff_revoke", "refund", "purchase"] },
        { "Premium outcomes", PremiumOutcomes.All, ["done", "repeated", "refused"] },
        { "Premium refusals", PremiumRefusals.All, ["invalid_amount", "invalid_id", "id_conflict", "not_enough", "balance_full", "unknown_order", "not_delivered"] },
        { "Premium grant kinds", PremiumGrantKinds.All, ["outfit", "premium_currency", "item"] },
        { "Account errors", AccountErrors.All, ["invalid_request", "invalid_username", "invalid_password", "same_password", "username_taken", "invalid_credentials", "account_deleting", "invalid_session", "rate_limited", "invalid_name", "invalid_appearance", "name_taken", "no_free_slot", "unknown_character", "character_in_use", "unavailable", "account_banned", "guild_storage_not_empty", "unknown_world", "world_closed"] },
        { "World statuses", WorldStatuses.All, ["normal", "busy", "full", "closed", "offline"] },   // T-819
        { "Staff roles", StaffRoles.All, ["support", "gm", "admin"] },
        { "Admin actions", AdminActions.All, ["kick", "ban", "unban", "mute", "unmute", "give_item", "remove_item", "change_currency", "unstick", "announce", "start_maintenance", "end_maintenance", "open_request", "complete_request", "cancel_request", "close_report", "set_player_limit", "open_logins", "close_logins", "open_new_characters", "close_new_characters", "close_stall", "move_character_channel", "premium_grant", "premium_revoke"] },
        { "Admin target kinds", AdminTargetKinds.All, ["account", "character", "request", "server", "chat_report", "world"] },
        { "Admin errors", AdminErrors.All, ["invalid_request", "unauthorized", "invalid_staff", "unknown_role", "forbidden", "reason_required", "not_found", "unknown_target", "rate_limited", "timeout", "unavailable", "already_banned", "not_banned", "already_muted", "not_muted", "character_busy", "never_saved", "unknown_item", "item_gone", "not_enough", "inventory_full", "currency_limit", "maintenance_on", "maintenance_off", "request_closed", "account_deleting", "report_closed", "out_of_scope", "row_lost", "not_in_world", "no_stall", "not_channeled", "unknown_channel", "same_channel", "channel_full", "dead", "in_combat", "trading", "stall_open", "on_cooldown"] },
        { "Admin scopes", AdminScopes.All, ["world", "every_world"] },   // T-821
        { "Admin outcomes", AdminOutcomes.All, ["done", "accepted", "refused"] },
        { "Sanction kinds", SanctionKinds.All, ["ban", "mute"] },
        { "Support request kinds", SupportRequestKinds.All, ["deletion", "export"] },
        { "Support request statuses", SupportRequestStatuses.All, ["open", "done", "cancelled"] },
        { "Announcement kinds", Game.Shared.Protocol.AnnouncementKinds.All, ["staff", "maintenance", "event"] },
        { "Quest resets", QuestResets.All, ["daily"] },   // T-1016
        { "Track reasons", TrackReasons.All, ["unknown_track", "unknown_milestone", "not_enough_points", "already_claimed", "no_voucher", "no_missed_day", "busy", "inventory_full", "too_heavy"] },
        { "Bonus kinds", BonusKinds.All, ["exp", "job_exp", "currency", "drop_rate", "affinity"] },   // T-1015
        { "Chat channels", ChatChannels.All, ["map", "whisper", "party", "guild", "system"] },
        { "Chat reasons", ChatReasons.All, ["muted", "rate_limited", "not_online", "invalid_target", "empty", "too_long", "invalid_channel", "unavailable", "unknown_character", "already_blocked", "not_blocked", "block_limit", "unknown_line", "already_reported"] },
        { "Chat report statuses", ChatReportStatuses.All, ["open", "closed"] },
        { "Party reasons", PartyReasons.All, ["not_online", "invalid_target", "full", "already_in_party", "invite_pending", "not_leader", "not_in_party", "no_invite", "rate_limited"] },
        { "Party notices", PartyNotices.All, ["invite_sent", "declined", "expired", "joined", "left", "kicked", "leader", "disbanded"] },
        { "Job roles", JobRoles.All, ["tank", "healer", "damage", "support"] },   // T-1021
        { "Queue slot roles", QueueSlotRoles.All, ["tank", "healer", "damage", "support", "any"] },
        { "Queue states", QueueStates.All, ["idle", "queued", "matched"] },
        { "Queue reasons", QueueReasons.All, ["already_queued", "not_queued", "not_leader", "member_away", "no_dungeon", "level", "locked_out", "in_instance", "party_too_large", "no_match", "rate_limited", "unavailable"] },
        { "Risk reasons", RiskReasons.All, ["unknown_mode", "already_on", "not_on", "safe_zone", "in_combat", "on_cooldown", "not_here"] },   // T-1023; T-1026: not_here
        // T-1026: guild wars
        { "Map hostility", MapHostility.All, ["none", "teams"] },
        { "War phases", WarPhases.All, ["idle", "signup", "match", "over"] },
        { "War outcomes", WarOutcomes.All, ["win", "loss", "tie"] },
        { "War reward states", WarRewardStates.All, ["full", "reduced", "withheld", "bag_full"] },
        { "War reasons", WarReasons.All, ["unknown_war", "no_guild", "not_leader", "not_open", "already_signed_up", "not_signed_up", "not_running", "no_match", "match_over", "team_full", "already_inside", "not_inside", "dead", "in_combat", "stall_open", "risk_on", "in_instance", "rate_limited", "unavailable"] },
        { "War notices", WarNotices.All, ["signup_open", "signed_up", "withdrawn", "paired", "bye", "entering", "left", "removed", "ended"] },
        { "Risk notices", RiskNotices.All, ["on", "off", "ended", "pouched", "banked", "bank_refused", "lost"] },
        { "Channel reasons", ChannelReasons.All, ["not_channeled", "unknown_channel", "same_channel", "channel_full", "dead", "in_combat", "trading", "stall_open", "on_cooldown", "rate_limited"] },   // T-1025
        // T-1024: vending stalls
        { "Stall reasons", StallReasons.All, ["service_required", "not_in_stall_zone", "cell_taken", "level_too_low", "already_open", "not_open", "in_combat", "risk_on", "dead", "invalid_sign", "no_listings", "too_many_listings", "duplicate_item", "invalid_quantity", "invalid_price", "stall_value_limit", "item_gone", "item_equipped", "not_tradeable", "cannot_afford", "stall_closed", "stale", "too_far", "own_stall", "blocked", "cannot_trade", "inventory_full", "too_heavy", "currency_full", "rate_limited"] },
        { "Stall ends", StallEnds.All, ["closed", "sold_out", "expired", "left", "dead", "zone", "restart"] },
        { "Stall notices", StallNotices.All, ["opened", "sold", "closed", "collected"] },
        { "Stall signs", StallSigns.All, ["general", "gear", "supplies", "materials", "cards"] },
        { "Queue notices", QueueNotices.All, ["queued", "left", "requeued", "dropped", "job_changed", "party_changed", "in_instance", "entering", "bonus_on", "bonus_off", "bonus_lost", "not_entered"] },
        { "Duo reasons", DuoReasons.All, ["not_online", "invalid_target", "already_bonded", "ask_pending", "no_ask", "cooldown", "not_bonded", "invalid_card", "locked", "partner_away", "too_far", "dead", "not_dead", "in_combat", "unreached_map", "instance", "already_there", "on_cooldown", "rate_limited", "unavailable"] },   // T-1019
        { "Duo notices", DuoNotices.All, ["ask_sent", "declined", "expired", "bonded", "broken", "checked_in", "level_up", "card_saved"] },
        { "Duo unlocks", DuoUnlocks.All, ["exp_status", "teleport", "revive"] },
        { "Duo card option namespaces", DuoOptionPrefixes.All, ["playstyle.", "shift.", "voice.", "dept."] },
        { "Trade reasons", TradeReasons.All, ["not_online", "invalid_target", "busy", "too_far", "dead", "ask_pending", "no_ask", "rate_limited", "not_trading", "not_tradeable", "item_gone", "item_equipped", "invalid_quantity", "offer_full", "not_locked", "stale", "swapping", "cannot_trade"] },
        { "Trade notices", TradeNotices.All, ["ask_sent", "declined", "expired"] },
        { "Trade ends", TradeEnds.All, ["done", "cancelled", "too_far", "dead", "left_map", "disconnected", "left", "too_heavy", "inventory_full", "currency_full", "offer_changed"] },
        { "Guild permissions", GuildPermissions.All, ["invite", "kick", "edit_notice", "set_rank", "storage_deposit", "storage_items", "storage_currency", "storage_log"] },
        { "Guild storage moves", GuildStorageMoves.All, ["deposit", "withdraw"] },
        { "Guild reasons", GuildReasons.All, ["not_online", "invalid_target", "invalid_name", "name_taken", "invalid_emblem", "already_in_guild", "not_in_guild", "invite_pending", "no_invite", "full", "not_allowed", "rank_too_high", "invalid_ranks", "too_long", "cannot_afford", "busy", "rate_limited", "unavailable", "item_gone", "item_equipped", "not_tradeable", "storage_full", "inventory_full", "too_heavy", "currency_full", "storage_not_empty"] },
        { "Storage reasons", StorageReasons.All, ["service_required", "out_of_range", "item_gone", "item_equipped", "not_tradeable", "storage_full", "inventory_full", "too_heavy", "currency_full", "rate_limited", "unavailable"] },
        { "Guild news", GuildNews.All, ["invite_sent", "declined", "expired", "founded", "joined", "left", "kicked", "rank", "leader", "ranks", "notice", "disbanded"] },
        { "Party EXP share variables", FormulaVariables.PartyShare, ["exp", "share_count", "level_spread"] },
        { "Formula functions", FormulaFunctions.All, ["min", "max", "floor", "ceil", "round", "clamp", "pow", "sqrt"] },
    };

    [Theory]
    [MemberData(nameof(Categories))]
    public void Category_matches_vocabulary_doc_in_order(string category, VocabularySet set, string[] expected)
    {
        set.Ordered.ShouldBe(expected, category);
        set.Count.ShouldBe(expected.Length);
        foreach (var value in expected) set.Contains(value).ShouldBeTrue(value);
    }

    [Fact]
    public void Sets_are_ordinal_and_reject_unknown_values()
    {
        Elements.All.Contains("Fire").ShouldBeFalse();
        Elements.All.Contains("lightning").ShouldBeFalse();
        Elements.All.Contains(null!).ShouldBeFalse();
    }

    [Fact]
    public void Sets_are_IReadOnlySet_on_modern_targets()
    {
        IReadOnlySet<string> set = Directions.All;
        set.SetEquals(["n", "ne", "e", "se", "s", "sw", "w", "nw"]).ShouldBeTrue();
    }

    [Fact]
    public void Duplicate_terms_are_rejected()
    {
        Should.Throw<ArgumentException>(() => new VocabularySet("a", "b", "a"));
        Should.Throw<ArgumentException>(() => VocabularySet.Union(PrimaryStats.All, PrimaryStats.All));
    }

    [Fact]
    public void Stats_is_primary_then_derived()
    {
        Stats.All.Ordered.ShouldBe(PrimaryStats.All.Concat(DerivedStats.All));
    }

    [Fact]
    public void Formula_variables_cover_caster_target_and_skill()
    {
        foreach (var name in new[] { "base_level", "job_level", "weapon_atk", "refine", "str", "max_hp", "move_speed", "level", "t_def", "t_vit", "t_level", "hp_percent", "t_hp_percent", "distance", "carried_weight", "crit_damage", "t_damage_taken", "stacks", "t_stacks" })
            FormulaVariables.All.Contains(name).ShouldBeTrue(name);

        FormulaVariables.All.Contains("foo").ShouldBeFalse();
        FormulaVariables.All.Contains("t_foo").ShouldBeFalse();
        foreach (var stat in Stats.All) FormulaVariables.Target.Contains("t_" + stat).ShouldBeTrue(stat);
    }

    [Fact]
    public void Enums_mirror_their_vocabulary_lists_in_snake_case()
    {
        Enum.GetNames<ItemKind>().Select(ToSnakeCase).ShouldBe(ItemKinds.All.Ordered);
        Enum.GetNames<ModifierOp>().Select(ToSnakeCase).ShouldBe(ModifierOps.All.Ordered);
    }

    private static string ToSnakeCase(string name) => System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(name);
}
