using Game.Server.World.Effects;
using Game.Server.World.Inventory;
using Game.Server.World.Quests;
using Game.Shared.Combat;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Progression;
using Game.Shared.Skills;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Shared.Wardrobe;
using Game.Server.World.Outfits;

namespace Game.Server.World.Combat;

// The effect runner's host (T-501): skills, consumables and statuses, through the same hit, death and EXP path as auto-attacks.
public sealed partial class CombatSystem
{
    private string? _runningSkill;   // T-1092: the skill whose effects are running now, and its caster's id
    private long _runningCaster;
    private bool _runningPlacedHidden;   // T-1105: the running skill (or duo skill) placed a hidden ground zone of its caster's

    /// <summary>The instance's effect runner (after the first tick); tests use it to run effects directly.</summary>
    public EffectRunner? Runner => _runner;

    /// <summary>Each living entity's statuses: due <c>on_tick</c> effects, then expiry (entity id order).</summary>
    private void TickStatuses()
    {
        for (var i = 0; i < _ordered.Count; i++)
        {
            var entity = _ordered[i].Entity;
            if (entity.Dead || entity.Statuses is not { IsEmpty: false }) continue;
            _runner!.TickStatuses(entity.Id.Value);
        }
    }

    /// <summary>
    /// The skill requests raised last tick, in raise order: re-checked, then their effects run. T-1009: a request with a currency cost waits one more tick
    /// for the inventory's answer (it is asked on the tick the request arrives here, and its answer arrives when that tick ends); the ones that waited
    /// resolve first, the older before the newer, each only when the inventory took its cost.
    /// </summary>
    private void ResolveSkills(TickContext context)
    {
        if (_skillCostWaiting.Count > 0)
        {
            for (var i = 0; i < _skillCostWaiting.Count; i++)
            {
                var waited = _skillCostWaiting[i];
                if (_skillCostAnswers.Remove(waited.Caster.Value, out var paid) && paid) Resolve(context, waited);
                else RefuseUnpaid(context, waited);
            }
            _skillCostWaiting.Clear();
        }
        _skillCostAnswers.Clear();   // an answer nobody waited for (its caster's request never got here)
        (_skillRequests, _skillResolving) = (_skillResolving, _skillRequests);
        for (var i = 0; i < _skillResolving.Count; i++)
        {
            var request = _skillResolving[i];
            if (request.CurrencyCost > 0) _skillCostWaiting.Add(request);
            else Resolve(context, request);
        }
        _skillResolving.Clear();
    }

    private void Resolve(TickContext context, SkillRequested request)
    {
        var reason = CheckSkill(request, out var caster, out var skill);
        if (reason is not null)
        {
            context.Publish(new SkillRefused(request.Caster, request.SkillId, request.Target, reason));
            return;
        }
        var self = !skill!.Def.Target.Ground && skill.Def.Target.Range <= 0;
        var target = self ? caster!.Entity.Id : request.Target;
        // T-1092: the hits its caster deals while its effects run carry its id (the client shows its effect); a trigger of someone else's carries none.
        (_runningSkill, _runningCaster, _runningPlacedHidden) = (request.SkillId, request.Caster.Value, false);
        bool placedHidden;
        try
        {
            _runner!.Run(skill.Effects, ActorOf(caster!), target?.Value ?? 0, skill.Def.Target.Ground ? request.Cell : null, Math.Max(1, request.Level));
        }
        finally
        {
            placedHidden = _runningPlacedHidden;
            (_runningSkill, _runningCaster, _runningPlacedHidden) = (null, 0, false);
        }
        SkillsUsed++;
        context.Publish(new SkillUsed(request.Caster, request.SkillId, request.Level, target, request.Cell, request.SpCost) { PlacedHiddenZone = placedHidden });
    }

