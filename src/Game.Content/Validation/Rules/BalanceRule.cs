using Game.Shared.Accounts;
using Game.Shared.Definitions;
using Game.Shared.Formulas;
using Game.Shared.Shop;
using Game.Shared.Vocabulary;

namespace Game.Content.Validation.Rules;

/// <summary>
/// Sanity checks on <c>balance.yaml</c>: ranges are ordered and non-negative, chances stay within 0–1,
/// the primary stat range holds its starting value, AI timings are above 0, the combat loop's death and loot numbers are in range, the base EXP table exists, and a new character starts on a walkable
/// cell of an existing map in an existing job.
/// Formulas are checked by <see cref="FormulaRule"/>.
/// </summary>
public sealed class BalanceRule : IValidationRule
{
    private const string File = "balance.yaml";

    /// <inheritdoc />
    public string Name => "balance";

    /// <inheritdoc />
    public void Validate(ValidationContext context)
    {
        var balance = context.Database.Balance;
        var p = balance.Progression;
        var c = balance.Combat;
        var m = balance.Movement;

        if (!context.Database.ExpTables.Contains(p.BaseExpTableId))
            context.ErrorInFile(File, "progression.base_exp_table_id", ValidationCodes.RefMissing,
                $"balance.yaml refers to unknown exp table '{p.BaseExpTableId}'.");

        if (p.StartingStatPoints < 0)
            Range(context, "progression.starting_stat_points", "must not be negative.");
        if (p.StartingStatValue < 1)
            Range(context, "progression.starting_stat_value", "must be at least 1.");
        if (p.MaxStatValue < p.StartingStatValue)
            Range(context, "progression.max_stat_value", $"must not be below starting_stat_value ({p.StartingStatValue}).");

        if (p.Reset.FreeBelowBaseLevel < 0)
            Range(context, "progression.reset.free_below_base_level", "must not be negative.");

        if (c.MinDamage < 0)
            Range(context, "combat.min_damage", "must not be negative.");
        if (c.MaxDamage < c.MinDamage)
            Range(context, "combat.max_damage", $"must not be below min_damage ({c.MinDamage}).");

        Chances(context, "hit", c.MinHitChance, c.MaxHitChance);
        Chances(context, "crit", c.MinCritChance, c.MaxCritChance);

        // Only a constant can be range-checked here; FormulaRule reports parse errors.
        if (Formula.Parse(c.CritMultiplier).Formula is { } crit && crit.TryGetConstant(out var multiplier) && multiplier < 1)
            Range(context, "combat.crit_multiplier", "must be at least 1, so a critical hit never deals less than a normal one.");

        if (m.MaxPathLength <= 0)
            Range(context, "movement.max_path_length", "must be above 0.");
        if (m.MaxNodesExpanded <= 0)
            Range(context, "movement.max_nodes_expanded", "must be above 0.");

        if (balance.Aoi.BucketSize <= 0)
            Range(context, "aoi.bucket_size", "must be above 0.");
        if (balance.Aoi.ViewRadius <= 0)
            Range(context, "aoi.view_radius", "must be above 0.");
        if (balance.Aoi.MaxVisible <= 0)
            Range(context, "aoi.max_visible", "must be above 0.");
        else if (balance.Aoi.CapHysteresis < 0 || balance.Aoi.CapHysteresis >= balance.Aoi.MaxVisible)
            Range(context, "aoi.cap_hysteresis", $"must be from 0 to below max_visible ({balance.Aoi.MaxVisible}).");
        else
            CapShares(context, balance.Aoi);

        if (c.PlayerAttackRange < 1)
            Range(context, "combat.player_attack_range", "must be at least 1.");
        if (c.PlayerRepathIntervalMs <= 0)
            Range(context, "combat.player_repath_interval_ms", "must be above 0.");

        Ai(context, balance.Ai);
        Death(context, balance.Death);
        if (balance.Regen.OutOfCombatDelayMs < 0)
            Range(context, "regen.out_of_combat_delay_ms", "must not be negative.");
        Loot(context, balance.Loot);
        NewCharacter(context, balance.NewCharacter);
        Inventory(context, balance.Inventory);
        Dialogue(context, balance.Dialogue);
        if (balance.Quests.MaxActive < 1)
            Range(context, "quests.max_active", "must be at least 1.");
        if (balance.Shop.MaxBuyQuantity < 1)
            Range(context, "shop.max_buy_quantity", "must be at least 1.");
        ShopMods(context, balance.Shop);
        if (balance.Events.MaxBonusPercent is < 0 or > Game.Shared.LiveEvents.LiveEventRules.MaxPercent)   // T-1015
            Range(context, "events.max_bonus_percent", $"must be from 0 to {Game.Shared.LiveEvents.LiveEventRules.MaxPercent}.");
        StartItems(context, balance.NewCharacter);
        Characters(context, balance.Characters);
        Autopilot(context, balance);
        Party(context, balance.Party);
        Trade(context, balance.Trade);
        Vending(context, balance.Vending);
        Guild(context, balance);
        Storage(context, balance);
        Worlds(context, balance.Worlds);
        Triggers(context, balance.Triggers);
        Skills(context, balance.Skills);
        Auras(context, balance.Auras);
        Zones(context, balance.Zones);
        Duo(context, balance.Duo);
        foreach (var problem in Game.Shared.DungeonQueue.QueueRules.Problems(balance.Queue)) Range(context, problem.Path, problem.Message);   // T-1021
        foreach (var problem in Game.Shared.World.ChannelRules.Problems(balance.Channels)) Range(context, problem.Path, problem.Message);   // T-1025
        foreach (var problem in Game.Shared.War.WarRules.Problems(balance.War)) Range(context, problem.Path, problem.Message);   // T-1026
    }

