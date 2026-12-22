using System;
using System.Collections.Generic;
using Game.Shared.Combat;
using Game.Shared.Definitions;
using Game.Shared.Formulas;
using Game.Shared.Random;
using Game.Shared.Skills;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Shared.Effects
{
    /// <summary>
    /// The one effect runner (ARCHITECTURE §6.3): runs compiled effect lists for a caster, a primary target (an entity, a ground cell, or both)
    /// and a skill level, and drives statuses (apply, stack, tick, expire, remove). Every number comes from the effects' formulas and
    /// <c>formulas.yaml</c> through <see cref="CombatResolver"/>; every roll from the injected <see cref="IRandom"/>; every time from
    /// <see cref="IEffectWorld.NowMs"/>. So it is deterministic for a given seed. It decides; the <see cref="IEffectWorld"/> applies and raises the
    /// events. One runner per simulation thread (it reuses its contexts and buffers): not thread-safe.
    /// </summary>
    /// <remarks>
    /// <para><b>Order.</b> Effects run in list order on the primary target; an effect on a dead or vanished target is skipped, so a killing
    /// <c>damage</c> ends the list for that target. <c>area</c> collects its targets first (<see cref="IEffectWorld.CollectArea"/>: by distance
    /// from its center, then entity id) and runs all its children on one target before the next. Its center is the ground cell, else the
    /// target's cell, else the caster's.</para>
    /// <para><b>Per type.</b> <c>damage</c>: the resolver with the effect's multiplier, element and the skill level (a status tick always lands,
    /// <see cref="AttackContext.AlwaysHits"/>). <c>heal</c> / <c>restore_sp</c>: the amount formula, floored, never below 0. <c>apply_status</c>:
    /// the <c>chance</c> formula (a roll is drawn only when it is strictly between 0 and 1: the status applies when roll &lt; chance), then the
    /// <c>duration_ms</c> formula (0 or less applies nothing); stacking per <see cref="StatusSet"/>. <c>remove_status</c>: every active status
    /// whose id is listed or that carries a listed tag. <c>modify_stat</c>: only in a status's <c>on_apply</c>, where it adds its modifier with the
    /// source <c>status:&lt;id&gt;</c> until the status ends. <c>knockback</c>: pushes the target away from the caster (or the area's center) along
    /// the nearest of the 8 directions, one cell at a time, stopping before a cell that is not walkable or a diagonal that would cut a corner.
    /// <c>teleport</c> / <c>summon</c>: handed to the world. Formulas see the caster as caster variables, the target as <c>t_</c> variables,
    /// <c>level</c> and the situation variables (<c>hp_percent</c>, <c>t_hp_percent</c>, <c>distance</c>, <c>carried_weight</c>; T-1001). A
    /// <c>heal</c> is scaled by the caster's <c>heal_power</c> and the target's <c>heal_taken</c> before it is floored.</para>
    /// <para><b>Damage intake</b> (T-1002, <see cref="TakeDamage"/>). The one stage between a resolved hit and its target's HP, for auto-attacks,
    /// <c>damage</c> effects and status ticks alike; every world calls it where it applies damage. Statuses act in this order: <c>immune</c> (no
    /// damage at all), <c>redirect</c> (a share goes to the applier), <c>absorb</c> (pools soak what is left), <c>on_lethal</c> (the bearer stays at
    /// 1 HP). After the world applied the HP it calls <see cref="RunLethal"/> for a prevented death and <see cref="RunStruck"/> for a landed attack;
    /// both run their effects as status effects (they always land, never crit, and their damage is <c>status</c> damage, so it triggers no
    /// <c>on_struck</c> in turn).</para>
    /// <para><b>Status rules</b> (T-1003). <c>remove_status</c> takes a <c>debuff</c> filter and a <c>max_count</c> (newest first). An effect with
    /// <c>stacks_of</c> shows its formulas the stacks of that status on the caster (<c>stacks</c>) and the target (<c>t_stacks</c>). A
    /// <c>damage</c> with <c>leech_hp</c> / <c>leech_sp</c> restores that share of the HP the target lost to the caster. <c>interrupt</c> is handed
    /// to the world. A status with <c>breaks_on_damage</c> ends (<c>broken</c>) when its bearer loses HP (<see cref="BreakOnDamage"/>), except
    /// to the status's own effects: the runner knows which status's list it is running.</para>
    /// <para><b>Taunt</b> (T-1004). <c>taunt</c> evaluates its <c>duration_ms</c> and is handed to the world: who chooses a monster's target is not
    /// the runner's business.</para>
    /// <para><b>Forced moves</b> (T-1005, <see cref="ForcedMove"/>). <c>pull</c> is the inverse of <c>knockback</c>: the target comes toward the
    /// caster (or the area's center), re-aimed each cell, by the same step rule, and stops next to it. A <c>teleport</c> with a <c>mode</c> is a
    /// blink of the caster on its own map: <c>behind_target</c> onto the cell behind the skill's target (or the first walkable neighbour of the
    /// target going round it from there), <c>away</c> a number of cells straight away from the target. The runner decides the cell; the world
    /// moves (a warp) and may refuse a knockback or a pull (an <c>immovable</c> monster, a player in a safe zone). A move that would change
    /// nothing is not handed over, and the rest of the list runs either way.</para>
    /// <para><b>Triggers</b> (T-1006, <see cref="RunTrigger"/>). A fired trigger's effects run with its owner as caster, as status effects (they
    /// always land, their damage is <c>status</c> damage), and their formulas see <c>event_amount</c> and <c>event_sp_cost</c>. Whether a trigger
    /// fires is not decided here (<see cref="TriggerRules"/>, the world's trigger system). <c>reduce_cooldown</c> evaluates its amounts and is
    /// handed to the world. A <c>damage</c> with <c>amount</c> deals exactly that (the resolver), and one of 0 or less does not land at all.</para>
    /// <para><b>Auras</b> (T-1007, <see cref="Hold"/> and <see cref="Release"/>). An aura's status is <em>held</em> on those it covers: applied
    /// here like any status (its <c>on_apply</c>, its modifiers, the world's <c>StatusApplied</c>) but without a timer, with the aura's bearer as
    /// its applier, and ended here (<c>aura_ended</c>) when the world's aura system lets go. Who is covered is not decided here. While it is
    /// held a <c>remove_status</c> does not take it and a timed <c>apply_status</c> of the same status does nothing.</para>
    /// <para><b>Ground zones, chains and random picks</b> (T-1008). <c>zone</c> evaluates its <c>duration_ms</c> and is handed to the world
    /// (<see cref="IEffectWorld.PlaceZone"/>); its lists run later through <see cref="RunZone"/> (one entity) and <see cref="RunZoneArea"/>
    /// (everybody inside), as status effects with the zone's caster as caster. <c>chain</c> runs its children on the target, then on the nearest
    /// entity of that target's side the chain has not reached (the world's area around the entity hit last: distance, then entity id, line of
    /// sight, the safe-zone rule), up to <c>jumps</c> times; the product of the <c>falloff</c> of each jump scales the damage
    /// (<see cref="AttackContext.Scale"/>). <c>random</c> draws one number below the sum of the weights and runs that choice's children in place.</para>
    /// <para><b>Nesting.</b> A status's <c>on_apply</c> may apply other statuses; past <see cref="MaxDepth"/> nested applications the runner
    /// stops going deeper (content validation already refuses a status that applies itself).</para>
    /// </remarks>
    public sealed class EffectRunner
    {
        /// <summary>How deep status applications may nest (a status whose <c>on_apply</c> applies a status, and so on).</summary>
        public const int MaxDepth = 4;

        private const double FloorTolerance = 1e-9;
        private static readonly int WeaponAtkSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.WeaponAtk);
        private static readonly int RefineSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.Refine);
        private static readonly int LevelSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.SkillLevel);
        private static readonly int HpPercentSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.HpPercent);
        private static readonly int TargetHpPercentSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.TargetHpPercent);
        private static readonly int DistanceSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.Distance);
        private static readonly int CarriedWeightSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.CarriedWeight);
        private static readonly int StacksSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.Stacks);
        private static readonly int TargetStacksSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.TargetStacks);
        private static readonly int EventAmountSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.EventAmount);
        private static readonly int EventSpCostSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.EventSpCost);
        private static readonly int HealPowerStat = StatIndex.IndexOf(DerivedStats.HealPower);
        private static readonly int HealTakenStat = StatIndex.IndexOf(DerivedStats.HealTaken);
        private static readonly int ItemPowerStat = StatIndex.IndexOf(DerivedStats.ItemPower);

        private readonly EffectLibrary _library;
        private readonly IEffectWorld _world;
        private readonly IRandom _random;
        private readonly CombatResolver _resolver;
        private readonly AttackContext _attack = new AttackContext();
        private readonly FormulaContext _formula = new FormulaContext(FormulaSymbols.Default);
        private readonly Stack<List<long>> _areaPool = new Stack<List<long>>();
        private readonly Stack<List<ActiveStatus>> _statusPool = new Stack<List<ActiveStatus>>();
        private double _itemPower = 1;    // the user's item_power while a consumable's effects run (T-1009), else 1
        private double _scale = 1;        // the falloff of the chain whose children run now (T-1008), else 1
        private ActiveStatus? _running;   // the status whose own effect list is running now (its damage does not break it)
        private double _eventAmount;      // event_amount / event_sp_cost while a trigger's effects run (T-1006), else 0
        private double _eventSpCost;

        /// <summary>A runner over <paramref name="world"/>, drawing from <paramref name="random"/>.</summary>
        public EffectRunner(CombatRules rules, EffectLibrary library, IEffectWorld world, IRandom random)
        {
            if (rules == null) throw new ArgumentNullException(nameof(rules));
            _library = library ?? throw new ArgumentNullException(nameof(library));
            _world = world ?? throw new ArgumentNullException(nameof(world));
            _random = random ?? throw new ArgumentNullException(nameof(random));
            _resolver = new CombatResolver(rules, random);
        }

        /// <summary>The compiled content it runs.</summary>
        public EffectLibrary Library => _library;

        /// <summary>
        /// Runs the effects of a consumable <paramref name="user"/> uses on itself, at level 1 (T-1009). As <see cref="Run"/>, and for as long as the list
        /// runs (the children of its areas, chains and random picks included) every <c>heal</c> and <c>restore_sp</c> amount is multiplied by the
        /// user's <c>item_power</c>, (100 + the stat) / 100, never below 0: first, before <c>heal_power</c> and <c>heal_taken</c>, and before the
        /// one flooring. What a status it applies does (<c>on_apply</c>, <c>on_tick</c>) is that status's, not the item's: not scaled.
        /// </summary>
        public void RunItem(IReadOnlyList<CompiledEffect> effects, in EffectActor user)
        {
            if (!user.IsSet) throw new ArgumentException("The user has no stats.", nameof(user));
            var outer = _itemPower;
            _itemPower = user.Stats.GetMultiplier(ItemPowerStat);
            try
            {
                Run(effects, user, user.Id, null, 1);
            }
            finally
            {
                _itemPower = outer;
            }
        }

        /// <summary>
        /// Runs <paramref name="effects"/> for <paramref name="caster"/> on <paramref name="target"/> (an entity id, or 0 for none) and/or the ground
        /// cell <paramref name="cell"/>, at skill level <paramref name="level"/>.
        /// </summary>
        public void Run(IReadOnlyList<CompiledEffect> effects, in EffectActor caster, long target, GridCell? cell, int level)
        {
            if (effects == null) throw new ArgumentNullException(nameof(effects));
            if (!caster.IsSet) throw new ArgumentException("The caster has no stats.", nameof(caster));
            var origin = cell ?? caster.Cell;
            for (var i = 0; i < effects.Count; i++) RunOne(effects[i], caster, target, cell, origin, level, false, 0);
        }

        /// <summary>
        /// One status step for one bearer at <see cref="IEffectWorld.NowMs"/>: every <c>on_tick</c> that is due (at or before its end; once per
        /// stack, its applier as the caster), then expiry of every status whose end has come. Call it once per tick for each entity with statuses.
        /// </summary>
        public void TickStatuses(long bearer)
        {
            var set = _world.StatusesOf(bearer, false);
            if (set == null || set.IsEmpty) return;
            var now = _world.NowMs;
            var list = _statusPool.Count > 0 ? _statusPool.Pop() : new List<ActiveStatus>();
            set.CopyTo(list);
            for (var i = 0; i < list.Count; i++)
            {
                var active = list[i];
                var interval = active.Status.Def.TickIntervalMs;
                while (active.NextTickMs <= now && active.NextTickMs <= active.EndsAtMs && set.Contains(active))
                {
                    var outer = _running;
                    _running = active;
                    for (var s = 0; s < active.Stacks; s++)
                    {
                        var ticks = active.Status.OnTick;
                        for (var e = 0; e < ticks.Count; e++)
                            RunOne(ticks[e], active.Source, bearer, null, active.Source.Cell, active.Level, true, 1);
                    }
                    _running = outer;
                    active.NextTickMs += interval;
                    if (!_world.TryGetActor(bearer, out var self) || self.Dead) break;   // died of it: the world ended its statuses
                }
                if (set.Contains(active) && now >= active.EndsAtMs) End(bearer, set, active, null);
            }
            list.Clear();
            _statusPool.Push(list);
        }

        /// <summary>Ends every status of <paramref name="bearer"/> for a <see cref="StatusEndReasons"/> term (death, a warp to another map).</summary>
        public void EndAll(long bearer, string reason)
        {
            var set = _world.StatusesOf(bearer, false);
            if (set == null || set.IsEmpty) return;
            var list = _statusPool.Count > 0 ? _statusPool.Pop() : new List<ActiveStatus>();
            set.CopyTo(list);
            for (var i = 0; i < list.Count; i++) End(bearer, set, list[i], reason);
            list.Clear();
            _statusPool.Push(list);
        }

        /// <summary>
        /// The damage intake (T-1002): what the statuses of <paramref name="bearer"/> make of <paramref name="damage"/> dealt by
        /// <paramref name="attacker"/>, before it reaches HP. Damage of 0 or less (a miss, an immune or healing element) passes untouched. In order:
        /// <list type="number">
        /// <item><c>immune</c>: any such status takes all of it; nothing else acts.</item>
        /// <item><c>redirect</c> (not when <paramref name="redirected"/>): each such status, in application order, sends its share of what is left
        /// (floored) to its applier through <see cref="IEffectWorld.Redirect"/>, if the applier is another living entity of this world within
        /// <c>redirect_range</c> of the bearer and the world accepts it.</item>
        /// <item><c>absorb</c>: each pool, in application order, soaks what it can of what is left (<see cref="IEffectWorld.Absorbed"/>); a status
        /// whose pool is empty after a hit ends (<c>depleted</c>).</item>
        /// <item><c>on_lethal</c>: when what is left would take the bearer's last HP, the first such status (application order) whose cooldown is
        /// over lowers it to HP minus 1 and starts its cooldown; it is returned as <see cref="DamageIntake.Prevented"/>.</item>
        /// </list>
        /// The caller applies <see cref="DamageIntake.Damage"/> to HP. Allocates nothing for a bearer without such statuses.
        /// </summary>
        public DamageIntake TakeDamage(long attacker, long bearer, int damage, bool fromStatus, bool redirected)
        {
            if (damage <= 0) return new DamageIntake(damage);
            var set = _world.StatusesOf(bearer, false);
            if (set == null || !set.Intakes) return new DamageIntake(damage);
            if (set.Immune) return new DamageIntake(0, immune: true);

            var left = damage;
            var sent = 0;
            var soaked = 0;
            ActiveStatus? prevented = null;
            var list = _statusPool.Count > 0 ? _statusPool.Pop() : new List<ActiveStatus>();
            set.CopyTo(list);

            if (!redirected && set.Redirects && _world.TryGetActor(bearer, out var self))
            {
                for (var i = 0; i < list.Count && left > 0; i++)
                {
                    var active = list[i];
                    if (!(active.RedirectShare > 0) || !set.Contains(active)) continue;
                    var to = active.Source.Id;
                    if (to == bearer || !TryTarget(to, out var protector)) continue;
                    if (self.DistanceTo(protector) > active.Status.Def.RedirectRange) continue;
                    var part = (int)Math.Min(left, Math.Floor(left * active.RedirectShare + FloorTolerance));
                    if (part <= 0 || !_world.Redirect(attacker, bearer, to, active, part, fromStatus)) continue;
                    left -= part;
                    sent += part;
                }
            }

            for (var i = 0; i < list.Count && left > 0; i++)
            {
                var active = list[i];
                if (active.Status.Absorb == null || !set.Contains(active)) continue;
                var soak = (int)Math.Min(left, Math.Max(0, active.AbsorbLeft));
                if (soak > 0)
                {
                    active.AbsorbLeft -= soak;
                    left -= soak;
                    soaked += soak;
                    _world.Absorbed(attacker, bearer, active, soak);
                }
                if (active.AbsorbLeft <= 0) End(bearer, set, active, StatusEndReasons.Depleted);
            }

            if (left > 0)
            {
                var hp = _world.HpOf(bearer);
                var now = _world.NowMs;
                for (var i = 0; i < list.Count && hp > 0 && left >= hp; i++)
                {
                    var active = list[i];
                    if (active.Status.OnLethal.Count == 0 || !set.Contains(active) || set.LethalCooldownLeftMs(active.Id, now) > 0) continue;
                    set.StartLethalCooldown(active.Id, now, active.Status.Def.LethalCooldownMs);
                    left = hp - 1;
                    prevented = active;
                    break;
                }
            }

            list.Clear();
            _statusPool.Push(list);
            return new DamageIntake(left, soaked, sent, false, prevented);
        }

        /// <summary>
        /// A death was prevented (<see cref="DamageIntake.Prevented"/>) and the world left <paramref name="bearer"/> at 1 HP: announces it
        /// (<see cref="IEffectWorld.DeathPrevented"/>) and runs the status's <c>on_lethal</c> on the bearer, with the bearer as caster and the
        /// level the status was applied at. The effects run even if the status itself ended meanwhile.
        /// </summary>
        public void RunLethal(long attacker, long bearer, ActiveStatus status)
        {
            if (status == null) throw new ArgumentNullException(nameof(status));
            var set = _world.StatusesOf(bearer, false);
            var now = _world.NowMs;
            _world.DeathPrevented(attacker, bearer, status, now + (set?.LethalCooldownLeftMs(status.Id, now) ?? 0));
            var effects = status.Status.OnLethal;
            var outer = _running;
            _running = status;
            for (var i = 0; i < effects.Count; i++)
            {
                if (!TryTarget(bearer, out var self)) break;
                RunOne(effects[i], self, bearer, null, self.Cell, status.Level, true, 1);
            }
            _running = outer;
        }

        /// <summary>
        /// <paramref name="bearer"/> just lost HP and lives (T-1003): every status of it with <c>breaks_on_damage</c> ends (<c>broken</c>), in
        /// application order, except the one whose own effect list dealt the damage (its <c>on_apply</c>, <c>on_tick</c>, <c>on_lethal</c> or
        /// <c>on_struck</c> is running). The world calls it where it applies damage, only when HP went down: a miss, and a hit that
        /// <c>immune</c>, an <c>absorb</c> pool or a full <c>redirect</c> took whole, break nothing.
        /// </summary>
        public void BreakOnDamage(long bearer)
        {
            var set = _world.StatusesOf(bearer, false);
            if (set == null || !set.BreaksOnDamage) return;
            var list = _statusPool.Count > 0 ? _statusPool.Pop() : new List<ActiveStatus>();
            set.CopyTo(list);
            for (var i = 0; i < list.Count; i++)
            {
                var active = list[i];
                if (active.Status.Def.BreaksOnDamage && !ReferenceEquals(active, _running)) End(bearer, set, active, StatusEndReasons.Broken);
            }
            list.Clear();
            _statusPool.Push(list);
        }

        /// <summary>
        /// A hit by <paramref name="attacker"/> landed on <paramref name="bearer"/> (an attack: not a status tick, not redirected damage) and the
        /// bearer lives: every <c>on_struck</c> of its statuses, in application order, runs on the attacker if it stands within the status's
        /// <c>struck_range</c>, with the bearer as caster and the level the status was applied at. Stops when either of them is dead or gone.
        /// </summary>
        public void RunStruck(long attacker, long bearer)
        {
            if (attacker == bearer) return;
            var set = _world.StatusesOf(bearer, false);
            if (set == null || !set.Strikes) return;
            var list = _statusPool.Count > 0 ? _statusPool.Pop() : new List<ActiveStatus>();
            set.CopyTo(list);
            for (var i = 0; i < list.Count; i++)
            {
                var active = list[i];
                var effects = active.Status.OnStruck;
                if (effects.Count == 0 || !set.Contains(active)) continue;
                var alive = true;
                var outer = _running;
                _running = active;
                for (var e = 0; e < effects.Count; e++)
                {
                    if (!TryTarget(bearer, out var self) || !TryTarget(attacker, out var foe))
                    {
                        alive = false;
                        break;
                    }
                    if (self.DistanceTo(foe) > active.Status.Def.StruckRange) break;
                    RunOne(effects[e], self, attacker, null, self.Cell, active.Level, true, 1);
                }
                _running = outer;
                if (!alive) break;
            }
            list.Clear();
            _statusPool.Push(list);
        }

        /// <summary>
        /// Runs the effects of a fired <paramref name="trigger"/> (T-1006) for its <paramref name="owner"/>, the caster, on
        /// <paramref name="target"/> (an entity id: the owner itself, the event's other party or a party member), at <paramref name="level"/>
        /// (the learned level of the passive skill, or the level its status was applied with). They run as status effects: damage always lands,
        /// is <c>status</c> damage and triggers no <c>on_struck</c>. Their formulas see <paramref name="eventAmount"/> as <c>event_amount</c>
        /// and <paramref name="eventSpCost"/> as <c>event_sp_cost</c>. A status's trigger counts as that status's own list, so its damage does
        /// not break it. Stops when the owner is dead or gone.
        /// </summary>
        public void RunTrigger(CompiledTrigger trigger, in EffectActor owner, long target, int level, double eventAmount, double eventSpCost)
        {
            if (trigger == null) throw new ArgumentNullException(nameof(trigger));
            if (!owner.IsSet) throw new ArgumentException("The owner has no stats.", nameof(owner));
            var outerAmount = _eventAmount;
            var outerCost = _eventSpCost;
            var outer = _running;
            _eventAmount = eventAmount;
            _eventSpCost = eventSpCost;
            if (trigger.FromStatus) _running = _world.StatusesOf(owner.Id, false)?.Find(trigger.SourceId) ?? outer;
            try
            {
                var effects = trigger.Effects;
                for (var i = 0; i < effects.Count; i++)
                {
                    if (!TryTarget(owner.Id, out var self)) break;
                    RunOne(effects[i], self, target, null, self.Cell, level, true, 1);
                }
            }
            finally
            {
                _eventAmount = outerAmount;
                _eventSpCost = outerCost;
                _running = outer;
            }
        }

        /// <summary>
        /// Holds <paramref name="status"/> on <paramref name="target"/> for an aura of <paramref name="bearer"/> (T-1007) at
        /// <paramref name="level"/>: no chance, no duration, the bearer as its applier. A status that was not there starts (its
        /// <c>on_apply</c> runs once; <see cref="StatusChange.Applied"/>). One that was there, held by another bearer or at another level, or
        /// timed, is taken over without ending: its modifiers are worked out again with the new bearer's numbers and level
        /// (<see cref="StatusChange.Refreshed"/>; no other <c>on_apply</c> effect runs again). False when the target is dead, gone or cannot
        /// have statuses. With <paramref name="stacks"/> above 0 (T-1023) the status is held at that many stacks (within its <c>max_stacks</c>): its
        /// <c>modify_stat</c> effects count once per stack, as for a timed status that stacked.
        /// </summary>
        public bool Hold(CompiledStatus status, in EffectActor bearer, long target, int level, int stacks = 0)
        {
            if (status == null) throw new ArgumentNullException(nameof(status));
            if (!bearer.IsSet) throw new ArgumentException("The bearer has no stats.", nameof(bearer));
            if (!TryTarget(target, out var onto)) return false;
            var set = _world.StatusesOf(onto.Id, true);
            if (set == null) return false;
            var active = set.Hold(status, bearer, level, _world.NowMs, out var change, stacks);
            if (change != StatusChange.Applied) onto.Stats.Modifiers.RemoveBySource(status.ModifierSource);   // the last holder's numbers, or the last count's
            Fill(bearer, onto, level);
            if (status.Absorb != null)
            {
                long pool = Amount(status.Absorb.Evaluate(_formula));
                active.AbsorbLeft = change == StatusChange.Applied ? pool : Math.Max(active.AbsorbLeft, pool);
            }
            if (status.Redirect != null)
            {
                var share = status.Redirect.Evaluate(_formula);
                active.RedirectShare = double.IsNaN(share) ? 0 : Math.Min(1, Math.Max(0, share));
            }
            _world.StatusStarted(bearer.Id, onto.Id, active, change);
            var onApply = status.OnApply;
            var outer = _running;
            _running = active;
            for (var i = 0; i < onApply.Count; i++)
            {
                if (onApply[i] is CompiledModifyStat modify)
                {
                    for (var s = 0; s < active.Stacks; s++)   // one stack unless a timed status with stacks was taken over
                    {
                        Fill(bearer, onto, level);
                        onto.Stats.Modifiers.Add(status.ModifierSource, modify.Modifier, _formula);
                    }
                }
                else if (change == StatusChange.Applied)
                {
                    RunOne(onApply[i], bearer, onto.Id, null, bearer.Cell, level, false, 1);
                }
            }
            _running = outer;
            return true;
        }

        /// <summary>
        /// Ends the status <paramref name="statusId"/> an aura holds on <paramref name="target"/> (T-1007), with the reason
        /// <c>aura_ended</c>. Nothing, and false, when the target has no such status or nothing holds it (a timed one stays).
        /// </summary>
        public bool Release(long target, string statusId)
        {
            var set = _world.StatusesOf(target, false);
            if (set == null || set.IsEmpty) return false;
            var active = set.Find(statusId);
            if (active == null || !active.Held) return false;
            End(target, set, active, StatusEndReasons.AuraEnded);
            return true;
        }

        /// <summary>
        /// Runs one effect list of a ground zone (T-1008: its <c>on_enter</c> or <c>on_tick</c>) for the zone's <paramref name="caster"/> on
        /// the entity <paramref name="target"/>, at the skill level the zone was placed with. They run as status effects: damage always lands,
        /// is <c>status</c> damage and triggers no <c>on_struck</c>. <paramref name="center"/> is the zone's cell: a knockback pushes away
        /// from it and a pull draws toward it. Whether and on whom the zone acts is not decided here (the world's ground zone system).
        /// </summary>
        public void RunZone(IReadOnlyList<CompiledEffect> effects, in EffectActor caster, long target, GridCell center, int level)
        {
            if (effects == null) throw new ArgumentNullException(nameof(effects));
            if (!caster.IsSet) throw new ArgumentException("The caster has no stats.", nameof(caster));
            for (var i = 0; i < effects.Count; i++) RunOne(effects[i], caster, target, null, center, level, true, 1);
        }

        /// <summary>
        /// Runs <paramref name="effects"/> (a ground zone's <c>on_expire</c>, T-1008) on every entity of the zone's side inside it, as an
        /// <c>area</c> of its radius around <paramref name="center"/> would: the world's area (by distance, then entity id; line of sight
        /// from the center; never a player in a safe zone for a hostile zone), all effects on one entity before the next, as
        /// <see cref="RunZone"/> runs them. No <c>AreaApplied</c> is raised: the zone's own events say it. Returns how many entities it ran on.
        /// </summary>
        public int RunZoneArea(CompiledZone zone, IReadOnlyList<CompiledEffect> effects, in EffectActor caster, GridCell center, int level)
        {
            if (zone == null) throw new ArgumentNullException(nameof(zone));
            if (effects == null) throw new ArgumentNullException(nameof(effects));
            if (!caster.IsSet) throw new ArgumentException("The caster has no stats.", nameof(caster));
            var targets = _areaPool.Count > 0 ? _areaPool.Pop() : new List<long>();
            _world.CollectArea(caster, center, zone.Radius, zone.Friendly, targets);
            var count = targets.Count;
            for (var i = 0; i < targets.Count; i++)
                for (var e = 0; e < effects.Count; e++)
                    RunOne(effects[e], caster, targets[i], null, center, level, true, 1);
            targets.Clear();
            _areaPool.Push(targets);
            return count;
        }

        private void RunOne(CompiledEffect effect, in EffectActor caster, long targetId, GridCell? cell, GridCell origin, int level, bool tick, int depth)
        {
            switch (effect)
            {
                case CompiledArea area:
                    RunArea(area, caster, targetId, cell, level, tick, depth);
                    return;
                case CompiledRandom random:
                    RunRandom(random, caster, targetId, cell, origin, level, tick, depth);
                    return;
                case CompiledChain chain:
                    RunChain(chain, caster, targetId, origin, level, tick, depth);
                    return;
                case CompiledZone zone:
                    PlaceZone(zone, caster, targetId, cell, level);
                    return;
                case CompiledPlain plain when plain.Def is TeleportEffect teleport:
                    if (string.IsNullOrEmpty(teleport.Mode)) _world.Teleport(caster.Id, teleport);
                    else Blink(caster, targetId, cell, teleport);
                    return;
                case CompiledPlain plain when plain.Def is SummonEffect summon:
                    _world.Summon(caster.Id, summon, cell ?? (TryTarget(targetId, out var near) ? near.Cell : caster.Cell));
                    return;
                case CompiledPlain plain when plain.Def is OpenServiceEffect service:
                    _world.OpenService(caster.Id, service.Service);   // T-1022: the caster's own, whatever the skill aimed at
                    return;
            }

            if (effect is CompiledPlain raise && raise.Def is ReviveEffect revive)
            {
                // T-1019: the one entity effect that needs a dead target, and only a player (a monster's death is the spawner's).
                if (targetId != 0 && _world.TryGetActor(targetId, out var fallen) && fallen.Dead && fallen.Player)
                    _world.Revive(caster.Id, fallen.Id, Math.Min(100, Math.Max(1, revive.HpPercent)));
                return;
            }

            if (!TryTarget(targetId, out var target)) return;   // entity effects need a living target
            switch (effect)
            {
                case CompiledDamage damage:
                    Damage(caster, target, damage, level, tick);
                    break;
                case CompiledAmount amount when amount.Def is HealEffect:
                    Fill(caster, target, level, amount.StacksOf);
                    _world.Heal(caster.Id, target.Id, Amount(amount.Amount.Evaluate(_formula) * _itemPower
                        * caster.Stats.GetMultiplier(HealPowerStat) * target.Stats.GetMultiplier(HealTakenStat)));
                    break;
                case CompiledAmount amount:
                    Fill(caster, target, level, amount.StacksOf);
                    _world.RestoreSp(caster.Id, target.Id, Amount(amount.Amount.Evaluate(_formula) * _itemPower));
                    break;
                case CompiledApplyStatus apply:
                    Apply(apply, caster, target, level, depth);
                    break;
                case CompiledPlain plain when plain.Def is RemoveStatusEffect remove:
                    Remove(target.Id, remove);
                    break;
                case CompiledPlain plain when plain.Def is ResetStatsEffect:
                    _world.ResetStats(caster.Id, target.Id);
                    break;
                case CompiledPlain plain when plain.Def is ResetSkillsEffect:
                    _world.ResetSkills(caster.Id, target.Id);
                    break;
                case CompiledPlain plain when plain.Def is KnockbackEffect knockback:
                    Knockback(caster, target, origin, knockback.Cells);
                    break;
                case CompiledPlain plain when plain.Def is PullEffect pull:
                    Pull(caster, target, origin, pull.Cells);
                    break;
                case CompiledPlain plain when plain.Def is InterruptEffect:
                    _world.Interrupt(caster.Id, target.Id);
                    break;
                case CompiledTaunt taunt:
                    Taunt(taunt, caster, target, level);
                    break;
                case CompiledReduceCooldown reduce:
                    ReduceCooldown(reduce, caster, target, level);
                    break;
                // modify_stat outside a status's on_apply is refused at load (EffectSupport); nothing to do here.
            }
        }

        private bool TryTarget(long id, out EffectActor target)
        {
            if (id != 0 && _world.TryGetActor(id, out target) && !target.Dead) return true;
            target = default;
            return false;
        }

        private void RunArea(CompiledArea area, in EffectActor caster, long targetId, GridCell? cell, int level, bool tick, int depth)
        {
            var center = cell ?? (_world.TryGetActor(targetId, out var t) ? t.Cell : caster.Cell);
            var targets = _areaPool.Count > 0 ? _areaPool.Pop() : new List<long>();
            _world.CollectArea(caster, center, Math.Max(0, area.Radius), area.Friendly, targets);
            for (var i = 0; i < targets.Count; i++)
                for (var c = 0; c < area.Children.Count; c++)
                    RunOne(area.Children[c], caster, targets[i], null, center, level, tick, depth);
            _world.AreaApplied(caster.Id, center, area.Radius, targets.Count);
            targets.Clear();
            _areaPool.Push(targets);
        }

        /// <summary>
        /// <c>random</c> (T-1008): one draw below the sum of the weights picks the choice (the first whose running sum is above the draw);
        /// its children run where the <c>random</c> stands. Always exactly one draw.
        /// </summary>
        private void RunRandom(CompiledRandom random, in EffectActor caster, long targetId, GridCell? cell, GridCell origin, int level, bool tick, int depth)
        {
            if (random.TotalWeight <= 0) return;   // validated content has weights of at least 1
            var roll = _random.Next(random.TotalWeight);
            var weights = random.Weights;
            var pick = 0;
            for (; pick < weights.Count - 1; pick++)
            {
                if (roll < weights[pick]) break;
                roll -= weights[pick];
            }
            var children = random.Choices[pick];
            for (var c = 0; c < children.Count; c++) RunOne(children[c], caster, targetId, cell, origin, level, tick, depth);
        }

        /// <summary>
        /// <c>chain</c> (T-1008). The first link is the target, which must be alive; the chain's side is that target's side relative to the
        /// caster. Each jump asks the world for the area of <c>range</c> cells around the entity hit last (by distance from it, then entity
        /// id; in line of sight of it; never a player in a safe zone for a hostile chain) and takes the first entity this chain has not
        /// reached. A knockback or a pull among the children goes by the caster's cell for the first link and by the cell of the link before
        /// for the others. Draws no random number of its own.
        /// </summary>
        private void RunChain(CompiledChain chain, in EffectActor caster, long targetId, GridCell origin, int level, bool tick, int depth)
        {
            if (!TryTarget(targetId, out var link)) return;
            var friendly = link.Side == caster.Side;   // T-1026: by side, so a chain never jumps to the other team's as to its own
            var reached = _areaPool.Count > 0 ? _areaPool.Pop() : new List<long>();
            var near = _areaPool.Count > 0 ? _areaPool.Pop() : new List<long>();
            var outer = _scale;
            var scale = 1.0;
            var children = chain.Children;
            var from = origin;
            try
            {
                for (var jump = 0; ; jump++)
                {
                    var at = link.Cell;   // before its children run: a dead or moved link still passes the chain on from where it stood
                    reached.Add(link.Id);
                    _scale = scale;
                    for (var c = 0; c < children.Count; c++) RunOne(children[c], caster, link.Id, null, from, level, tick, depth);
                    if (jump >= chain.Jumps) break;
                    _world.CollectArea(caster, at, chain.Range, friendly, near);
                    var next = 0L;
                    for (var i = 0; i < near.Count && next == 0; i++)
                        if (!reached.Contains(near[i])) next = near[i];
                    if (next == 0 || !TryTarget(next, out link)) break;
                    from = at;
                    if (chain.NoFalloff) continue;
                    Fill(caster, link, level);
                    var falloff = chain.Falloff.Evaluate(_formula);
                    scale *= double.IsNaN(falloff) || falloff < 0 ? 0 : falloff;
                }
            }
            finally
            {
                _scale = outer;
                reached.Clear();
                near.Clear();
                _areaPool.Push(reached);
                _areaPool.Push(near);
            }
        }

        /// <summary>
        /// <c>zone</c> (T-1008): around the ground cell, else the target's cell, else the caster's, as an <c>area</c> takes its center. The
        /// duration is decided here (the caster's variables and <c>level</c>; below 1 nothing is placed); everything else is the world's.
        /// </summary>
        private void PlaceZone(CompiledZone zone, in EffectActor caster, long targetId, GridCell? cell, int level)
        {
            var center = cell ?? (_world.TryGetActor(targetId, out var t) ? t.Cell : caster.Cell);
            Fill(caster, default, level);
            var duration = Math.Floor(zone.DurationMs.Evaluate(_formula) + FloorTolerance);
            if (!(duration >= 1)) return;
            _world.PlaceZone(caster, zone, center, level, (long)Math.Min(duration, long.MaxValue / 4));
        }

        private void Damage(in EffectActor caster, in EffectActor target, CompiledDamage damage, int level, bool tick)
        {
            var a = _attack;
            a.Attacker = caster.Stats;
            a.Defender = target.Stats;
            a.WeaponAtk = caster.WeaponAtk;
            a.Refine = caster.Refine;
            a.AttackerElement = caster.AttackElement;
            a.Effect = damage.Damage;
            a.SkillLevel = level;
            a.DefenderElement = target.DefenseElement;
            a.DefenderRace = target.Race;
            a.DefenderSize = target.Size;
            a.AlwaysHits = tick;
            a.AttackerHpPercent = caster.HpPercent;
            a.DefenderHpPercent = target.HpPercent;
            a.Distance = caster.DistanceTo(target);
            a.CarriedWeight = caster.CarriedWeight;
            a.AttackerStacks = StacksOn(caster.Id, damage.StacksOf);
            a.DefenderStacks = StacksOn(target.Id, damage.StacksOf);
            a.EventAmount = _eventAmount;
            a.EventSpCost = _eventSpCost;
            a.Scale = _scale;
            var result = _resolver.Resolve(a);
            if (damage.Damage.Amount != null && result.Damage <= 0) return;   // a fixed amount of nothing (T-1006): no hit at all
            var scale = _scale;
            var itemPower = _itemPower;
            _scale = 1;   // what the hit sets off (on_struck, on_lethal) is not the chain's own damage
            _itemPower = 1;   // nor the item's own healing (T-1009)
            var lost = _world.Damage(caster, target.Id, result, tick);
            _scale = scale;
            _itemPower = itemPower;

            // Leech (T-1003): a share of the HP the target really lost, to the caster (in a tick: the applier, if the world still has it alive).
            var compiled = damage.Damage;
            if (lost <= 0 || caster.Id == target.Id || (compiled.LeechHp == null && compiled.LeechSp == null)) return;
            Fill(caster, target, level, damage.StacksOf);   // after the hit: the reactions it set off used the shared context
            var hp = compiled.LeechHp == null ? 0 : Amount(lost * compiled.LeechHp.Evaluate(_formula));
            var sp = compiled.LeechSp == null ? 0 : Amount(lost * compiled.LeechSp.Evaluate(_formula));
            if (hp > 0) _world.Heal(caster.Id, caster.Id, hp);
            if (sp > 0) _world.RestoreSp(caster.Id, caster.Id, sp);
        }

        /// <summary><c>taunt</c> (T-1004): the duration is decided here; whom it may hold, and whether it resists, is the world's.</summary>
        private void Taunt(CompiledTaunt taunt, in EffectActor caster, in EffectActor target, int level)
        {
            if (caster.Id == target.Id) return;
            Fill(caster, target, level);
            var duration = Math.Floor(taunt.DurationMs.Evaluate(_formula) + FloorTolerance);
            if (!(duration >= 1)) return;
            _world.Taunt(caster.Id, target.Id, (long)Math.Min(duration, long.MaxValue / 4));
        }

        /// <summary><c>reduce_cooldown</c> (T-1006): the amounts are decided here; whose cooldowns there are to shorten is the world's.</summary>
        private void ReduceCooldown(CompiledReduceCooldown reduce, in EffectActor caster, in EffectActor target, int level)
        {
            Fill(caster, target, level);
            var ms = Math.Floor(reduce.Ms.Evaluate(_formula) + FloorTolerance);
            if (double.IsNaN(ms) || ms < 0) ms = 0;
            var percent = reduce.Percent.Evaluate(_formula);
            percent = double.IsNaN(percent) ? 0 : Math.Min(SkillCooldowns.WholePercent, Math.Max(0, percent));
            if (ms <= 0 && percent <= 0) return;
            _world.ReduceCooldown(caster.Id, target.Id, reduce.SkillId, (long)Math.Min(ms, long.MaxValue / 4), percent);
        }

        /// <summary>The stacks <paramref name="id"/> has of <paramref name="statusId"/> now; 0 without a status id, the entity or the status.</summary>
        private int StacksOn(long id, string? statusId)
        {
            if (statusId == null) return 0;
            return _world.StatusesOf(id, false)?.Find(statusId)?.Stacks ?? 0;
        }

        private void Apply(CompiledApplyStatus apply, in EffectActor caster, in EffectActor target, int level, int depth)
        {
            if (depth >= MaxDepth || !_library.TryGetStatus(apply.StatusId, out var status)) return;
            Fill(caster, target, level);
            var chance = apply.Chance.Evaluate(_formula);
            if (!(chance > 0)) return;
            if (chance < 1 && _random.NextDouble() >= chance) return;
            var duration = Math.Floor(apply.DurationMs.Evaluate(_formula) + FloorTolerance);
            if (!(duration >= 1)) return;
            var set = _world.StatusesOf(target.Id, true);
            if (set == null) return;
            if (set.Find(status.Id) is { Held: true }) return;   // an aura holds it (T-1007): it is there already, and has no timer to refresh
            var active = set.Apply(status, caster, level, _world.NowMs, (long)Math.Min(duration, long.MaxValue / 4), out var change);
            if (status.Absorb != null)
            {
                // The pool: set by the first application, raised by each new stack, topped up (never lowered) by a refresh.
                long pool = Amount(status.Absorb.Evaluate(_formula));
                active.AbsorbLeft = change == StatusChange.Applied ? pool
                    : change == StatusChange.Stacked ? active.AbsorbLeft + pool
                    : Math.Max(active.AbsorbLeft, pool);
            }
            if (status.Redirect != null)
            {
                var share = status.Redirect.Evaluate(_formula);
                active.RedirectShare = double.IsNaN(share) ? 0 : Math.Min(1, Math.Max(0, share));
            }
            _world.StatusStarted(caster.Id, target.Id, active, change);
            if (change == StatusChange.Refreshed) return;
            var onApply = status.OnApply;
            var outer = _running;
            var scale = _scale;
            var itemPower = _itemPower;
            _running = active;
            _scale = 1;   // a status applied by a chain runs its own list at full strength
            _itemPower = 1;   // and one applied by a consumable heals by its own numbers (T-1009)
            for (var i = 0; i < onApply.Count; i++)
            {
                if (onApply[i] is CompiledModifyStat modify)
                {
                    Fill(caster, target, level);
                    target.Stats.Modifiers.Add(status.ModifierSource, modify.Modifier, _formula);
                }
                else
                {
                    RunOne(onApply[i], caster, target.Id, null, caster.Cell, level, false, depth + 1);
                }
            }
            _running = outer;
            _scale = scale;
            _itemPower = itemPower;
        }

        private void Remove(long bearer, RemoveStatusEffect remove)
        {
            var set = _world.StatusesOf(bearer, false);
            if (set == null || set.IsEmpty) return;
            var list = _statusPool.Count > 0 ? _statusPool.Pop() : new List<ActiveStatus>();
            set.CopyTo(list);
            if (remove.MaxCount is int max)
            {
                // At most max_count (T-1003), the newest first: the set is in application order, so from its end.
                for (var i = list.Count - 1; i >= 0 && max > 0; i--)
                {
                    if (list[i].Held || !Matches(list[i].Status.Def, remove) || !set.Contains(list[i])) continue;   // an aura's status stays (T-1007)
                    End(bearer, set, list[i], StatusEndReasons.Removed);
                    max--;
                }
            }
            else
            {
                for (var i = 0; i < list.Count; i++)
                    if (!list[i].Held && Matches(list[i].Status.Def, remove)) End(bearer, set, list[i], StatusEndReasons.Removed);
            }
            list.Clear();
            _statusPool.Push(list);
        }

        /// <summary>
        /// Named by id or tag (with neither list, the <c>debuff</c> filter alone names every buff or every debuff), and of the kind the
        /// <c>debuff</c> filter asks for (T-1003).
        /// </summary>
        private static bool Matches(StatusDef status, RemoveStatusEffect remove)
        {
            if (remove.Debuff is bool debuff && debuff != status.Debuff) return false;
            if (remove.StatusIds.Count == 0 && remove.Tags.Count == 0) return remove.Debuff.HasValue;
            for (var i = 0; i < remove.StatusIds.Count; i++)
                if (string.Equals(remove.StatusIds[i], status.Id, StringComparison.Ordinal)) return true;
            for (var i = 0; i < remove.Tags.Count; i++)
                for (var j = 0; j < status.Tags.Count; j++)
                    if (string.Equals(remove.Tags[i], status.Tags[j], StringComparison.Ordinal)) return true;
            return false;
        }

        private void End(long bearer, StatusSet set, ActiveStatus active, string? reason)
        {
            if (!set.Remove(active)) return;
            if (_world.TryGetActor(bearer, out var self)) self.Stats.Modifiers.RemoveBySource(active.Status.ModifierSource);
            _world.StatusEnded(bearer, active, reason);
        }

        private void Knockback(in EffectActor caster, in EffectActor target, GridCell origin, int cells)
        {
            var grid = _world.Grid;
            if (grid == null || cells <= 0) return;
            var to = ForcedMove.Push(grid, origin, target.Cell, caster.Facing, cells);
            if (to.X != target.Cell.X || to.Y != target.Cell.Y) _world.Knockback(caster.Id, target.Id, target.Cell, to);
        }

        /// <summary><c>pull</c> (T-1005): toward <paramref name="origin"/> (the caster's cell, or the area's center); never the caster itself.</summary>
        private void Pull(in EffectActor caster, in EffectActor target, GridCell origin, int cells)
        {
            var grid = _world.Grid;
            if (grid == null || cells <= 0 || caster.Id == target.Id) return;
            // T-1043: drawn to a body's edge, not into it. The origin is the puller's own cell when it pulls to itself (else a cell: a zone's, an area's).
            var bodies = target.HitRadius + (origin.X == caster.Cell.X && origin.Y == caster.Cell.Y ? caster.HitRadius : 0);
            var to = ForcedMove.Pull(grid, origin, target.Cell, cells, bodies + 1);
            if (to.X != target.Cell.X || to.Y != target.Cell.Y) _world.Pull(caster.Id, target.Id, target.Cell, to);
        }

        /// <summary>
        /// A <c>teleport</c> with a <c>mode</c> (T-1005). <c>behind_target</c> needs a living entity target other than the caster; <c>away</c>
        /// goes by that target's cell, else the ground cell, else the caster's facing.
        /// </summary>
        private void Blink(in EffectActor caster, long targetId, GridCell? cell, TeleportEffect teleport)
        {
            var grid = _world.Grid;
            if (grid == null) return;
            var aimed = TryTarget(targetId, out var target) && target.Id != caster.Id;
            GridCell to;
            if (string.Equals(teleport.Mode, TeleportModes.BehindTarget, StringComparison.Ordinal))
            {
                if (!aimed || !(ForcedMove.Behind(grid, caster.Cell, target.Cell, caster.Facing) is GridCell behind)) return;
                to = behind;
            }
            else if (string.Equals(teleport.Mode, TeleportModes.Away, StringComparison.Ordinal))
            {
                if (teleport.Cells <= 0) return;
                to = ForcedMove.Away(grid, aimed ? target.Cell : cell, caster.Cell, caster.Facing, teleport.Cells);
            }
            else
            {
                return;   // an unknown mode is a load error (the vocabulary rule)
            }
            if (to.X != caster.Cell.X || to.Y != caster.Cell.Y) _world.Blink(caster.Id, caster.Cell, to);
        }

        private void Fill(in EffectActor caster, in EffectActor target, int level, string? stacksOf = null)
        {
            var f = _formula;
            f.Clear();
            caster.Stats.WriteTo(f, asTarget: false);
            if (target.IsSet) target.Stats.WriteTo(f, asTarget: true);
            f[WeaponAtkSlot] = caster.WeaponAtk;
            f[RefineSlot] = caster.Refine;
            f[LevelSlot] = level;
            f[HpPercentSlot] = caster.HpPercent;
            f[CarriedWeightSlot] = caster.CarriedWeight;
            f[EventAmountSlot] = _eventAmount;
            f[EventSpCostSlot] = _eventSpCost;
            if (stacksOf != null)
            {
                f[StacksSlot] = StacksOn(caster.Id, stacksOf);
                f[TargetStacksSlot] = StacksOn(target.Id, stacksOf);
            }
            if (!target.IsSet) return;
            f[TargetHpPercentSlot] = target.HpPercent;
            f[DistanceSlot] = caster.DistanceTo(target);
        }

        private static int Amount(double value)
        {
            if (double.IsNaN(value) || value <= 0) return 0;
            return (int)Math.Min(int.MaxValue, Math.Floor(value + FloorTolerance));
        }
    }

    /// <summary>
    /// Where a forced move ends: <c>knockback</c>, <c>pull</c> and a <c>teleport</c> with a <c>mode</c> (pure grid geometry, ARCHITECTURE §4 and
    /// §6.3 "Moves"). One step rule for all that go cell by cell: a step needs a walkable cell, and a diagonal step also both orthogonal neighbours
    /// (no corner cutting, as in pathfinding); the move stops before the first step that fails. Other entities never block a cell.
    /// </summary>
    public static class ForcedMove
    {
        // Going round the target from the cell behind it: behind, then 45 degrees clockwise and counter-clockwise, 90, 135, and the cell in front last.
        private static readonly int[] BehindTurns = { 0, 1, -1, 2, -2, 3, -3, 4 };

        /// <summary>
        /// <c>knockback</c>: the cell <paramref name="target"/> is pushed to, up to <paramref name="cells"/> steps away from
        /// <paramref name="origin"/> along the nearest of the 8 directions (<paramref name="facing"/> when both cells are the same).
        /// </summary>
        public static GridCell Push(MapGrid grid, GridCell origin, GridCell target, string facing, int cells)
        {
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            var direction = GridDirection.Facing(origin, target) ?? facing;
            if (!GridDirection.TryGetStep(direction, out var dx, out var dy)) return target;
            var at = target;
            for (var i = 0; i < cells; i++)
                if (!TryStep(grid, ref at, dx, dy)) break;
            return at;
        }

        /// <summary>
        /// <c>pull</c> (T-1005): the cell <paramref name="target"/> is drawn to, up to <paramref name="cells"/> steps toward
        /// <paramref name="origin"/>. Each step goes along the nearest of the 8 directions from where it then stands to the origin, so a
        /// straight or diagonal line is followed as it is and any other line bends onto one. It stops on a cell next to the origin (it never
        /// enters the origin's cell), and a target already there, or on it, stays. <paramref name="stopAt"/> (T-1043) is that distance: 1 for two
        /// bodies of one cell, more when either has a hit radius, so that a pull ends at the body's edge.
        /// </summary>
        public static GridCell Pull(MapGrid grid, GridCell origin, GridCell target, int cells, int stopAt = 1)
        {
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            var at = target;
            for (var i = 0; i < cells; i++)
            {
                if (GridDistance.Chebyshev(at, origin) <= Math.Max(1, stopAt)) break;
                if (!GridDirection.TryGetStep(GridDirection.Facing(at, origin)!, out var dx, out var dy) || !TryStep(grid, ref at, dx, dy)) break;
            }
            return at;
        }

        /// <summary>
        /// <c>teleport</c> <c>behind_target</c> (T-1005): the cell the caster arrives on, or null when it stays. "Behind" is the neighbour of
        /// <paramref name="target"/> on its far side from <paramref name="caster"/>, along the nearest of the 8 directions from the caster to the
        /// target (<paramref name="facing"/> when both stand on one cell). If that cell is not walkable the neighbours of the target are tried in
        /// this fixed order, going round it from there: 45 degrees clockwise, 45 counter-clockwise, 90 clockwise, 90 counter-clockwise, 135
        /// clockwise, 135 counter-clockwise, and last the cell in front (clockwise in the order n, ne, e, se, s, sw, w, nw). The first walkable
        /// one wins; none, or the caster's own cell, is null. It is a teleport: nothing between the two cells matters.
        /// </summary>
        public static GridCell? Behind(MapGrid grid, GridCell caster, GridCell target, string facing)
        {
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            var direction = GridDirection.IndexOf(GridDirection.Facing(caster, target) ?? facing);
            if (direction < 0) return null;
            for (var i = 0; i < BehindTurns.Length; i++)
            {
                var turned = ((direction + BehindTurns[i]) % GridDirection.Count + GridDirection.Count) % GridDirection.Count;
                var cell = new GridCell(target.X + GridDirection.StepXOf(turned), target.Y + GridDirection.StepYOf(turned));
                if (!grid.IsWalkable(cell.X, cell.Y)) continue;
                if (cell.X == caster.X && cell.Y == caster.Y) return null;
                return cell;
            }
            return null;
        }

        /// <summary>
        /// <c>teleport</c> <c>away</c> (T-1005): the cell the caster ends on, up to <paramref name="cells"/> steps from
        /// <paramref name="caster"/> straight away from <paramref name="from"/> (the target's cell or the ground cell) along the nearest of the 8
        /// directions; with no such cell, or on that very cell, opposite to <paramref name="facing"/>.
        /// </summary>
        public static GridCell Away(MapGrid grid, GridCell? from, GridCell caster, string facing, int cells)
        {
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            var direction = from.HasValue ? GridDirection.IndexOf(GridDirection.Facing(from.Value, caster) ?? string.Empty) : -1;
            if (direction < 0)
            {
                var faced = GridDirection.IndexOf(facing);
                if (faced < 0) return caster;
                direction = (faced + GridDirection.Count / 2) % GridDirection.Count;
            }
            var at = caster;
            for (var i = 0; i < cells; i++)
                if (!TryStep(grid, ref at, GridDirection.StepXOf(direction), GridDirection.StepYOf(direction))) break;
            return at;
        }

        /// <summary>One step of <paramref name="at"/> by (<paramref name="dx"/>, <paramref name="dy"/>) if the step rule allows it.</summary>
        private static bool TryStep(MapGrid grid, ref GridCell at, int dx, int dy)
        {
            var nx = at.X + dx;
            var ny = at.Y + dy;
            if (!grid.IsWalkable(nx, ny)) return false;
            if (dx != 0 && dy != 0 && (!grid.IsWalkable(at.X + dx, at.Y) || !grid.IsWalkable(at.X, at.Y + dy))) return false;
            at = new GridCell(nx, ny);
            return true;
        }
    }

    /// <summary>Where a knockback ends: <see cref="ForcedMove.Push"/> under the name it had before T-1005.</summary>
    public static class KnockbackPath
    {
        /// <summary>See <see cref="ForcedMove.Push"/>.</summary>
        public static GridCell Destination(MapGrid grid, GridCell origin, GridCell target, string facing, int cells) =>
            ForcedMove.Push(grid, origin, target, facing, cells);
    }
}