    /// <summary>
    /// T-1009. A skill whose currency cost the inventory did not take (the bag no longer held it when the inventory looked, or nobody answered: the player's
    /// bag is not on this map): nothing runs, the caster is told <c>cannot_afford</c>, and what the cast took is given back: the SP (never above the maximum) and the cooldown it
    /// started (told to the owner as a cooldown that is over, as a <c>reduce_cooldown</c> to nothing is).
    /// </summary>
    private void RefuseUnpaid(TickContext context, SkillRequested request)
    {
        context.Publish(new SkillRefused(request.Caster, request.SkillId, request.Target, SkillReasons.CannotAfford));
        if (!_combatants.TryGetValue(request.Caster.Value, out var caster)) return;
        var player = caster.Entity;
        if (request.SpCost > 0 && player.Vitals is { } vitals && !player.Dead)
            vitals.Sp = (int)Math.Max(vitals.Sp, Math.Min(vitals.MaxSp, (long)vitals.Sp + request.SpCost));
        if (player.Cooldowns is { } cooldowns && cooldowns.LeftMs(request.SkillId) > 0)
        {
            cooldowns.Start(request.SkillId, 0);
            context.Publish(new SkillCooldownStarted(player.Id, request.SkillId, 1));
        }
    }

    /// <summary>
    /// A skill request on the tick it is resolved: the caster alive here and free to cast (a monster's phase skill, T-1018, is not held by a silence); a ground skill's cell, or an entity skill's target alive here,
    /// on the right side, not a player in a safe zone for a hostile skill; within its range (<see cref="SkillRules.Range"/>, Chebyshev) and, above range 1, in line of sight.
    /// </summary>
    private string? CheckSkill(SkillRequested request, out Combatant? caster, out CompiledSkill? skill)
    {
        skill = null;
        if (!_combatants.TryGetValue(request.Caster.Value, out caster) || caster.Entity.Dead) return SkillReasons.CasterDead;
        if (!_content.Effects.TryGetSkill(request.SkillId, out var compiled)) return SkillReasons.InvalidTarget;   // validated content has every skill
        skill = compiled;
        if (caster.Entity.CannotUseSkills && !request.Phase) return SkillReasons.CannotUseSkills;   // T-1018: a phase is not a cast, a silence does not hold it back
        var target = compiled.Def.Target;
        var from = caster.Entity.Cell;
        var bodies = 0;   // T-1043: the hit radii between the two, for a skill aimed at an entity (a cell has none of its own)
        GridCell to;
        if (target.Ground)
        {
            if (request.Cell is not { } cell || !_instance!.Grid.InBounds(cell.X, cell.Y)) return SkillReasons.InvalidTarget;
            to = cell;
        }
        else if (target.Range <= 0)
        {
            return null;   // on itself
        }
        else
        {
            if (request.Target is not { } id || !_combatants.TryGetValue(id.Value, out var t)) return SkillReasons.TargetGone;
            if (t.Entity.Dead) return SkillReasons.TargetDead;
            var sameSide = t.Entity.Side == caster.Entity.Side;   // T-1026: by side, so the other team is an enemy and the own team an ally
            if (sameSide != target.Friendly) return SkillReasons.InvalidTarget;
            if (!target.Friendly && t.Entity.Kind == EntityKind.Player && InSafeZone(t.Entity.Cell)) return SkillReasons.SafeZone;
            to = t.Entity.Cell;
            bodies = caster.Entity.HitRadius + t.Entity.HitRadius;
        }
        var range = SkillRules.Range(target, caster.Entity.Stats);   // the caster's skill_range included
        if (target.Ground) bodies = caster.Entity.HitRadius;
        if (GridDistance.Chebyshev(from, to) - bodies > range) return SkillReasons.OutOfRange;
        if (!InSight(from, to, range)) return SkillReasons.NoLineOfSight;
        return null;
    }

    /// <summary>The consumables used last tick: each one's effects on its user, at level 1 (ARCHITECTURE §6.8), its <c>heal</c> and <c>restore_sp</c> scaled by the user's <c>item_power</c>.</summary>
    private void UseItems()
    {
        (_itemUses, _itemResolving) = (_itemResolving, _itemUses);
        for (var i = 0; i < _itemResolving.Count; i++)
        {
            var use = _itemResolving[i];
            // A user who left the map or died in the tick between is not affected (the item was used up all the same).
            if (!_combatants.TryGetValue(use.Player.Value, out var user) || user.Entity.Dead) continue;
            if (_content.Effects.TryGetItem(use.ItemId, out var effects)) _runner!.RunItem(effects, ActorOf(user));   // the user's item_power included (T-1009)
        }
        _itemResolving.Clear();
        UseDialogueEffects();
        PayQuestRewards();
    }