    /// <summary>
    /// The duo bond (T-1019): what <see cref="Game.Shared.Duo.DuoRules.Problems"/> reports of the section by itself (the option lists, the numbers, the levels, the
    /// unlocks' levels), that the shared-EXP status exists and can be held without a timer (as an aura's status must), and that the revive's skill exists and is
    /// one aimed at a friendly entity (its effects run on the partner; its range is how near the caster stands).
    /// </summary>
    private static void Duo(ValidationContext context, DuoBalanceDef duo)
    {
        foreach (var problem in Game.Shared.Duo.DuoRules.Problems(duo)) Range(context, problem.Path, problem.Message);
        if (duo.ExpStatus is { } exp)
        {
            if (!context.Database.Statuses.TryGet(exp.StatusId, out var status))
                context.ErrorInFile(File, "duo.exp_status.status_id", ValidationCodes.RefMissing, $"balance.yaml duo.exp_status refers to unknown status '{exp.StatusId}'.");
            else if (Game.Shared.Effects.EffectSupport.CheckHeld(status) is { } why)
                Range(context, "duo.exp_status.status_id", $"{exp.StatusId} cannot be held while the two are near each other: {why}.");
        }
        if (duo.Revive is { } revive)
        {
            if (!context.Database.Skills.TryGet(revive.SkillId, out var skill))
                context.ErrorInFile(File, "duo.revive.skill_id", ValidationCodes.RefMissing, $"balance.yaml duo.revive refers to unknown skill '{revive.SkillId}'.");
            else if (skill.Passive || skill.Target.Ground || skill.Target.Range < 1 || !skill.Target.Friendly)
                Range(context, "duo.revive.skill_id", $"{revive.SkillId} must be an active skill aimed at a friendly entity (target.range at least 1, friendly, not ground): its effects run on the partner.");
        }
    }

    /// <summary>Ground zones (T-1008): each count leaves room for at least one zone, a radius is not negative, and a zone may last at least 1 ms.</summary>
    private static void Zones(ValidationContext context, ZoneBalanceDef z)
    {
        if (z.MaxPerCaster < 1)
            Range(context, "zones.max_per_caster", "must be at least 1.");
        if (z.MaxPerInstance < 1)
            Range(context, "zones.max_per_instance", "must be at least 1.");
        if (z.MaxRadius < 0)
            Range(context, "zones.max_radius", "must not be negative.");
        if (z.MaxDurationMs < 1)
            Range(context, "zones.max_duration_ms", "must be at least 1.");
    }

    /// <summary>Auras (T-1007): the refresh interval is at least one tick, and each cap leaves room for at least one.</summary>
    private static void Auras(ValidationContext context, AuraBalanceDef a)
    {
        if (a.RefreshTicks < 1)
            Range(context, "auras.refresh_ticks", "must be at least 1.");
        if (a.MaxPerBearer < 1)
            Range(context, "auras.max_per_bearer", "must be at least 1.");
        if (a.MaxTargets < 1)
            Range(context, "auras.max_targets", "must be at least 1.");
    }

