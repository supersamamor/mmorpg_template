using System;
using System.Collections.Generic;
using Game.Shared.Combat;
using Game.Shared.Definitions;
using Game.Shared.Formulas;
using Game.Shared.Stats;

namespace Game.Shared.Effects
{
    /// <summary>
    /// One <see cref="EffectDef"/> with its formulas compiled (ARCHITECTURE §6.3). Built once at load by <see cref="EffectLibrary"/> and shared by
    /// every runner; immutable and thread-safe. <see cref="Def"/> is the content record; the concrete subclass carries what the runner needs.
    /// </summary>
    public abstract class CompiledEffect
    {
        private protected CompiledEffect(EffectDef def) => Def = def;

        /// <summary>The content record.</summary>
        public EffectDef Def { get; }

        /// <summary>Its <see cref="Vocabulary.EffectTypes"/> term.</summary>
        public string Type => Def.Type;

        /// <summary>
        /// Compiles one effect (and an <c>area</c>'s children). Throws <see cref="FormulaException"/> for a bad formula: validated content has none,
        /// so a throw here is a boot error, never a runtime one.
        /// </summary>
        public static CompiledEffect Compile(EffectDef def)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));
            switch (def)
            {
                case DamageEffect d: return new CompiledDamage(d);
                case HealEffect h: return new CompiledAmount(h, Formula.Compile(h.Amount), h.StacksOf);
                case RestoreSpEffect r: return new CompiledAmount(r, Formula.Compile(r.Amount), r.StacksOf);
                case ApplyStatusEffect a: return new CompiledApplyStatus(a);
                case RemoveStatusEffect r: return new CompiledPlain(r);
                case ModifyStatEffect m: return new CompiledModifyStat(m);
                case KnockbackEffect k: return new CompiledPlain(k);
                case PullEffect p: return new CompiledPlain(p);
                case TeleportEffect t: return new CompiledPlain(t);
                case SummonEffect s: return new CompiledPlain(s);
                case ResetStatsEffect r: return new CompiledPlain(r);
                case ResetSkillsEffect r: return new CompiledPlain(r);
                case InterruptEffect i: return new CompiledPlain(i);
                case ReviveEffect v: return new CompiledPlain(v);
                case OpenServiceEffect o: return new CompiledPlain(o);
                case TauntEffect t: return new CompiledTaunt(t);
                case ReduceCooldownEffect r: return new CompiledReduceCooldown(r);
                case AreaEffect a: return new CompiledArea(a, CompileList(a.Effects));
                case ZoneEffect z: return new CompiledZone(z);
                case ChainEffect c: return new CompiledChain(c);
                case RandomEffect r: return new CompiledRandom(r);
                default: throw new ArgumentException("Effect type '" + def.Type + "' has no runner.", nameof(def));
            }
        }

        /// <summary>Compiles a list of effects, keeping their order.</summary>
        public static IReadOnlyList<CompiledEffect> CompileList(IReadOnlyList<EffectDef> defs)
        {
            if (defs == null) throw new ArgumentNullException(nameof(defs));
            if (defs.Count == 0) return Array.Empty<CompiledEffect>();
            var list = new CompiledEffect[defs.Count];
            for (var i = 0; i < defs.Count; i++) list[i] = Compile(defs[i]);
            return list;
        }
    }

    /// <summary><c>damage</c>: the multiplier compiled for the resolver.</summary>
    public sealed class CompiledDamage : CompiledEffect
    {
        internal CompiledDamage(DamageEffect def) : base(def)
        {
            Damage = CompiledDamageEffect.Compile(def);
            StacksOf = string.IsNullOrEmpty(def.StacksOf) ? null : def.StacksOf;
        }

        /// <summary>What <see cref="AttackContext.Effect"/> points at.</summary>
        public CompiledDamageEffect Damage { get; }

        /// <summary>The status whose stacks the formulas see as <c>stacks</c> / <c>t_stacks</c> (T-1003), or null.</summary>
        public string? StacksOf { get; }
    }

    /// <summary><c>heal</c> or <c>restore_sp</c>: the amount formula.</summary>
    public sealed class CompiledAmount : CompiledEffect
    {
        internal CompiledAmount(EffectDef def, Formula amount, string? stacksOf) : base(def)
        {
            Amount = amount;
            StacksOf = string.IsNullOrEmpty(stacksOf) ? null : stacksOf;
        }

        /// <summary>Points restored (caster and <c>t_</c> target variables, <c>level</c>); fractions are floored, below 0 counts as 0.</summary>
        public Formula Amount { get; }

        /// <summary>The status whose stacks <see cref="Amount"/> sees as <c>stacks</c> / <c>t_stacks</c> (T-1003), or null.</summary>
        public string? StacksOf { get; }
    }

    /// <summary><c>apply_status</c>: chance and duration formulas.</summary>
    public sealed class CompiledApplyStatus : CompiledEffect
    {
        internal CompiledApplyStatus(ApplyStatusEffect def) : base(def)
        {
            StatusId = def.StatusId;
            Chance = Formula.Compile(def.Chance);
            DurationMs = Formula.Compile(def.DurationMs);
        }

        /// <summary>The status applied.</summary>
        public string StatusId { get; }

        /// <summary>Probability 0–1.</summary>
        public Formula Chance { get; }

        /// <summary>Duration in milliseconds of simulated time.</summary>
        public Formula DurationMs { get; }
    }

    /// <summary><c>taunt</c> (T-1004): the duration formula.</summary>
    public sealed class CompiledTaunt : CompiledEffect
    {
        internal CompiledTaunt(TauntEffect def) : base(def) => DurationMs = Formula.Compile(def.DurationMs);

        /// <summary>How long the taunt holds, in milliseconds of simulated time (caster and <c>t_</c> target variables, <c>level</c>); floored.</summary>
        public Formula DurationMs { get; }
    }

    /// <summary><c>reduce_cooldown</c> (T-1006): the two amount formulas.</summary>
    public sealed class CompiledReduceCooldown : CompiledEffect
    {
        internal CompiledReduceCooldown(ReduceCooldownEffect def) : base(def)
        {
            SkillId = string.IsNullOrEmpty(def.SkillId) ? null : def.SkillId;
            Ms = Formula.Compile(def.Ms);
            Percent = Formula.Compile(def.Percent);
        }

        /// <summary>The one skill it shortens, or null for every skill of the target.</summary>
        public string? SkillId { get; }

        /// <summary>Milliseconds taken off (floored, never below 0).</summary>
        public Formula Ms { get; }

        /// <summary>Percent of the time left taken off (clamped to 0..100).</summary>
        public Formula Percent { get; }
    }

    /// <summary>What a trigger listens to (T-1006): the <see cref="Vocabulary.TriggerEvents"/> terms, in their order.</summary>
    public enum TriggerOn
    {
        /// <summary><c>hit</c>.</summary>
        Hit,

        /// <summary><c>crit</c>.</summary>
        Crit,

        /// <summary><c>kill</c>.</summary>
        Kill,

        /// <summary><c>skill_used</c>.</summary>
        SkillUsed,

        /// <summary><c>status_tick</c>.</summary>
        StatusTick,

        /// <summary><c>damaged</c>.</summary>
        Damaged,

        /// <summary><c>interrupted_other</c>.</summary>
        InterruptedOther,

        /// <summary><c>weakness_hit</c>.</summary>
        WeaknessHit,

        /// <summary><c>boss_phase</c>.</summary>
        BossPhase,
    }

    /// <summary>Whom a trigger's effects run on (T-1006): the <see cref="Vocabulary.TriggerTargets"/> terms, in their order.</summary>
    public enum TriggerTarget
    {
        /// <summary><c>self</c>.</summary>
        Self,

        /// <summary><c>other</c>.</summary>
        Other,

        /// <summary><c>party</c>.</summary>
        Party,
    }

    /// <summary>
    /// One <see cref="TriggerDef"/> compiled (T-1006): its event and target as enums, its chance and its effects. It knows where it stands
    /// (<see cref="SourceId"/>, <see cref="FromStatus"/>, <see cref="Index"/>), which is the order triggers fire in and how a fired trigger is
    /// named on the event bus. Immutable and thread-safe.
    /// </summary>
    public sealed class CompiledTrigger
    {
        internal CompiledTrigger(TriggerDef def, string sourceId, bool fromStatus, int index)
        {
            Def = def ?? throw new ArgumentNullException(nameof(def));
            SourceId = sourceId;
            FromStatus = fromStatus;
            Index = index;
            On = (TriggerOn)IndexIn(Vocabulary.TriggerEvents.All, def.On, "trigger event");
            Target = (TriggerTarget)IndexIn(Vocabulary.TriggerTargets.All, def.Target, "trigger target");
            Chance = Formula.Compile(def.Chance);
            Always = Chance.Variables.Count == 0 && Chance.Evaluate(new FormulaContext(FormulaSymbols.Default)) >= 1;
            CooldownMs = Math.Max(0, def.CooldownMs);
            StacksOf = string.IsNullOrEmpty(def.StacksOf) ? null : def.StacksOf;
            Effects = CompiledEffect.CompileList(def.Effects);
        }

        /// <summary>The content record.</summary>
        public TriggerDef Def { get; }

        /// <summary>The passive skill or the status that carries it.</summary>
        public string SourceId { get; }

        /// <summary>True for a status's trigger, false for a passive skill's.</summary>
        public bool FromStatus { get; }

        /// <summary>Its place in the source's <c>triggers</c> list.</summary>
        public int Index { get; }

        /// <summary>What it listens to.</summary>
        public TriggerOn On { get; }

        /// <summary>Whom its effects run on.</summary>
        public TriggerTarget Target { get; }

        /// <summary>Probability 0–1 that it fires.</summary>
        public Formula Chance { get; }

        /// <summary>True when <see cref="Chance"/> is a constant of 1 or more: nothing to evaluate, nothing to roll.</summary>
        public bool Always { get; }

        /// <summary>Internal cooldown in ms of simulated time; 0 for none.</summary>
        public int CooldownMs { get; }

        /// <summary>The status whose stacks <see cref="Chance"/> sees as <c>stacks</c> / <c>t_stacks</c>, or null.</summary>
        public string? StacksOf { get; }

        /// <summary>The effects, run with the owner as caster.</summary>
        public IReadOnlyList<CompiledEffect> Effects { get; }

        /// <summary>Compiles the <c>triggers</c> list of a passive skill or a status; an empty list for none (shared, no allocation).</summary>
        public static IReadOnlyList<CompiledTrigger> CompileList(IReadOnlyList<TriggerDef> defs, string sourceId, bool fromStatus)
        {
            if (defs == null) throw new ArgumentNullException(nameof(defs));
            if (defs.Count == 0) return Array.Empty<CompiledTrigger>();
            var list = new CompiledTrigger[defs.Count];
            for (var i = 0; i < defs.Count; i++) list[i] = new CompiledTrigger(defs[i], sourceId, fromStatus, i);
            return list;
        }

        private static int IndexIn(Vocabulary.VocabularySet set, string term, string what)
        {
            for (var i = 0; i < set.Ordered.Count; i++)
                if (string.Equals(set.Ordered[i], term, StringComparison.Ordinal)) return i;
            throw new ArgumentException("'" + term + "' is not a " + what + ".", nameof(term));   // validated content has none (the vocabulary rule)
        }
    }

    /// <summary>Whom an aura covers (T-1007): the <see cref="Vocabulary.AuraSides"/> terms, in their order.</summary>
    public enum AuraSide
    {
        /// <summary><c>party</c>.</summary>
        Party,

        /// <summary><c>enemies</c>.</summary>
        Enemies,
    }

    /// <summary>
    /// One <see cref="AuraDef"/> compiled (T-1007): its side as an enum, and where it stands (<see cref="SourceId"/>, <see cref="FromStatus"/>,
    /// <see cref="Index"/>), which is the order a bearer's auras are worked out in. Immutable and thread-safe.
    /// </summary>
    public sealed class CompiledAura
    {
        internal CompiledAura(AuraDef def, string sourceId, bool fromStatus, int index)
        {
            Def = def ?? throw new ArgumentNullException(nameof(def));
            SourceId = sourceId;
            FromStatus = fromStatus;
            Index = index;
            Side = AuraSide.Party;
            var known = false;
            for (var i = 0; i < Vocabulary.AuraSides.All.Ordered.Count; i++)
            {
                if (!string.Equals(Vocabulary.AuraSides.All.Ordered[i], def.Side, StringComparison.Ordinal)) continue;
                Side = (AuraSide)i;
                known = true;
            }
            if (!known) throw new ArgumentException("'" + def.Side + "' is not an aura side.", nameof(def));   // validated content has none (the vocabulary rule)
            Radius = Math.Max(0, def.Radius);
            StatusId = def.StatusId;
            OnlyDebuffed = def.OnlyDebuffed;
        }

        /// <summary>The content record.</summary>
        public AuraDef Def { get; }

        /// <summary>The passive skill or the status that carries it.</summary>
        public string SourceId { get; }

        /// <summary>True for a status's aura, false for a passive skill's.</summary>
        public bool FromStatus { get; }

        /// <summary>Its place in the source's <c>auras</c> list.</summary>
        public int Index { get; }

        /// <summary>Whom it covers.</summary>
        public AuraSide Side { get; }

        /// <summary>How far it reaches from its bearer, in cells (Chebyshev).</summary>
        public int Radius { get; }

        /// <summary>The status it holds on those it covers.</summary>
        public string StatusId { get; }

        /// <summary>Only enemies that have a debuff no aura holds.</summary>
        public bool OnlyDebuffed { get; }

        /// <summary>Compiles the <c>auras</c> list of a passive skill or a status; an empty list for none (shared, no allocation).</summary>
        public static IReadOnlyList<CompiledAura> CompileList(IReadOnlyList<AuraDef> defs, string sourceId, bool fromStatus)
        {
            if (defs == null) throw new ArgumentNullException(nameof(defs));
            if (defs.Count == 0) return Array.Empty<CompiledAura>();
            var list = new CompiledAura[defs.Count];
            for (var i = 0; i < defs.Count; i++) list[i] = new CompiledAura(defs[i], sourceId, fromStatus, i);
            return list;
        }
    }

    /// <summary><c>modify_stat</c>: the modifier compiled (it goes on with the source <c>status:&lt;id&gt;</c>).</summary>
    public sealed class CompiledModifyStat : CompiledEffect
    {
        internal CompiledModifyStat(ModifyStatEffect def) : base(def) => Modifier = CompiledModifier.Compile(def.Modifier);

        /// <summary>The modifier.</summary>
        public CompiledModifier Modifier { get; }
    }

    /// <summary><c>area</c>: radius, filter and the children compiled.</summary>
    public sealed class CompiledArea : CompiledEffect
    {
        internal CompiledArea(AreaEffect def, IReadOnlyList<CompiledEffect> children) : base(def)
        {
            Radius = def.Radius;
            Friendly = def.Friendly;
            Children = children;
        }

        /// <summary>Chebyshev radius in cells.</summary>
        public int Radius { get; }

        /// <summary>True for allies, false for enemies.</summary>
        public bool Friendly { get; }

        /// <summary>Run on each entity in the square, all of them on one entity before the next.</summary>
        public IReadOnlyList<CompiledEffect> Children { get; }
    }

    /// <summary>Whom a ground zone acts on (T-1008): the <see cref="Vocabulary.GroundZoneSides"/> terms, in their order.</summary>
    public enum ZoneSide
    {
        /// <summary><c>enemies</c>.</summary>
        Enemies,

        /// <summary><c>allies</c>.</summary>
        Allies,
    }

    /// <summary>
    /// <c>zone</c> (T-1008): its side as an enum, its duration formula and its three effect lists compiled. The runner only evaluates the
    /// duration and hands the zone to the world (<see cref="IEffectWorld.PlaceZone"/>); the lists run later, when the world's ground zone
    /// system says so (<see cref="EffectRunner.RunZone"/>, <see cref="EffectRunner.RunZoneArea"/>).
    /// </summary>
    public sealed class CompiledZone : CompiledEffect
    {
        internal CompiledZone(ZoneEffect def) : base(def)
        {
            Zone = def;
            Side = ZoneSide.Enemies;
            var known = false;
            for (var i = 0; i < Vocabulary.GroundZoneSides.All.Ordered.Count; i++)
            {
                if (!string.Equals(Vocabulary.GroundZoneSides.All.Ordered[i], def.Side, StringComparison.Ordinal)) continue;
                Side = (ZoneSide)i;
                known = true;
            }
            if (!known) throw new ArgumentException("'" + def.Side + "' is not a ground zone side.", nameof(def));   // validated content has none (the vocabulary rule)
            Radius = Math.Max(0, def.Radius);
            DurationMs = Formula.Compile(def.DurationMs);
            OnEnter = CompileList(def.OnEnter);
            OnTick = CompileList(def.OnTick);
            OnExpire = CompileList(def.OnExpire);
        }

        /// <summary>The content record.</summary>
        public ZoneEffect Zone { get; }

        /// <summary>Whom it acts on, relative to its caster's side.</summary>
        public ZoneSide Side { get; }

        /// <summary>True when it acts on its caster's own side (<c>allies</c>): the <c>friendly</c> of the area it collects.</summary>
        public bool Friendly => Side == ZoneSide.Allies;

        /// <summary>Chebyshev radius in cells.</summary>
        public int Radius { get; }

        /// <summary>How long it stays once armed, in ms (caster variables, <c>level</c>); floored.</summary>
        public Formula DurationMs { get; }

        /// <summary>Run on an entity that enters the armed zone.</summary>
        public IReadOnlyList<CompiledEffect> OnEnter { get; }

        /// <summary>Run on each entity inside at an interval.</summary>
        public IReadOnlyList<CompiledEffect> OnTick { get; }

        /// <summary>Run on everybody inside when the zone's time is up.</summary>
        public IReadOnlyList<CompiledEffect> OnExpire { get; }

        /// <summary>True when <c>on_enter</c> and <c>on_tick</c> only take entities that walk or cast (<c>only_moving</c>, <c>only_casting</c>).</summary>
        public bool Filtered => Zone.OnlyMoving || Zone.OnlyCasting;
    }

    /// <summary><c>chain</c> (T-1008): the falloff formula and the children compiled.</summary>
    public sealed class CompiledChain : CompiledEffect
    {
        internal CompiledChain(ChainEffect def) : base(def)
        {
            Jumps = Math.Max(0, def.Jumps);
            Range = Math.Max(0, def.Range);
            Falloff = Formula.Compile(def.Falloff);
            NoFalloff = Falloff.Variables.Count == 0 && Falloff.Evaluate(new FormulaContext(FormulaSymbols.Default)) == 1;
            Children = CompileList(def.Effects);
        }

        /// <summary>Jumps after the first target, at most.</summary>
        public int Jumps { get; }

        /// <summary>How far a jump reaches, in cells (Chebyshev).</summary>
        public int Range { get; }

        /// <summary>What each jump multiplies the damage by.</summary>
        public Formula Falloff { get; }

        /// <summary>True when <see cref="Falloff"/> is the constant 1: nothing to evaluate.</summary>
        public bool NoFalloff { get; }

        /// <summary>Run on each entity the chain reaches.</summary>
        public IReadOnlyList<CompiledEffect> Children { get; }
    }

    /// <summary><c>random</c> (T-1008): each choice's weight and children compiled.</summary>
    public sealed class CompiledRandom : CompiledEffect
    {
        internal CompiledRandom(RandomEffect def) : base(def)
        {
            var weights = new int[def.Choices.Count];
            var choices = new IReadOnlyList<CompiledEffect>[def.Choices.Count];
            long total = 0;
            for (var i = 0; i < weights.Length; i++)
            {
                weights[i] = Math.Max(0, def.Choices[i].Weight);
                total += weights[i];
                choices[i] = CompileList(def.Choices[i].Effects);
            }
            Weights = weights;
            Choices = choices;
            TotalWeight = (int)Math.Min(int.MaxValue, total);
        }

        /// <summary>Each choice's weight, in list order.</summary>
        public IReadOnlyList<int> Weights { get; }

        /// <summary>Each choice's effects, in list order.</summary>
        public IReadOnlyList<IReadOnlyList<CompiledEffect>> Choices { get; }

        /// <summary>The sum of the weights: what one draw is taken from.</summary>
        public int TotalWeight { get; }
    }

    /// <summary>An effect with no formula (<c>remove_status</c>, <c>knockback</c>, <c>pull</c>, <c>teleport</c>, <c>summon</c>, <c>interrupt</c>, the resets): the record is enough.</summary>
    public sealed class CompiledPlain : CompiledEffect
    {
        internal CompiledPlain(EffectDef def) : base(def)
        {
        }
    }

    /// <summary>A status with its effect lists (<c>on_apply</c>, <c>on_tick</c>, <c>on_lethal</c>, <c>on_struck</c>) and its <c>absorb</c> / <c>redirect</c> formulas compiled.</summary>
    public sealed class CompiledStatus
    {
        /// <summary>Compiles <paramref name="def"/>.</summary>
        public CompiledStatus(StatusDef def)
        {
            Def = def ?? throw new ArgumentNullException(nameof(def));
            OnApply = CompiledEffect.CompileList(def.OnApply);
            OnTick = CompiledEffect.CompileList(def.OnTick);
            OnLethal = CompiledEffect.CompileList(def.OnLethal);
            OnStruck = CompiledEffect.CompileList(def.OnStruck);
            Absorb = def.Absorb == null ? null : Formula.Compile(def.Absorb);
            Redirect = def.Redirect == null ? null : Formula.Compile(def.Redirect);
            ModifierSource = "status:" + def.Id;
            Triggers = CompiledTrigger.CompileList(def.Triggers, def.Id, fromStatus: true);
            Auras = CompiledAura.CompileList(def.Auras, def.Id, fromStatus: true);
        }

        /// <summary>Its auras (T-1007): active around the bearer while the status lasts. Empty for none.</summary>
        public IReadOnlyList<CompiledAura> Auras { get; }

        /// <summary>Its triggers (T-1006): active on the bearer while the status lasts. Empty for none.</summary>
        public IReadOnlyList<CompiledTrigger> Triggers { get; }

        /// <summary>The content record.</summary>
        public StatusDef Def { get; }

        /// <summary>Its id.</summary>
        public string Id => Def.Id;

        /// <summary>Run once per stack when a stack is added; its <c>modify_stat</c> effects last until the status ends.</summary>
        public IReadOnlyList<CompiledEffect> OnApply { get; }

        /// <summary>Run once per stack every <see cref="StatusDef.TickIntervalMs"/>.</summary>
        public IReadOnlyList<CompiledEffect> OnTick { get; }

        /// <summary>Run on the bearer when damage would kill it (T-1002).</summary>
        public IReadOnlyList<CompiledEffect> OnLethal { get; }

        /// <summary>Run on an attacker whose hit landed on the bearer (T-1002).</summary>
        public IReadOnlyList<CompiledEffect> OnStruck { get; }

        /// <summary>The shield pool, evaluated when the status is applied (T-1002); null for none.</summary>
        public Formula? Absorb { get; }

        /// <summary>The share of the bearer's damage sent to the applier, evaluated when the status is applied (T-1002); null for none.</summary>
        public Formula? Redirect { get; }

        /// <summary>The modifier source of its <c>modify_stat</c> effects (ARCHITECTURE §6.1): <c>status:&lt;id&gt;</c>.</summary>
        public string ModifierSource { get; }
    }

    /// <summary>A skill with its effects and timing formulas compiled.</summary>
    public sealed class CompiledSkill
    {
        /// <summary>Compiles <paramref name="def"/>.</summary>
        public CompiledSkill(SkillDef def)
        {
            Def = def ?? throw new ArgumentNullException(nameof(def));
            Effects = CompiledEffect.CompileList(def.Effects);
            CastTimeMs = Formula.Compile(def.CastTimeMs);
            CooldownMs = Formula.Compile(def.CooldownMs);
            SpCost = Formula.Compile(def.SpCost);
            CurrencyCost = Formula.Compile(def.CurrencyCost);
            HasCurrencyCost = !CurrencyCost.TryGetConstant(out var constant) || constant >= 1;
            Triggers = CompiledTrigger.CompileList(def.Triggers, def.Id, fromStatus: false);
            Auras = CompiledAura.CompileList(def.Auras, def.Id, fromStatus: false);
        }

        /// <summary>A passive skill's auras (T-1007): active around a player while it has the skill learned. Empty for none.</summary>
        public IReadOnlyList<CompiledAura> Auras { get; }

        /// <summary>A passive skill's triggers (T-1006): active on a player while it has the skill learned. Empty for none.</summary>
        public IReadOnlyList<CompiledTrigger> Triggers { get; }

        /// <summary>The content record.</summary>
        public SkillDef Def { get; }

        /// <summary>Its id.</summary>
        public string Id => Def.Id;

        /// <summary>Effects run on the target when it resolves.</summary>
        public IReadOnlyList<CompiledEffect> Effects { get; }

        /// <summary>Cast time in ms before the caster's <c>cast_time_mod</c>.</summary>
        public Formula CastTimeMs { get; }

        /// <summary>Cooldown in ms, from the moment it resolves.</summary>
        public Formula CooldownMs { get; }

        /// <summary>SP cost (players, T-502).</summary>
        public Formula SpCost { get; }

        /// <summary>Currency cost (players, T-1009).</summary>
        public Formula CurrencyCost { get; }

        /// <summary>False when <see cref="CurrencyCost"/> is a constant below 1 (the default "0"): the skill never costs currency, so nothing is evaluated for it.</summary>
        public bool HasCurrencyCost { get; }
    }

    /// <summary>
    /// Every effect list of the content compiled once: skills, consumables and statuses. Built at boot and shared by every instance and tool;
    /// immutable after construction, so thread-safe. Unknown ids return false.
    /// </summary>
    public sealed class EffectLibrary
    {
        private readonly Dictionary<string, CompiledSkill> _skills = new Dictionary<string, CompiledSkill>(StringComparer.Ordinal);
        private readonly Dictionary<string, IReadOnlyList<CompiledEffect>> _items = new Dictionary<string, IReadOnlyList<CompiledEffect>>(StringComparer.Ordinal);
        private readonly Dictionary<string, CompiledStatus> _statuses = new Dictionary<string, CompiledStatus>(StringComparer.Ordinal);
        private readonly Dictionary<string, IReadOnlyList<CompiledEffect>> _dialogues = new Dictionary<string, IReadOnlyList<CompiledEffect>>(StringComparer.Ordinal);
        private readonly Dictionary<string, IReadOnlyList<CompiledEffect>> _questRewards = new Dictionary<string, IReadOnlyList<CompiledEffect>>(StringComparer.Ordinal);

        /// <summary>Compiles the effects of every skill, consumable, status, dialogue <c>run_effects</c> action and quest <c>status</c> reward given.</summary>
        public EffectLibrary(IEnumerable<SkillDef> skills, IEnumerable<ItemDef> items, IEnumerable<StatusDef> statuses, IEnumerable<DialogueDef>? dialogues = null,
            IEnumerable<QuestDef>? quests = null)
        {
            if (skills == null) throw new ArgumentNullException(nameof(skills));
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (statuses == null) throw new ArgumentNullException(nameof(statuses));
            foreach (var skill in skills)
            {
                var compiled = new CompiledSkill(skill);
                _skills[skill.Id] = compiled;
                for (var i = 0; i < compiled.Effects.Count; i++)   // a zone stands only directly in a skill's effects (EffectSupport)
                    HasZoneFilters |= compiled.Effects[i] is CompiledZone zone && zone.Filtered;
            }
            foreach (var item in items)
                if (item.Consumable != null) _items[item.Id] = CompiledEffect.CompileList(item.Consumable.Effects);
            foreach (var status in statuses)
            {
                var compiled = new CompiledStatus(status);
                _statuses[status.Id] = compiled;
                HasStatusAuras |= compiled.Auras.Count > 0;
            }
            if (dialogues != null) foreach (var dialogue in dialogues) CompileDialogue(dialogue);
            if (quests != null) foreach (var quest in quests) CompileQuest(quest);
        }

        /// <summary>
        /// Some skill places a ground zone with <c>only_moving</c> or <c>only_casting</c> (T-1008): when false, nobody has to keep track of who
        /// walks and who casts for the zones.
        /// </summary>
        public bool HasZoneFilters { get; }

        /// <summary>Some status carries an aura (T-1007): when false, nobody has to look at statuses for auras at all.</summary>
        public bool HasStatusAuras { get; }

        /// <summary>
        /// A quest's <c>status</c> rewards (T-602) become one <c>apply_status</c> each (chance 1, the reward's duration), keyed by <see cref="Quests.QuestRules.RewardKey"/>, so the
        /// progression host applies them through the runner like any status.
        /// </summary>
        private void CompileQuest(QuestDef quest)
        {
            for (var i = 0; i < quest.Rewards.Count; i++)
            {
                if (!(quest.Rewards[i] is StatusReward status)) continue;
                var effect = new ApplyStatusEffect
                {
                    StatusId = status.StatusId,
                    Chance = "1",
                    DurationMs = status.DurationMs.ToString(System.Globalization.CultureInfo.InvariantCulture),
                };
                _questRewards[Quests.QuestRules.RewardKey(quest.Id, i)] = CompiledEffect.CompileList(new EffectDef[] { effect });
            }
        }

        /// <summary>The compiled effects of a quest's <c>status</c> reward, by <see cref="Quests.QuestRules.RewardKey"/> (T-602).</summary>
        public bool TryGetQuestReward(string key, out IReadOnlyList<CompiledEffect> effects) => _questRewards.TryGetValue(key, out effects!);

        /// <summary>An empty library (tests that need no effects).</summary>
        public static EffectLibrary Empty { get; } =
            new EffectLibrary(Array.Empty<SkillDef>(), Array.Empty<ItemDef>(), Array.Empty<StatusDef>());

        private void CompileDialogue(DialogueDef dialogue)
        {
            foreach (var node in dialogue.Nodes)
            for (var c = 0; c < node.Value.Choices.Count; c++)
            for (var a = 0; a < node.Value.Choices[c].Actions.Count; a++)
                if (node.Value.Choices[c].Actions[a] is RunEffectsAction run)
                    _dialogues[Dialogue.DialogueActionKeys.Of(dialogue.Id, node.Key, c, a)] = CompiledEffect.CompileList(run.Effects);
        }

        /// <summary>A compiled skill.</summary>
        public bool TryGetSkill(string id, out CompiledSkill skill) => _skills.TryGetValue(id, out skill!);

        /// <summary>A consumable's compiled effects (false for an item without <c>consumable</c>).</summary>
        public bool TryGetItem(string id, out IReadOnlyList<CompiledEffect> effects) => _items.TryGetValue(id, out effects!);

        /// <summary>The compiled effects of a dialogue <c>run_effects</c> action, by <c>DialogueActionKeys.Of</c> (T-601).</summary>
        public bool TryGetDialogue(string key, out IReadOnlyList<CompiledEffect> effects) => _dialogues.TryGetValue(key, out effects!);

        /// <summary>A compiled status.</summary>
        public bool TryGetStatus(string id, out CompiledStatus status) => _statuses.TryGetValue(id, out status!);
    }
}