    /// <summary>
    /// The rewards of completed quests that the progression host pays (T-602): base and job EXP through <see cref="ProgressionRules"/> (levels reach the sheet as
    /// for a kill), stat and skill points, job unlocks (<c>requires_unlock</c> of a job change), outfits (T-708), and statuses through the runner. None of them can fail: the quest is
    /// already completed and its items are in the bag. They are owed in the character's progression until this step pays them (T-702): a player who warped in between is paid by
    /// the instance it arrives on, and a saved one when it is loaded. A status needs its bearer alive.
    /// </summary>
    private void PayQuestRewards()
    {
        if (_questRewards.Count == 0) return;
        (_questRewards, _questRewardsRunning) = (_questRewardsRunning, _questRewards);
        foreach (var player in _questRewardsRunning)
        {
            if (!_instance!.TryGetEntity(player, out _) || !_progressions.TryGet(player, out var state) || state.OwedRewards.Count == 0) continue;
            var owed = state.OwedRewards.ToArray();
            state.OwedRewards.Clear();
            foreach (var reward in owed) Pay(player, state, reward);
        }
        _questRewardsRunning.Clear();
    }

    private void Pay(EntityId player, ProgressionState state, OwedQuestRewards reward)
    {
        var jobLevel = state.JobLevel;
        var baseResult = _progression.GainBaseExp(state, reward.BaseExp);
        var jobResult = _progression.GainJobExp(state, reward.JobExp);
        _progression.AwardPoints(state, reward.StatPoints, reward.SkillPoints);
        foreach (var job in reward.UnlockJobs) _progression.UnlockJob(state, job);
        foreach (var outfit in reward.Outfits ?? [])   // T-708: looks only, so there is nothing else to do with it
            if (WardrobeRules.Grant(state.Wardrobe, outfit)) _context!.Publish(new OutfitGranted(player, outfit));
        foreach (var change in baseResult.Events) _context!.Publish(new PlayerProgressed(player, change));
        foreach (var change in jobResult.Events) _context!.Publish(new PlayerProgressed(player, change));
        _combatants.TryGetValue(player.Value, out var user);
        if (user is not null && (baseResult.LevelsGained > 0 || jobResult.LevelsGained > 0)) Restat(user.Entity, state, jobLevel != state.JobLevel);
        if (user is not null && !user.Entity.Dead)
            foreach (var key in reward.StatusKeys)
                if (_content.Effects.TryGetQuestReward(key, out var effects)) _runner!.Run(effects, ActorOf(user), user.Entity.Id.Value, null, 1);
        _context!.Publish(new QuestRewarded(player, reward.QuestId, reward.BaseExp, reward.JobExp, reward.StatPoints, reward.SkillPoints, reward.UnlockJobs));
    }

    /// <summary>
    /// The <c>run_effects</c> actions of dialogues raised last tick (T-601): each one's compiled effects on the talking player, who is caster and target as for a
    /// consumable. A player who left the map or died in the tick between is not affected.
    /// </summary>
    private void UseDialogueEffects()
    {
        if (_dialogueEffects.Count == 0) return;
        (_dialogueEffects, _dialogueEffectsRunning) = (_dialogueEffectsRunning, _dialogueEffects);
        for (var i = 0; i < _dialogueEffectsRunning.Count; i++)
        {
            var request = _dialogueEffectsRunning[i];
            if (!_combatants.TryGetValue(request.Player.Value, out var user) || user.Entity.Dead) continue;
            if (_content.Effects.TryGetDialogue(request.Key, out var effects)) _runner!.Run(effects, ActorOf(user), user.Entity.Id.Value, null, 1);
        }
        _dialogueEffectsRunning.Clear();
    }

    /// <summary>Puts a new <see cref="Entity.StatusLook"/> on every entity whose statuses changed this tick, for the AOI.</summary>
    private void RefreshStatusLooks()
    {
        for (var i = 0; i < _ordered.Count; i++) RefreshLook(_ordered[i].Entity);
    }

    private static void RefreshLook(Entity entity)
    {
        if (entity.Statuses is not { } set || set.Revision == (entity.StatusLook?.Revision ?? 0)) return;
        var active = set.Active;
        if (active.Count == 0)
        {
            entity.StatusLook = new StatusLook([], set.Revision);
            return;
        }
        var icons = new StatusIcon[active.Count];
        for (var i = 0; i < icons.Length; i++)
            icons[i] = new StatusIcon(active[i].Id, active[i].Stacks, active[i].EndsAtMs, active[i].Status.Def.Debuff);
        entity.StatusLook = new StatusLook(icons, set.Revision);
    }