    /// <summary>Triggers (T-1006): each cap lets at least one trigger fire, and the party range is not negative.</summary>
    private static void Triggers(ValidationContext context, TriggerBalanceDef t)
    {
        if (t.MaxPerOwnerPerTick < 1)
            Range(context, "triggers.max_per_owner_per_tick", "must be at least 1.");
        if (t.MaxPerInstancePerTick < 1)
            Range(context, "triggers.max_per_instance_per_tick", "must be at least 1.");
        else if (t.MaxPerInstancePerTick < t.MaxPerOwnerPerTick)
            Range(context, "triggers.max_per_instance_per_tick", $"must not be below max_per_owner_per_tick ({t.MaxPerOwnerPerTick}).");
        if (t.PartyRange < 0)
            Range(context, "triggers.party_range", "must not be negative.");
    }

    /// <summary>
    /// The bounds of <c>cooldown_mod</c> and <c>sp_cost_mod</c> (T-1006): a lowest value from -100 to 0 (so a cooldown or a cost never goes below
    /// 0) and a highest of 0 or more.
    /// </summary>
    private static void Skills(ValidationContext context, SkillBalanceDef s)
    {
        if (s.CooldownModMin is < -100 or > 0)
            Range(context, "skills.cooldown_mod_min", "must be from -100 to 0: at -100 a cooldown is 0, and it cannot be less.");
        if (s.CooldownModMax < 0)
            Range(context, "skills.cooldown_mod_max", "must not be negative.");
        if (s.SpCostModMin is < -100 or > 0)
            Range(context, "skills.sp_cost_mod_min", "must be from -100 to 0: at -100 a skill is free, and it cannot cost less.");
        if (s.SpCostModMax < 0)
            Range(context, "skills.sp_cost_mod_max", "must not be negative.");
    }

    /// <summary>The world list (T-819): a default name of 1 to 20 characters without control characters, a busy threshold below full, and an offline time a heartbeat fits well inside.</summary>
    private static void Worlds(ValidationContext context, WorldsBalanceDef w)
    {
        if (string.IsNullOrWhiteSpace(w.DefaultName) || w.DefaultName.Trim() != w.DefaultName || w.DefaultName.Length > Game.Shared.Vocabulary.WorldIds.MaxNameLength || w.DefaultName.Any(char.IsControl))
            Range(context, "worlds.default_name", $"must be 1 to {Game.Shared.Vocabulary.WorldIds.MaxNameLength} characters, without control characters or spaces around it.");
        if (w.BusyPercent < 1 || w.BusyPercent > 99) Range(context, "worlds.busy_percent", "must be between 1 and 99.");
        if (w.OfflineAfterMs < 2_000 || w.OfflineAfterMs > 600_000) Range(context, "worlds.offline_after_ms", "must be between 2000 and 600000.");
    }

    /// <summary>Personal storage (T-818): room for one entry at least (and at most 500, a window of ten screens), no negative currency, a fee no dearer than any price.</summary>
    private static void Storage(ValidationContext context, BalanceDef balance)
    {
        var storage = balance.Storage;
        if (storage.MaxEntries < 1 || storage.MaxEntries > 500) Range(context, "storage.max_entries", "must be between 1 and 500.");
        if (storage.MaxCurrency < 0) Range(context, "storage.max_currency", "must not be negative.");
        if (storage.OpenFee < 0 || storage.OpenFee > ShopRules.MaxUnitPrice) Range(context, "storage.open_fee", $"must be between 0 and {ShopRules.MaxUnitPrice}.");
    }

