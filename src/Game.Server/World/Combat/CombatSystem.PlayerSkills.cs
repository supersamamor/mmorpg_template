using Game.Server.World.Effects;
using Game.Shared.Effects;
using Game.Shared.Formulas;
using Game.Shared.Progression;
using Game.Shared.Protocol;
using Game.Shared.Skills;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Combat;

// Player skills (T-502): learning, job change, passives, and casting with cast time, SP and cooldowns. A cast reuses the auto-attack's chase machinery
// (walking into range, the movement events that cancel it) and ends in a SkillRequested, which the effect runner's host (CombatSystem.Effects) resolves.
public sealed partial class CombatSystem
{
    private static readonly int CastTimeModStat = StatIndex.IndexOf(DerivedStats.CastTimeMod);
    private static readonly int SkillLevelSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.SkillLevel);
    private readonly FormulaContext _skillFormula = new(FormulaSymbols.Default);
    private readonly List<string> _cooldownIds = new();   // scratch for reduce_cooldown on every skill (T-1006)

    /// <summary>The player's skill cooldown left, in milliseconds (0 when ready or not a player).</summary>
    public long CooldownLeftMs(EntityId player, string skillId) =>
        _combatants.TryGetValue(player.Value, out var c) && c.Entity.Cooldowns is { } cd ? cd.LeftMs(skillId) : 0;

    /// <summary>True while the player is walking toward a cast or casting.</summary>
    public bool IsCasting(EntityId player) => _chaseById.TryGetValue(player.Value, out var chase) && chase.Cast is not null;

    // ---- learning, job change, passives ---------------------------------------------------------------------------------------------

    private void Learn(TickContext context, Entity player, string skillId)
    {
        if (player.Kind != EntityKind.Player || !_progressions.TryGet(player.Id, out var state)) return;
        var result = _progression.LearnSkill(state, skillId);
        if (!result.Success)
        {
            context.Publish(new SkillLearnRefused(player.Id, skillId, SkillRules.ReasonFor(result.Error)));
            return;
        }
        foreach (var change in result.Events) context.Publish(new PlayerProgressed(player.Id, change));
        ApplyPassive(player, state, skillId);
    }

    /// <summary>
    /// Changes the job when its requirements are met. What carries over: base level and EXP, stat points and stats, unspent skill points and every
    /// learned skill (parent jobs' skills stay usable). What resets: job level to 1 and job EXP to 0 (<see cref="ProgressionRules.ChangeJob"/>). The job's
    /// stat bonuses are swapped (the old <c>job:&lt;id&gt;</c> modifiers go, the new job's come at job level 1), and the player's <see cref="Entity.DefinitionId"/>
    /// becomes the new job, which is what usable weapon types and the character's look follow.
    /// </summary>
    private void ChangeJobOf(TickContext context, Entity player, string jobId)
    {
        if (player.Kind != EntityKind.Player || !_progressions.TryGet(player.Id, out var state)) return;
        var from = state.JobId;
        var events = _progression.ChangeJob(state, jobId, out var check);
        if (!check.Allowed)
        {
            context.Publish(new JobChangeRefused(player.Id, jobId, SkillRules.ReasonFor(check)));
            return;
        }
        if (player.Stats is { } sheet) sheet.Modifiers.RemoveBySource("job:" + from);
        player.DefinitionId = state.JobId;
        Restat(player, state, jobLevelChanged: true);
        foreach (var change in events) context.Publish(new PlayerProgressed(player.Id, change));
    }

    // ---- stats and resets (T-503) -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// A <c>raise_stat</c>: <see cref="ProgressionRules.RaiseStat"/> on the player's progression, then the new base value on its sheet (the derived stats
    /// follow in the same tick; HP and SP pools are re-synced). A dead player is refused; every refusal is a <see cref="StatReasons"/> term.
    /// </summary>
    private void RaiseStatOf(TickContext context, Entity player, string statId, int amount)
    {
        if (player.Kind != EntityKind.Player || !_progressions.TryGet(player.Id, out var state)) return;
        string? reason = null;
        if (player.Dead) reason = StatReasons.Dead;
        else if (amount > StatReasons.MaxAmount) reason = StatReasons.InvalidAmount;
        SpendResult? result = null;
        if (reason is null)
        {
            result = _progression.RaiseStat(state, statId, amount);
            if (!result.Success) reason = StatReasonFor(result.Error);
        }
        if (reason is not null)
        {
            context.Publish(new StatRaiseRefused(player.Id, statId, reason));
            return;
        }
        ApplyStats(player, state);
        context.Publish(new StatRaised(player.Id, statId, result!.NewValue, result.PointsSpent));
    }

    private static string StatReasonFor(SpendError error) => error switch
    {
        SpendError.UnknownStat => StatReasons.UnknownStat,
        SpendError.AtMaxStatValue => StatReasons.AtMaxValue,
        SpendError.NotEnoughPoints => StatReasons.NotEnoughPoints,
        _ => StatReasons.InvalidAmount,
    };

    /// <summary>Writes the progression's primary stats to the sheet's base values and re-syncs the HP and SP pools to the new maximums.</summary>
    private static void ApplyStats(Entity player, ProgressionState state)
    {
        if (player.Stats is not { } sheet) return;
        foreach (var stat in PrimaryStats.All.Ordered)
            if (state.Stats.TryGetValue(stat, out var value)) sheet.Base[stat] = value;
        player.Vitals?.Sync(sheet);
    }

    /// <summary><c>reset_stats</c> on a player: allocated stats back to the start value, the points refunded, the sheet updated.</summary>
    private void ResetStatsOf(TickContext context, Entity player)
    {
        if (player.Kind != EntityKind.Player || !_progressions.TryGet(player.Id, out var state)) return;
        var result = _progression.ResetStats(state);
        if (!result.Changed) return;
        ApplyStats(player, state);
        context.Publish(new StatsReset(player.Id, result.Refunded));
    }

    /// <summary>
    /// <c>reset_skills</c> on a player: every skill to 0 with the points refunded, passives off its sheet, a running cast cancelled. Cooldowns stay
    /// (they are timed on the clock, not on the skill), so a reset cannot be used to cast again at once.
    /// </summary>
    private void ResetSkillsOf(TickContext context, Entity player)
    {
        if (player.Kind != EntityKind.Player || !_progressions.TryGet(player.Id, out var state)) return;
        var learned = state.Skills.Keys.ToArray();
        var result = _progression.ResetSkills(state);
        if (!result.Changed) return;
        if (player.Stats is { } sheet)
        {
            foreach (var id in learned) sheet.Modifiers.RemoveBySource(SkillRules.PassiveSource(id));
            player.Vitals?.Sync(sheet);
        }
        if (_chaseById.TryGetValue(player.Id.Value, out var chase) && chase.Cast is not null) End(context, chase, AttackReasons.Cancelled);
        context.Publish(new SkillsReset(player.Id, result.Refunded));
    }

    private void ApplyPassive(Entity player, ProgressionState state, string skillId)
    {
        if (player.Stats is not { } sheet || !_content.Progression.TryGetSkill(skillId, out var skill) || skill is null || !SkillRules.HasPassiveModifiers(skill)) return;
        SkillRules.ApplyPassive(sheet, skill, state.SkillLevel(skillId), _skillFormula);
        player.Vitals?.Sync(sheet);
    }

    /// <summary>A player entering the map: its passives are on its sheet (idempotent), and its cooldowns count from this map's clock.</summary>
    private void SetUpPlayerSkills(Entity player)
    {
        if (player.Kind != EntityKind.Player) return;
        player.Cooldowns ??= new SkillCooldowns();
        player.Cooldowns.Resume(_nowMs);
        if (player.Stats is { } sheet && _progressions.TryGet(player.Id, out var state))
        {
            SkillRules.ApplyPassives(sheet, state.Skills, _content.Progression, _skillFormula);
            player.Vitals?.Sync(sheet);
        }
    }

    // ---- casting --------------------------------------------------------------------------------------------------------------------

    private void StartSkill(TickContext context, Entity player, UseSkill use)
    {
        var reason = CheckUse(player, use, out var skill, out var level, out var target);
        if (reason is not null)
        {
            context.Publish(new SkillRefused(player.Id, use.SkillId, use.Target, reason));
            return;
        }
        if (_chaseById.TryGetValue(player.Id.Value, out var old)) End(context, old, AttackReasons.Cancelled);   // a new order cancels the old one
        var def = skill!.Def.Target;
        var self = !def.Ground && def.Range <= 0;
        var chase = _chasePool.Count > 0 ? _chasePool.Pop() : new Chase();
        chase.Reset(player);
        chase.Cast = new PlayerCast(skill, level, def.Ground || self ? null : target, def.Ground ? use.Cell : null, self);
        chase.NextRepathMs = _nowMs;
        _chaseById.Add(player.Id.Value, chase);
        var index = _chases.BinarySearch(chase, ChaseOrder.Instance);
        _chases.Insert(index < 0 ? ~index : index, chase);
    }

    /// <summary>The checks of a <c>use_skill</c> on the tick it arrives (everything but range and sight, which the walk takes care of).</summary>
    private string? CheckUse(Entity player, UseSkill use, out CompiledSkill? skill, out int level, out EntityId? target)
    {
        skill = null;
        level = 0;
        target = null;
        if (player.Kind != EntityKind.Player || player.Dead || !_combatants.ContainsKey(player.Id.Value)) return SkillReasons.CasterDead;
        if (!_content.Effects.TryGetSkill(use.SkillId, out var compiled)) return SkillReasons.UnknownSkill;
        skill = compiled;
        var learned = _progressions.TryGet(player.Id, out var state) ? state.SkillLevel(use.SkillId) : 0;
        if (learned < 1) return SkillReasons.NotLearned;
        if (compiled.Def.Passive) return SkillReasons.PassiveSkill;
        level = use.Level <= 0 ? learned : use.Level;
        if (level > learned) return SkillReasons.LevelTooHigh;
        if (player.CannotUseSkills) return SkillReasons.CannotUseSkills;
        var reason = CheckResources(player, compiled, level);
        if (reason is not null) return reason;

        var aim = compiled.Def.Target;
        if (!aim.Friendly && InSafeZone(player.Cell)) return SkillReasons.SafeZone;   // a hostile skill, like an attack, is not cast from a safe zone
        if (aim.Ground)
        {
            if (use.Cell is not { } cell || !_instance!.Grid.InBounds(cell.X, cell.Y)) return SkillReasons.InvalidTarget;
        }
        else if (aim.Range > 0)
        {
            target = use.Target ?? (aim.Friendly ? player.Id : null);
            if (target is not { } id) return SkillReasons.InvalidTarget;
            if (!_combatants.TryGetValue(id.Value, out var t)) return SkillReasons.TargetGone;
            if (t.Entity.Dead) return SkillReasons.TargetDead;
            if ((t.Entity.Side == player.Side) != aim.Friendly) return SkillReasons.InvalidTarget;   // T-1026: by side
        }
        return null;
    }

    /// <summary>Weapon, cooldown, SP and currency (T-1009): the checks that can change between the order and the end of the cast.</summary>
    private string? CheckResources(Entity player, CompiledSkill skill, int level)
    {
        if (!SkillRules.WeaponAllowed(skill.Def, player.Weapon?.WeaponType ?? WeaponTypes.Unarmed)) return SkillReasons.WrongWeapon;
        if (player.Cooldowns is { } cooldowns && !cooldowns.IsReady(skill.Id)) return SkillReasons.OnCooldown;
        if (SpCostOf(player, skill, level) > (player.Vitals?.Sp ?? 0)) return SkillReasons.NotEnoughSp;
        if (CurrencyCostOf(player, skill, level) > player.Currency) return SkillReasons.CannotAfford;
        return null;
    }

    /// <summary>What the skill costs this player in currency (T-1009); 0 for a skill without a <c>currency_cost</c>, for which nothing is evaluated.</summary>
    private long CurrencyCostOf(Entity player, CompiledSkill skill, int level) =>
        skill.HasCurrencyCost && player.Stats is { } stats ? SkillRules.CurrencyCost(stats, skill.CurrencyCost, level, _skillFormula) : 0;

    private int SpCostOf(Entity player, CompiledSkill skill, int level) =>
        player.Stats is { } stats ? SkillRules.SpCost(stats, skill.SpCost, level, _skillFormula, _content.Balance.Skills) : 0;   // the caster's sp_cost_mod included

    /// <summary>One player's cast for one tick: walk into range and sight, stand and cast, then pay and request. False when it ended.</summary>
    private bool PursueCast(TickContext context, Chase chase)
    {
        var player = chase.Player;
        var cast = chase.Cast!;
        if (player.Dead) return AbortCast(context, chase, SkillReasons.CasterDead, CastResults.Interrupted);
        if (chase.InterruptedBy is { } interrupter)
        {
            // An interrupt effect (T-1003): the cast bar closes, nothing was paid and no cooldown started.
            var interrupted = cast.Skill.Id;
            AbortCast(context, chase, null, CastResults.Interrupted);
            context.Publish(new SkillInterrupted(interrupter, player.Id, interrupted));
            return false;
        }
        if (chase.EndReason is { } ended)
            return ended == AttackReasons.Cancelled
                ? AbortCast(context, chase, null, CastResults.Cancelled)
                : AbortCast(context, chase, SkillReasons.OutOfRange, CastResults.Interrupted);
        if (player.CannotUseSkills) return AbortCast(context, chase, SkillReasons.CannotUseSkills, CastResults.Interrupted);
        if (!_combatants.TryGetValue(player.Id.Value, out var self)) return AbortCast(context, chase, SkillReasons.CasterDead, CastResults.Interrupted);

        GridCell to;
        var bodies = 0;   // T-1043: the target's hit radius, so the walk toward it ends at its edge
        if (cast.Cell is { } ground)
        {
            to = ground;
        }
        else if (cast.Target is { } targetId)
        {
            if (!_combatants.TryGetValue(targetId.Value, out var target)) return AbortCast(context, chase, SkillReasons.TargetGone, CastResults.Interrupted);
            if (target.Entity.Dead) return AbortCast(context, chase, SkillReasons.TargetDead, CastResults.Interrupted);
            to = target.Entity.Cell;
            bodies = player.HitRadius + target.Entity.HitRadius;
        }
        else
        {
            to = player.Cell;
        }

        if (cast.EndsAtMs >= 0)
        {
            player.Facing = GridDirection.Facing(player.Cell, to) ?? player.Facing;
            return _nowMs < cast.EndsAtMs || FinishCast(context, chase, self);
        }

        var aim = cast.Skill.Def.Target;
        var range = cast.Self ? 0 : SkillRules.Range(aim, player.Stats);   // the caster's skill_range included
        if (cast.Self || (GridDistance.Chebyshev(player.Cell, to) - bodies <= range && InSight(player.Cell, to, range)))
        {
            if (chase.Goal is not null && (chase.Walking || chase.MovePending(_tick))) Stop(context, chase);
            player.Facing = GridDirection.Facing(player.Cell, to) ?? player.Facing;
            return BeginCast(context, chase, self);
        }

        if (_nowMs < chase.NextRepathMs || player.CannotMove) return true;
        var walkingThere = chase.Goal is { } goal && Same(goal, to) && (chase.Walking || chase.MovePending(_tick));
        if (walkingThere) return true;
        Move(context, chase, to);
        chase.NextRepathMs = _nowMs + _content.Balance.Combat.PlayerRepathIntervalMs;
        return true;
    }

    /// <summary>In range: the cast time starts (the caster stands still); a skill with none is paid and requested at once.</summary>
    private bool BeginCast(TickContext context, Chase chase, Combatant self)
    {
        var player = chase.Player;
        var cast = chase.Cast!;
        var reason = CheckResources(player, cast.Skill, cast.Level);   // the walk took time: the SP or the cooldown may have changed
        if (reason is not null) return AbortCast(context, chase, reason, CastResults.Interrupted);
        _skillFormula.Clear();
        player.Stats!.WriteTo(_skillFormula);
        _skillFormula[SkillLevelSlot] = cast.Level;
        cast.CastMs = (int)Math.Clamp(Math.Floor(cast.Skill.CastTimeMs.Evaluate(_skillFormula) * player.Stats.Get(CastTimeModStat) + 1e-9), 0, int.MaxValue);
        cast.EndsAtMs = _nowMs + cast.CastMs;
        if (cast.CastMs <= 0) return FinishCast(context, chase, self);
        context.Publish(new SkillCastStarted(player.Id, cast.Skill.Id, cast.Level, cast.Target, cast.Cell, cast.CastMs));
        return true;
    }

    /// <summary>
    /// The cast time is up: pay the SP, start the cooldown, and ask for the skill to be resolved (re-checked on the next tick). A <c>currency_cost</c> (T-1009)
    /// is not combat's to take: the inventory is asked (<c>SkillCostRequested</c>) and answers before the skill resolves.
    /// </summary>
    private bool FinishCast(TickContext context, Chase chase, Combatant self)
    {
        var player = chase.Player;
        var cast = chase.Cast!;
        var reason = CheckResources(player, cast.Skill, cast.Level);
        if (reason is not null) return AbortCast(context, chase, reason, CastResults.Interrupted);
        var vitals = player.Vitals!;
        var spCost = SpCostOf(player, cast.Skill, cast.Level);
        var currencyCost = CurrencyCostOf(player, cast.Skill, cast.Level);
        vitals.Sp -= spCost;
        var cooldownMs = SkillRules.Cooldown(player.Stats!, cast.Skill.CooldownMs, cast.Level, _skillFormula, _content.Balance.Skills);   // the caster's cooldown_mod included
        player.Cooldowns ??= new SkillCooldowns();
        player.Cooldowns.Start(cast.Skill.Id, cooldownMs);
        if (cast.CastMs > 0) context.Publish(new SkillCastEnded(player.Id, cast.Skill.Id, CastResults.Done));
        if (cooldownMs > 0) context.Publish(new SkillCooldownStarted(player.Id, cast.Skill.Id, (int)Math.Min(cooldownMs, int.MaxValue)));
        if (currencyCost > 0) context.Publish(new SkillCostRequested(player.Id, cast.Skill.Id, currencyCost));
        context.Publish(new SkillRequested(player.Id, cast.Skill.Id, cast.Level, cast.Target, cast.Cell, _nowMs, spCost, currencyCost));
        Drop(chase);
        return false;
    }

    /// <summary>
    /// Ends a cast that did not finish: the cast bar closes (when one was shown) and, with a <paramref name="refusal"/>, the player is told why. Always false.
    /// </summary>
    private bool AbortCast(TickContext context, Chase chase, string? refusal, string result)
    {
        var cast = chase.Cast!;
        if (cast.CastMs > 0 && cast.EndsAtMs >= 0) context.Publish(new SkillCastEnded(chase.Player.Id, cast.Skill.Id, result));
        if (refusal is not null) context.Publish(new SkillRefused(chase.Player.Id, cast.Skill.Id, cast.Target, refusal));
        Drop(chase);
        return false;
    }

    private sealed class PlayerCast(CompiledSkill skill, int level, EntityId? target, GridCell? cell, bool self)
    {
        public readonly CompiledSkill Skill = skill;
        public readonly int Level = level;
        public readonly EntityId? Target = target;
        public readonly GridCell? Cell = cell;
        public readonly bool Self = self;
        public long EndsAtMs = -1;   // -1: not casting yet (walking into range)
        public int CastMs;
    }
}