    /// <summary>What the runner needs of a combatant (attack and defence element, race, size, weapon, HP percent, carried weight).</summary>
    private static EffectActor ActorOf(Combatant c)
    {
        var e = c.Entity;
        var weapon = e.Weapon;
        var def = c.Def;
        return new EffectActor(e.Id.Value, e.Stats!, e.Cell, e.Facing, e.Dead, e.OnPlayerSide,
            attackElement: weapon is not null ? weapon.Element : ElementOf(def),
            defenseElement: ElementOf(def),
            race: def is { Race.Length: > 0 } ? def.Race : null,
            size: def is { Size.Length: > 0 } ? def.Size : null,
            weaponAtk: weapon?.WeaponAtk ?? 0,
            refine: weapon?.Refine ?? 0,
            hpPercent: e.Vitals?.HpPercent ?? AttackContext.FullHpPercent,
            carriedWeight: e.CarriedWeight,
            hitRadius: e.HitRadius,
            team: e.Team);
    }

    /// <summary>
    /// The map instance as the runner sees it. Every change goes through combat's own state and is announced with an event (hard rule 7); moves are
    /// warps, applied in phase 3 of the tick.
    /// </summary>
    private sealed class EffectHost(CombatSystem combat) : IEffectWorld
    {
        public long NowMs => combat._nowMs;

        public MapGrid? Grid => combat._instance!.Grid;

        public bool TryGetActor(long id, out EffectActor actor)
        {
            if (combat._combatants.TryGetValue(id, out var c) && c.Entity.Stats is not null)
            {
                actor = ActorOf(c);
                return true;
            }
            actor = default;
            return false;
        }

        public StatusSet? StatusesOf(long id, bool create)
        {
            if (!combat._combatants.TryGetValue(id, out var c)) return null;
            var entity = c.Entity;
            if (entity.Statuses is null && create) entity.Statuses = new StatusSet { MapId = combat._instance!.MapId };
            if (entity.Statuses is { IsEmpty: true } set) set.MapId = combat._instance!.MapId;
            return entity.Statuses;
        }

        /// <summary>The caster's side or the other: living combatants within the square, in line of sight of its center; never a player in a safe zone for a hostile area.</summary>
        public void CollectArea(in EffectActor caster, GridCell center, int radius, bool friendly, List<long> into)
        {
            into.Clear();
            var area = combat._area;
            area.Clear();
            var grid = combat._instance!.Grid;
            var ordered = combat._ordered;
            for (var i = 0; i < ordered.Count; i++)
            {
                var e = ordered[i].Entity;
                if (e.Dead || e.Stats is null) continue;
                // T-1043: an area reaches a body at its edge. An area around its own caster's cell starts at the caster's edge too.
                var own = center.X == caster.Cell.X && center.Y == caster.Cell.Y ? caster.HitRadius : 0;
                var distance = GridDistance.Reach(center, own, e.Cell, e.HitRadius);
                if (distance > radius) continue;
                var sameSide = e.Side == caster.Side;   // T-1026
                if (sameSide != friendly) continue;
                if (!friendly && e.Kind == EntityKind.Player && combat.InSafeZone(e.Cell)) continue;
                if ((center.X != e.Cell.X || center.Y != e.Cell.Y) && !LineOfSight.HasLineOfSight(grid, center, e.Cell)) continue;
                area.Add((distance, e.Id.Value));
            }
            area.Sort(static (a, b) => a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.Id.CompareTo(b.Id));
            for (var i = 0; i < area.Count; i++) into.Add(area[i].Id);
            area.Clear();
        }

        public int Damage(in EffectActor caster, long target, AttackResult result, bool fromStatus)
        {
            if (!combat._combatants.TryGetValue(target, out var t) || t.Entity.Dead) return 0;
            combat._combatants.TryGetValue(caster.Id, out var source);
            var skill = caster.Id == combat._runningCaster ? combat._runningSkill : null;   // T-1092
            return combat.Land(combat._context!, new EntityId(caster.Id), source, t, result, fromStatus, skill: skill);
        }

        /// <summary>T-1019. A dead player of this instance lives again where it lies; anything else (alive, a monster, gone) is left alone.</summary>
        public void Revive(long caster, long target, int hpPercent)
        {
            if (!combat._combatants.TryGetValue(target, out var t) || !t.Entity.Dead || t.Entity.Kind != EntityKind.Player) return;
            combat.Revive(combat._context!, t.Entity, hpPercent, combat._instance!.MapId, t.Entity.Cell);
        }