    /// <summary>
    /// Guilds (T-904): name lengths that the database column holds, separators of one character, a cost of a known item, room for two, a default rank list the rules accept (two at least,
    /// names, permission terms), and at least one emblem, none twice (each a key of the theme: the asset-key rule checks that).
    /// </summary>
    private static void Guild(ValidationContext context, BalanceDef balance)
    {
        var g = balance.Guild;
        if (g.NameMinLength < 1 || g.NameMaxLength < g.NameMinLength || g.NameMaxLength > CharacterNameRules.LongestAllowed)
            Range(context, "guild.name_min_length", $"and name_max_length must be between 1 and {CharacterNameRules.LongestAllowed}, the shortest not above the longest.");
        foreach (var s in g.NameSeparators)
            if (s is null || s.Length != 1)
                Range(context, "guild.name_separators", $"'{s}' is not one character.");
        if (g.FoundCost is { } cost)
        {
            if (cost.Currency < 0) Range(context, "guild.found_cost.currency", "must not be negative.");
            if (cost.ItemId is { } item)
            {
                if (!context.Database.Items.TryGet(item, out _))
                    context.ErrorInFile(File, "guild.found_cost.item_id", ValidationCodes.RefMissing, $"balance.yaml guild.found_cost refers to unknown item '{item}'.");
                if (cost.Quantity < 1) Range(context, "guild.found_cost.quantity", "must be at least 1.");
            }
        }
        if (g.MaxMembers < 2) Range(context, "guild.max_members", "must be at least 2.");
        if (g.MaxRanks < 2) Range(context, "guild.max_ranks", "must be at least 2.");
        if (g.RankNameMaxLength < 1 || g.RankNameMaxLength > CharacterNameRules.LongestAllowed)
            Range(context, "guild.rank_name_max_length", $"must be between 1 and {CharacterNameRules.LongestAllowed}.");
        if (g.InviteTimeoutMs <= 0) Range(context, "guild.invite_timeout_ms", "must be above 0.");
        if (g.Storage.MaxEntries < 1 || g.Storage.MaxEntries > 500) Range(context, "guild.storage.max_entries", "must be between 1 and 500.");   // T-905
        if (g.Storage.MaxCurrency < 0) Range(context, "guild.storage.max_currency", "must not be negative.");
        if (g.Storage.LogDays < 1) Range(context, "guild.storage.log_days", "must be at least 1.");
        if (g.Storage.LogShown < 1 || g.Storage.LogShown > 200) Range(context, "guild.storage.log_shown", "must be between 1 and 200.");
        if (g.DefaultRanks.Count < 2 || g.DefaultRanks.Count > g.MaxRanks)
            Range(context, "guild.default_ranks", "needs the leader's rank and at least one more, and at most guild.max_ranks.");
        foreach (var rank in g.DefaultRanks)
        {
            if (string.IsNullOrWhiteSpace(rank.Name) || rank.Name.Length > g.RankNameMaxLength)
                Range(context, "guild.default_ranks", $"rank name '{rank.Name}' must be set and at most guild.rank_name_max_length long.");
            foreach (var p in rank.Permissions)
                if (!GuildPermissions.All.Contains(p))
                    context.ErrorInFile(File, "guild.default_ranks", ValidationCodes.RefMissing, $"balance.yaml guild.default_ranks: '{p}' is not a guild permission ({string.Join(", ", GuildPermissions.All.Ordered)}).");
        }
        if (g.Emblems.Count == 0) Range(context, "guild.emblems", "needs at least one emblem asset key.");
        if (g.Emblems.Distinct(StringComparer.Ordinal).Count() != g.Emblems.Count) Range(context, "guild.emblems", "lists an emblem twice.");
        try
        {
            _ = new CharacterNameRules(balance.Characters);   // the characters' own rules are reported where they are
        }
        catch (ArgumentException)
        {
            return;
        }
        try
        {
            _ = Game.Shared.Guild.GuildRules.NameRules(balance.Characters, g);
        }
        catch (ArgumentException e)
        {
            Range(context, "guild.name_separators", e.Message);
        }
    }

    /// <summary>Two may stand apart and still trade, an ask waits, and a side may offer something (T-903).</summary>
    private static void Trade(ValidationContext context, TradeBalanceDef t)
    {
        if (t.Range < 1)
            Range(context, "trade.range", "must be at least 1.");
        if (t.AskTimeoutMs <= 0)
            Range(context, "trade.ask_timeout_ms", "must be above 0.");
        if (t.MaxEntries < 1)
            Range(context, "trade.max_entries", "must be at least 1.");
    }

    /// <summary>A stall may be opened, lists something at a price within the limits, and its fee, tax, reach and time away are usable (T-1024).</summary>
    private static void Vending(ValidationContext context, VendingBalanceDef v)
    {
        if (v.MinBaseLevel < 1)
            Range(context, "vending.min_base_level", "must be at least 1.");
        if (v.MaxListings < 1)
            Range(context, "vending.max_listings", "must be at least 1.");
        var unitOk = v.MaxUnitPrice is >= 1 and <= VendingBalanceDef.LargestPrice;
        if (!unitOk)
            Range(context, "vending.max_unit_price", $"must be from 1 to {VendingBalanceDef.LargestPrice}.");
        if ((unitOk && v.MaxStallValue < v.MaxUnitPrice) || v.MaxStallValue > VendingBalanceDef.LargestPrice || v.MaxStallValue < 1)
            Range(context, "vending.max_stall_value", $"must be from max_unit_price ({v.MaxUnitPrice}) to {VendingBalanceDef.LargestPrice}.");
        if (v.OpenFee < 0)
            Range(context, "vending.open_fee", "must not be negative.");
        if (v.TaxPercent is < 0 or > 100)
            Range(context, "vending.tax_percent", "must be from 0 to 100.");
        if (v.Range < 1)
            Range(context, "vending.range", "must be at least 1.");
        if (v.OfflineLimitSeconds <= 0)
            Range(context, "vending.offline_limit_seconds", "must be above 0.");
    }