        /// <summary>
        /// T-1003. A player's cast is combat's own: a running one (its cast time has started) is marked and ends the next time combat looks at it, this tick when
        /// the interrupt came from a skill (skills resolve before the casts are pursued), with <c>SkillCastEnded</c> <c>interrupted</c> and <c>SkillInterrupted</c>.
        /// A monster's cast is the monster AI's, so combat only asks (<c>InterruptRequested</c>, hard rule 7). A player who is not casting: nothing.
        /// </summary>
        public void Interrupt(long caster, long target)
        {
            if (!combat._combatants.TryGetValue(target, out var t) || t.Entity.Dead) return;
            if (t.Entity.Kind != EntityKind.Player)
            {
                Publish(new InterruptRequested(new EntityId(caster), t.Entity.Id));
                return;
            }
            if (combat._chaseById.TryGetValue(target, out var chase) && chase.Cast is { CastMs: > 0, EndsAtMs: >= 0 }) chase.InterruptedBy ??= new EntityId(caster);
        }

        /// <summary>
        /// T-1004. Only a living monster of the wild side can be taunted, and only by a living entity of the players' side (a player or a player's summon): a
        /// player, a player's summon and a monster's own side are not affected. A monster's target is the monster AI's, so combat only asks
        /// (<c>TauntRequested</c>, hard rule 7); the AI rolls the monster's <c>ai.taunt_resist</c>.
        /// </summary>
        public void Taunt(long caster, long target, long durationMs)
        {
            if (!combat._combatants.TryGetValue(target, out var t) || t.Entity.Dead || t.Entity.Kind != EntityKind.Monster || t.Entity.OnPlayerSide) return;
            if (!combat._combatants.TryGetValue(caster, out var c) || c.Entity.Dead || !c.Entity.OnPlayerSide) return;
            Publish(new TauntRequested(c.Entity.Id, t.Entity.Id, durationMs));
        }

        /// <summary>
        /// T-1006. A player's cooldowns are on the entity (<see cref="Entity.Cooldowns"/>); each one that got shorter is told to its owner with the
        /// event a cast's cooldown uses (<c>SkillCooldownStarted</c>, the wire's <c>cooldown</c>), carrying the time now left. A monster's skill
        /// timers are the monster AI's: a monster target is not affected.
        /// </summary>
        public void ReduceCooldown(long caster, long target, string? skillId, long ms, double percent)
        {
            if (!combat._combatants.TryGetValue(target, out var t) || t.Entity.Dead || t.Entity.Cooldowns is not { } cooldowns) return;
            if (skillId is not null)
            {
                Shortened(t.Entity, skillId, cooldowns.Reduce(skillId, ms, percent));
                return;
            }
            var ids = combat._cooldownIds;
            cooldowns.RunningIds(ids);
            for (var i = 0; i < ids.Count; i++) Shortened(t.Entity, ids[i], cooldowns.Reduce(ids[i], ms, percent));
            ids.Clear();
        }

        /// <summary>A client ignores a cooldown of 0, so one cut to nothing is told as the shortest there is.</summary>
        private void Shortened(Entity player, string skillId, long leftMs)
        {
            if (leftMs < 0) return;   // it had none running, or nothing changed
            Publish(new SkillCooldownStarted(player.Id, skillId, (int)Math.Clamp(leftMs, 1, int.MaxValue)));
        }

        public int HpOf(long id) => combat._combatants.TryGetValue(id, out var c) && !c.Entity.Dead && c.Entity.Vitals is { } vitals ? vitals.Hp : 0;

        /// <summary>
        /// The redirected share lands on the protector through the same path as a hit, flagged as redirected: its own immune, absorb and on_lethal still act, nothing
        /// redirects it again. A player standing in a safe zone cannot be hit, so it takes no redirected damage either: the bearer keeps it.
        /// </summary>
        public bool Redirect(long attacker, long bearer, long protector, ActiveStatus status, int amount, bool fromStatus)
        {
            if (!combat._combatants.TryGetValue(protector, out var to) || to.Entity.Dead) return false;
            if (to.Entity.Kind == EntityKind.Player && combat.InSafeZone(to.Entity.Cell)) return false;
            var source = new EntityId(attacker);
            Publish(new DamageRedirected(source, new EntityId(bearer), to.Entity.Id, status.Id, amount));
            combat._combatants.TryGetValue(attacker, out var from);
            combat.Land(combat._context!, source, from, to, new AttackResult(true, false, string.Empty, 1, amount, null), fromStatus, redirected: true);
            return true;
        }