    /// <summary>A party has room for two, an invite waits, and the ranges and the level gap are not negative (T-902).</summary>
    private static void Party(ValidationContext context, PartyBalanceDef p)
    {
        if (p.MaxMembers < 2)
            Range(context, "party.max_members", "must be at least 2.");
        if (p.InviteTimeoutMs <= 0)
            Range(context, "party.invite_timeout_ms", "must be above 0.");
        if (p.ExpRange < 0)
            Range(context, "party.exp_range", "must not be negative.");
        if (p.KillCreditRange < 0)
            Range(context, "party.kill_credit_range", "must not be negative.");
        if (p.ExpLevelGap < 0)
            Range(context, "party.exp_level_gap", "must not be negative.");
    }

    /// <summary>The autopilot's limits and timings are usable, and one walk of a journey fits a path search (T-604).</summary>
    private static void Autopilot(ValidationContext context, BalanceDef balance)
    {
        var a = balance.Autopilot;
        if (a.MaxQuests < 1)
            Range(context, "autopilot.max_quests", "must be at least 1.");
        if (a.MaxSkills < 0)
            Range(context, "autopilot.max_skills", "must not be negative.");
        if (a.DailyLimitMinutes < 0 || a.DailyLimitMinutes > 24 * 60)
            Range(context, "autopilot.daily_limit_minutes", "must be from 0 (no limit) to 1440.");
        if (a.NoProgressMs <= 0)
            Range(context, "autopilot.no_progress_ms", "must be above 0.");
        if (a.DecideIntervalMs <= 0)
            Range(context, "autopilot.decide_interval_ms", "must be above 0.");
        if (a.SearchesPerTick < 1)
            Range(context, "autopilot.searches_per_tick", "must be at least 1.");
        if (a.LegCells < 1 || (balance.Movement.MaxPathLength > 0 && a.LegCells > balance.Movement.MaxPathLength))
            Range(context, "autopilot.leg_cells", $"must be from 1 to movement.max_path_length ({balance.Movement.MaxPathLength}).");
        var sight = Math.Max(0, balance.Aoi.ViewRadius) * Math.Max(0, balance.Aoi.BucketSize);
        if (a.GatherRange < 0 || (sight > 0 && a.GatherRange > sight))
            Range(context, "autopilot.gather_range", $"must be from 0 to what every player is sure to see (aoi.view_radius x aoi.bucket_size, {sight}).");
        if (a.SupportBelowPercent < 0 || a.SupportBelowPercent > 100)
            Range(context, "autopilot.support_below_percent", "must be from 0 to 100.");
        if (a.RetaliateMs < 0)
            Range(context, "autopilot.retaliate_ms", "must not be negative.");
        if (a.AvoidMs < 0)
            Range(context, "autopilot.avoid_ms", "must not be negative.");

        // T-811: auto-battle's area is seen whole from anywhere in it.
        var b = balance.AutoBattle;
        if (b.RadiusCells < 1 || (sight > 0 && b.RadiusCells * 2 > sight))
            Range(context, "auto_battle.radius_cells", $"must be from 1 to half of what every player is sure to see (aoi.view_radius x aoi.bucket_size, {sight}).");
        if (b.RetaliateExtraCells < 0 || b.RetaliateExtraCells > Math.Max(0, b.RadiusCells))
            Range(context, "auto_battle.retaliate_extra_cells", "must be from 0 to radius_cells.");
        if (b.MaxLevelsAbove < 0)
            Range(context, "auto_battle.max_levels_above", "must not be negative.");
        if (b.StopBelowHpPercent < 0 || b.StopBelowHpPercent > 100)
            Range(context, "auto_battle.stop_below_hp_percent", "must be from 0 to 100.");
        if (b.IdleStopMs < 0)
            Range(context, "auto_battle.idle_stop_ms", "must not be negative.");
        // T-817: partners share EXP and see each other.
        var partyRange = Math.Min(Math.Max(0, balance.Party.ExpRange), sight > 0 ? sight : int.MaxValue);
        if (b.PartyRangeCells < 1 || b.PartyRangeCells > partyRange)
            Range(context, "auto_battle.party_range_cells", $"must be from 1 to party.exp_range and what every player is sure to see ({partyRange}).");

        // T-1097: support mode keeps its leader in sight.
        var s = balance.Support;
        if (s.FollowDistanceCells < 1 || (sight > 0 && s.FollowDistanceCells > sight))
            Range(context, "support.follow_distance_cells", $"must be from 1 to what every player is sure to see (aoi.view_radius x aoi.bucket_size, {sight}).");
        if (s.DecideIntervalMs <= 0)
            Range(context, "support.decide_interval_ms", "must be above 0.");
        if (s.HealBelowMinPercent < 1 || s.HealBelowMinPercent > 100)
            Range(context, "support.heal_below_min_percent", "must be from 1 to 100.");
        if (s.HealBelowMaxPercent < s.HealBelowMinPercent || s.HealBelowMaxPercent > 100)
            Range(context, "support.heal_below_max_percent", "must be from heal_below_min_percent to 100.");
        if (s.HealBelowPercent < s.HealBelowMinPercent || s.HealBelowPercent > s.HealBelowMaxPercent)
            Range(context, "support.heal_below_percent", "must be from heal_below_min_percent to heal_below_max_percent.");
        if (s.BuffRefreshMs < 0)
            Range(context, "support.buff_refresh_ms", "must not be negative.");
        if (s.StopBelowHpPercent < 0 || s.StopBelowHpPercent > 100)
            Range(context, "support.stop_below_hp_percent", "must be from 0 to 100.");
        if (s.ShareWindowMs <= 0)
            Range(context, "support.share_window_ms", "must be above 0.");
        if (s.DailyLimitMinutes < 0 || s.DailyLimitMinutes > 24 * 60)
            Range(context, "support.daily_limit_minutes", "must be from 0 (no cap of its own) to 1440.");
    }

    /// <summary>There is a slot, the name lengths are ordered and fit the database column, and every letter and separator entry can be read.</summary>
    private static void Characters(ValidationContext context, CharactersBalanceDef c)
    {
        if (c.MaxSlots < 1)
            Range(context, "characters.max_slots", "must be at least 1.");
        if (c.NameMinLength < 1)
            Range(context, "characters.name_min_length", "must be at least 1.");
        if (c.NameMaxLength < c.NameMinLength || c.NameMaxLength > CharacterNameRules.LongestAllowed)
            Range(context, "characters.name_max_length", $"must be from name_min_length ({c.NameMinLength}) to {CharacterNameRules.LongestAllowed}.");
        if (c.NameLetters.Count == 0)
            Range(context, "characters.name_letters", "must list at least one letter or range.");
        foreach (var entry in c.NameLetters)
            if (!CharacterNameRules.TryParseRange(entry, out _))
                Range(context, "characters.name_letters", $"'{entry}' is not a single character or a range like 'a-z'.");
        foreach (var entry in c.NameSeparators)
            if (entry.Length != 1 || char.IsControl(entry[0]) || char.IsSurrogate(entry[0]))
                Range(context, "characters.name_separators", $"'{entry}' is not a single character.");
    }

    /// <summary>The talking range is at least 1.</summary>
    private static void Dialogue(ValidationContext context, DialogueBalanceDef d)
    {
        if (d.TalkRange < 1)
            Range(context, "dialogue.talk_range", "must be at least 1.");
    }

    /// <summary>The inventory numbers are usable, and the two-handed list names weapon types.</summary>
    private static void Inventory(ValidationContext context, InventoryBalanceDef i)
    {
        if (i.MaxEntries < 1)
            Range(context, "inventory.max_entries", "must be at least 1.");
        if (i.BurdenedPercent < 1 || i.BurdenedPercent > 100)
            Range(context, "inventory.burdened_percent", "must be from 1 to 100.");
        else if (i.OverweightPercent < i.BurdenedPercent || i.OverweightPercent > 100)
            Range(context, "inventory.overweight_percent", $"must be from burdened_percent ({i.BurdenedPercent}) to 100.");
        if (i.PickupRange < 0)
            Range(context, "inventory.pickup_range", "must not be negative.");
        if (i.DroppedLifetimeMs <= 0)
            Range(context, "inventory.dropped_lifetime_ms", "must be above 0.");
        // T-1009: the bounds of item_cooldown_mod, as those of cooldown_mod.
        if (i.ItemCooldownModMin is < -100 or > 0)
            Range(context, "inventory.item_cooldown_mod_min", "must be from -100 to 0: at -100 a consumable has no cooldown, and it cannot have less.");
        if (i.ItemCooldownModMax < 0)
            Range(context, "inventory.item_cooldown_mod_max", "must not be negative.");
        foreach (var type in i.TwoHandedWeaponTypes)
            if (!WeaponTypes.All.Contains(type))
                context.ErrorInFile(File, "inventory.two_handed_weapon_types", ValidationCodes.VocabUnknown,
                    $"balance.yaml inventory.two_handed_weapon_types '{type}' is not a weapon type ({string.Join(", ", WeaponTypes.All.Ordered)}).");
    }