        public void Absorbed(long attacker, long bearer, ActiveStatus status, int amount) =>
            Publish(new DamageAbsorbed(new EntityId(attacker), new EntityId(bearer), status.Id, amount, status.AbsorbLeft));

        public void DeathPrevented(long attacker, long bearer, ActiveStatus status, long readyAtMs) =>
            Publish(new DeathPrevented(new EntityId(bearer), new EntityId(attacker), status.Id, readyAtMs));

        public void Heal(long caster, long target, int amount)
        {
            if (!combat._combatants.TryGetValue(target, out var t) || t.Entity.Vitals is not { } vitals || t.Entity.Dead) return;
            var before = vitals.Hp;
            vitals.Hp = (int)Math.Min(vitals.MaxHp, (long)before + Math.Max(0, amount));
            if (vitals.Hp < before) vitals.Hp = before;   // never lowers HP above max
            if (vitals.Hp >= vitals.MaxHp && t.Entity.Kind == EntityKind.Monster) combat.ReleaseLog(t);
            Publish(new HpRestored(new EntityId(caster), t.Entity.Id, vitals.Hp - before, vitals.Hp));
        }

        public void RestoreSp(long caster, long target, int amount)
        {
            if (!combat._combatants.TryGetValue(target, out var t) || t.Entity.Vitals is not { } vitals || t.Entity.Dead) return;
            var before = vitals.Sp;
            vitals.Sp = (int)Math.Max(before, Math.Min(vitals.MaxSp, (long)before + Math.Max(0, amount)));
            Publish(new SpRestored(new EntityId(caster), t.Entity.Id, vitals.Sp - before, vitals.Sp));
        }

        public void StatusStarted(long caster, long target, ActiveStatus status, StatusChange change) =>
            Publish(new StatusApplied(new EntityId(caster), new EntityId(target), status.Id, change, status.Stacks, status.EndsAtMs));

        public void StatusEnded(long target, ActiveStatus status, string? reason)
        {
            if (reason is null) Publish(new StatusExpired(new EntityId(target), status.Id));
            else Publish(new StatusRemoved(new EntityId(target), status.Id, reason));
        }

        public void Knockback(long caster, long target, GridCell from, GridCell to)
        {
            if (!MayBeMoved(caster, target)) return;
            var id = new EntityId(target);
            Publish(new KnockedBack(new EntityId(caster), id, from, to));
            combat._context!.Warp(id, combat._instance!.MapId, to);
        }

        /// <summary>T-1005. The inverse of a knockback, by the same rules and the same warp path; only the event differs.</summary>
        public void Pull(long caster, long target, GridCell from, GridCell to)
        {
            if (!MayBeMoved(caster, target)) return;
            var id = new EntityId(target);
            Publish(new Pulled(new EntityId(caster), id, from, to));
            combat._context!.Warp(id, combat._instance!.MapId, to);
        }

        /// <summary>
        /// T-1005. A teleport with a mode: the caster's own move on its map, so nothing refuses it (it may enter or leave a safe zone, and an
        /// <c>immovable</c> monster may blink itself). The same event and warp as any teleport.
        /// </summary>
        public void Blink(long caster, GridCell from, GridCell to)
        {
            if (!combat._combatants.TryGetValue(caster, out var c) || c.Entity.Dead) return;
            var mapId = combat._instance!.MapId;
            Publish(new Teleported(c.Entity.Id, mapId, to));
            combat._context!.Warp(c.Entity.Id, mapId, to);
        }

        /// <summary>
        /// Whether a knockback or a pull by <paramref name="caster"/> may move <paramref name="target"/> (T-1005): not a monster whose definition
        /// is <c>immovable</c>, and not a player standing in a safe zone when the mover is of the other side (or gone). A hostile skill or area
        /// never reaches such a player anyway; this also holds for a status that keeps ticking after its bearer walked into the zone.
        /// </summary>
        private bool MayBeMoved(long caster, long target)
        {
            if (!combat._combatants.TryGetValue(target, out var t) || t.Entity.Dead) return false;
            if (t.Def is { Immovable: true }) return false;
            if (t.Entity.Kind != EntityKind.Player || !combat.InSafeZone(t.Entity.Cell)) return true;
            return combat._combatants.TryGetValue(caster, out var c) && c.Entity.Side == t.Entity.Side;
        }