    /// <summary>
    /// The bounds of <c>shop_buy_mod</c> and <c>shop_sell_mod</c> (T-1009): a lowest value from <see cref="Game.Shared.Shop.ShopRules.MinModPercent"/> to 0 (a price never
    /// reaches 0) and a highest from 0 to <see cref="Game.Shared.Shop.ShopRules.MaxModPercent"/>. Whether the bounds let anyone buy below a sell price is the shop rule's check.
    /// </summary>
    private static void ShopMods(ValidationContext context, ShopBalanceDef s)
    {
        const int Low = Game.Shared.Shop.ShopRules.MinModPercent;
        const int High = Game.Shared.Shop.ShopRules.MaxModPercent;
        if (s.BuyModMin is < Low or > 0)
            Range(context, "shop.buy_mod_min", $"must be from {Low} to 0: a discount never makes a price 0.");
        if (s.BuyModMax is < 0 or > High)
            Range(context, "shop.buy_mod_max", $"must be from 0 to {High}.");
        if (s.SellModMin is < Low or > 0)
            Range(context, "shop.sell_mod_min", $"must be from {Low} to 0.");
        if (s.SellModMax is < 0 or > High)
            Range(context, "shop.sell_mod_max", $"must be from 0 to {High}.");
    }

    /// <summary>Every start item exists, has a quantity of at least 1, and only equipment is worn.</summary>
    private static void StartItems(ValidationContext context, NewCharacterBalanceDef n)
    {
        var db = context.Database;
        foreach (var start in n.StartItems)
        {
            if (!db.Items.TryGet(start.ItemId, out var item))
            {
                context.ErrorInFile(File, "new_character.start_items", ValidationCodes.RefMissing,
                    $"balance.yaml new_character.start_items refers to unknown item '{start.ItemId}'.");
                continue;
            }
            if (start.Quantity < 1)
                Range(context, "new_character.start_items", $"quantity of '{start.ItemId}' must be at least 1.");
            if (start.Equipped && item.Kind != ItemKind.Equip)
                Range(context, "new_character.start_items", $"'{start.ItemId}' is not equipment, so it cannot start equipped.");
        }
    }

    /// <summary>The crowd cap's shares (only with a valid cap): none negative, and they fit the cap with room for the observer itself.</summary>
    private static void CapShares(ValidationContext context, AoiBalanceDef a)
    {
        if (a.CapReservedMonsters < 0)
            Range(context, "aoi.cap_reserved_monsters", "must not be negative.");
        if (a.CapReservedNpcs < 0)
            Range(context, "aoi.cap_reserved_npcs", "must not be negative.");
        if (a.CapReservedItems < 0)
            Range(context, "aoi.cap_reserved_items", "must not be negative.");
        if (a.CapReservedMargin < 0)
            Range(context, "aoi.cap_reserved_margin", "must not be negative.");
        if (a.CapPinnedChasers < 0)
            Range(context, "aoi.cap_pinned_chasers", "must not be negative.");

        var cutoff = a.MaxVisible - a.CapHysteresis;
        if (a.CapReservedMonsters + a.CapReservedNpcs + a.CapReservedItems > cutoff - 1)
            Range(context, "aoi.cap_reserved_monsters", $"the three cap_reserved_* shares together must leave the observer's own slot below the cutoff: at most {cutoff - 1}.");
        if (a.CapPinnedChasers + a.CapReservedMargin > a.MaxVisible - 1)
            Range(context, "aoi.cap_pinned_chasers", $"with cap_reserved_margin, must stay below max_visible: at most {a.MaxVisible - 1}.");
    }

    /// <summary>The start map and job exist, the start cell is walkable on the map's grid, and the facing is a direction.</summary>
    private static void NewCharacter(ValidationContext context, NewCharacterBalanceDef n)
    {
        var db = context.Database;
        if (!db.Jobs.Contains(n.StartJobId))
            context.ErrorInFile(File, "new_character.start_job_id", ValidationCodes.RefMissing,
                $"balance.yaml new_character refers to unknown job '{n.StartJobId}'.");
        else if (!string.IsNullOrEmpty(db.Jobs.Get(n.StartJobId).ParentJobId))
            context.ErrorInFile(File, "new_character.start_job_id", ValidationCodes.BalanceRange,
                $"balance.yaml new_character.start_job_id '{n.StartJobId}' has a parent job; a new character starts as a root job.");
        if (!Directions.All.Contains(n.StartFacing))
            context.ErrorInFile(File, "new_character.start_facing", ValidationCodes.VocabUnknown,
                $"balance.yaml new_character.start_facing '{n.StartFacing}' is not a direction ({string.Join(", ", Directions.All.Ordered)}).");
        if (!db.Maps.Contains(n.StartMapId))
        {
            context.ErrorInFile(File, "new_character.start_map_id", ValidationCodes.RefMissing,
                $"balance.yaml new_character refers to unknown map '{n.StartMapId}'.");
            return;
        }
        if (!db.Grids.TryGetValue(n.StartMapId, out var grid)) return; // the loader reports a map without a grid
        if (!grid.InBounds(n.StartX, n.StartY))
            context.ErrorInFile(File, "new_character.start_x", ValidationCodes.GridCellBlocked,
                $"balance.yaml new_character start cell ({n.StartX}, {n.StartY}) is outside the {grid.Width}x{grid.Height} grid of {grid.MapId}.");
        else if (!grid.IsWalkable(n.StartX, n.StartY))
            context.ErrorInFile(File, "new_character.start_x", ValidationCodes.GridCellBlocked,
                $"balance.yaml new_character start cell ({n.StartX}, {n.StartY}) is not walkable on {grid.MapId}.");
    }

    /// <summary>Every AI timing and distance is above 0, and the wander pause range is ordered.</summary>
    private static void Ai(ValidationContext context, AiBalanceDef a)
    {
        if (a.ThinkIntervalMs <= 0)
            Range(context, "ai.think_interval_ms", "must be above 0.");
        if (a.WanderPauseMinMs <= 0)
            Range(context, "ai.wander_pause_min_ms", "must be above 0.");
        if (a.WanderPauseMaxMs <= 0)
            Range(context, "ai.wander_pause_max_ms", "must be above 0.");
        else if (a.WanderPauseMaxMs < a.WanderPauseMinMs)
            Range(context, "ai.wander_pause_max_ms", $"must not be below wander_pause_min_ms ({a.WanderPauseMinMs}).");
        if (a.WanderRadius <= 0)
            Range(context, "ai.wander_radius", "must be above 0.");
        if (a.RepathIntervalMs <= 0)
            Range(context, "ai.repath_interval_ms", "must be above 0.");
        if (a.ReturnTimeoutMs <= 0)
            Range(context, "ai.return_timeout_ms", "must be above 0.");
    }

    /// <summary>The respawn HP share is 1–100 percent, the EXP penalty 0–100 percent and the corpse time not negative.</summary>
    private static void Death(ValidationContext context, DeathBalanceDef d)
    {
        if (d.RespawnHpPercent < 1 || d.RespawnHpPercent > 100)
            Range(context, "death.respawn_hp_percent", "must be between 1 and 100.");
        if (d.ExpPenaltyPercent < 0 || d.ExpPenaltyPercent > 100)
            Range(context, "death.exp_penalty_percent", "must be between 0 and 100.");
        if (d.CorpseMs < 0)
            Range(context, "death.corpse_ms", "must not be negative.");
    }

    /// <summary>Loot priority is not negative, ground items live above 0 ms, and the spread radius is not negative.</summary>
    private static void Loot(ValidationContext context, LootBalanceDef l)
    {
        if (l.PriorityMs < 0)
            Range(context, "loot.priority_ms", "must not be negative.");
        if (l.LifetimeMs <= 0)
            Range(context, "loot.lifetime_ms", "must be above 0.");
        if (l.SpreadRadius < 0)
            Range(context, "loot.spread_radius", "must not be negative.");
    }

    private static void Chances(ValidationContext context, string kind, double min, double max)
    {
        if (!(min >= 0 && min <= 1))
            Range(context, $"combat.min_{kind}_chance", "must be between 0 and 1.");
        if (!(max >= 0 && max <= 1))
            Range(context, $"combat.max_{kind}_chance", "must be between 0 and 1.");
        else if (max < min)
            Range(context, $"combat.max_{kind}_chance", $"must not be below min_{kind}_chance ({min}).");
    }

    private static void Range(ValidationContext context, string path, string message) =>
        context.ErrorInFile(File, path, ValidationCodes.BalanceRange, $"balance.yaml {path} {message}");
}