        /// <summary>
        /// The caster moves: to its save point (a player's is the one an NPC set, else the respawn point of the map it is on; a monster has none, so
        /// nothing happens), to a cell of a map, or to a random walkable cell of this map.
        /// </summary>
        public void Teleport(long caster, TeleportEffect effect)
        {
            if (!combat._combatants.TryGetValue(caster, out var c) || c.Entity.Dead) return;
            var instance = combat._instance!;
            string mapId;
            GridCell cell;
            if (effect.ToSavePoint)
            {
                if (c.Entity.Kind != EntityKind.Player) return;
                (mapId, cell) = combat.SavePointOf(c.Entity);
            }
            else if (effect.X is { } x && effect.Y is { } y)
            {
                mapId = string.IsNullOrEmpty(effect.MapId) ? instance.MapId : effect.MapId!;
                cell = new GridCell(x, y);
            }
            else if (!RandomCell(instance.Grid, combat._context!.Random, out cell))
            {
                return;
            }
            else
            {
                mapId = instance.MapId;
            }
            Publish(new Teleported(c.Entity.Id, mapId, cell));
            combat._context!.Warp(c.Entity.Id, mapId, cell);
        }

        public void Summon(long caster, SummonEffect effect, GridCell near) =>
            Publish(new SummonRequested(new EntityId(caster), effect.MonsterId, effect.Count, near, effect.DurationMs));

        /// <summary>T-1022. Which services are open is the dialogue system's, so combat only asks (<c>ServiceRequested</c>, hard rule 7). Players only.</summary>
        public void OpenService(long caster, string service)
        {
            if (combat._combatants.TryGetValue(caster, out var c) && c.Entity.Kind == EntityKind.Player && !c.Entity.Dead)
                Publish(new Dialogue.ServiceRequested(c.Entity.Id, service));
        }

        public void ResetStats(long caster, long target)
        {
            if (combat._combatants.TryGetValue(target, out var t) && !t.Entity.Dead) combat.ResetStatsOf(combat._context!, t.Entity);
        }

        public void ResetSkills(long caster, long target)
        {
            if (combat._combatants.TryGetValue(target, out var t) && !t.Entity.Dead) combat.ResetSkillsOf(combat._context!, t.Entity);
        }

        /// <summary>
        /// T-1008. Where zones lie and when they act is the ground zone system's, so combat only asks (<c>ZoneRequested</c>, hard rule 7). A cell
        /// outside the map gets no zone.
        /// </summary>
        public void PlaceZone(in EffectActor caster, CompiledZone zone, GridCell center, int level, long durationMs)
        {
            if (!combat._instance!.Grid.InBounds(center.X, center.Y)) return;
            // T-1105: a hidden zone (its content's `hidden` flag) placed by the running skill's caster keeps that use off the wire (AoiSystem.OnSkillUsed).
            if (zone.Zone.Hidden && combat._runningCaster != 0 && caster.Id == combat._runningCaster) combat._runningPlacedHidden = true;
            Publish(new GroundZones.ZoneRequested(new EntityId(caster.Id), zone, center, level, durationMs));
        }

        public void AreaApplied(long caster, GridCell center, int radius, int targets) =>
            Publish(new AreaApplied(new EntityId(caster), center, radius, targets));

        private void Publish<T>(T e) where T : Game.Server.Events.IGameEvent => combat._instance!.Events.Publish(e);

        /// <summary>A uniformly random walkable cell of the map (one draw over the walkable cells).</summary>
        private static bool RandomCell(MapGrid grid, Game.Shared.Random.IRandom random, out GridCell cell)
        {
            var count = 0;
            for (var y = 0; y < grid.Height; y++)
            for (var x = 0; x < grid.Width; x++)
                if (grid.IsWalkable(x, y)) count++;
            cell = default;
            if (count == 0) return false;
            var pick = random.Next(count);
            for (var y = 0; y < grid.Height; y++)
            for (var x = 0; x < grid.Width; x++)
            {
                if (!grid.IsWalkable(x, y)) continue;
                if (pick-- == 0)
                {
                    cell = new GridCell(x, y);
                    return true;
                }
            }
            return false;
        }
    }
}
