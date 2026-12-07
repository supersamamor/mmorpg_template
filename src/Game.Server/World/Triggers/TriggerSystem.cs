using Game.Server.World.Combat;
using Game.Server.World.Effects;
using Game.Shared.Combat;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Formulas;
using Game.Shared.Progression;

namespace Game.Server.World.Triggers;

/// <summary>
/// Triggers ("procs", T-1006, ARCHITECTURE §6.3): "when X happens to its owner, run effects". A passive skill's triggers are active while a player
/// has the skill learned; a status's while its bearer has the status. This system hears what happens on the event bus only (hard rule 7: combat
/// never calls it), decides which triggers fire, and asks combat to run their effects with <see cref="TriggerFired"/>, the way a dialogue asks for
/// its effects. It owns no intents and changes no entity but <see cref="Entity.Triggers"/>.
/// </summary>
/// <remarks>
/// <para><b>Events.</b> <c>DamageDealt</c> feeds <c>hit</c>, <c>crit</c>, <c>weakness_hit</c> and <c>status_tick</c> for its source (never for
/// damage an entity deals itself) and <c>damaged</c> for its target, all only when HP was lost; <c>EntityDied</c> feeds <c>kill</c>,
/// <c>SkillUsed</c> <c>skill_used</c>, <c>SkillInterrupted</c> <c>interrupted_other</c>, and the monster AI's <c>BossPhaseChanged</c> (T-1018)
/// <c>boss_phase</c>, through <see cref="BossPhaseChanged"/>.</para>
/// <para><b>When.</b> Events are dispatched at the end of the tick that raised them (phase 4). Each handler only notes the triggers that listen
/// (the owner's list as it is at that moment). On its next tick, which comes after combat's, the system sorts what it noted and decides, and
/// combat runs the effects on the tick after that: two ticks after the event. A trigger's <c>chance</c> and <c>stacks_of</c> read the state at
/// the decision, so triggers fired by events of one tick all see the state before any of them ran.</para>
/// <para><b>Order</b> of one tick's decisions: by owner entity id; a passive skill's triggers before a status's; by skill or status id
/// (ordinal); by place in the <c>triggers</c> list; then by the order the events were raised in. Rolls are drawn in that order from the
/// instance's random source, and only for a chance strictly between 0 and 1.</para>
/// <para><b>Safety.</b> Depth 1: everything combat raises between <see cref="TriggerRunStarted"/> and <see cref="TriggerRunEnded"/> is ignored
/// here, so effects run by a trigger never fire a trigger. Caps (<c>balance.yaml</c> <c>triggers</c>): at most
/// <c>max_per_owner_per_tick</c> fire per owner and <c>max_per_instance_per_tick</c> per instance in one tick; the rest of that tick is dropped
/// in the order above (counted in <see cref="Capped"/>), without a roll and without starting a cooldown. An internal cooldown
/// (<c>cooldown_ms</c>) is per owner and trigger on this instance's tick clock: it starts when the trigger fires and is forgotten when the owner
/// leaves the instance.</para>
/// <para><b>Allocation.</b> An event whose entities have no trigger costs two entity lookups and two null checks and allocates nothing. A noted
/// trigger is a struct in a reused list; only a trigger that fires allocates (its <see cref="TriggerFired"/>).</para>
/// </remarks>
public sealed class TriggerSystem : ITickSystem, Reload.IContentReloadable
{
    private EffectLibrary _effects;
    private TriggerBalanceDef _balance;
    private readonly IPlayerProgressionStore _progressions;
    private readonly List<Candidate> _noted = new();
    private readonly Dictionary<long, List<Cooldown>> _cooldowns = new();
    private readonly List<(string SkillId, int Level)> _learned = new();
    private readonly FormulaContext _formula = new(FormulaSymbols.Default);
    private MapInstance? _instance;
    private long _nowMs;
    private int _sequence;
    private int _running;   // above 0 between TriggerRunStarted and TriggerRunEnded: those events are a trigger's own doing

    /// <summary>
    /// Creates the system for one instance over the compiled content (<paramref name="effects"/>: the skills' and statuses' triggers) and the
    /// <c>triggers</c> numbers; <paramref name="progressions"/> is the shared store it reads a player's learned skills from.
    /// </summary>
    public TriggerSystem(EffectLibrary effects, TriggerBalanceDef balance, IPlayerProgressionStore progressions)
    {
        _effects = effects ?? throw new ArgumentNullException(nameof(effects));
        _balance = Checked(balance);
        _progressions = progressions ?? throw new ArgumentNullException(nameof(progressions));
    }

    /// <summary>T-801: the new triggers and caps. The players come back right after (<c>EntityEnteredMap</c>) and get their lists from the new content.</summary>
    public void Reload(Reload.ServerContent next)
    {
        _effects = next.Combat.Effects;
        _balance = Checked(next.Balance.Triggers);
        _noted.Clear();
        _cooldowns.Clear();
    }

    /// <inheritdoc />
    public string Name => "triggers";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => [];

    /// <summary>Triggers that fired so far (a <see cref="TriggerFired"/> each).</summary>
    public long Fired { get; private set; }

    /// <summary>Triggers dropped so far because a per-tick cap was reached.</summary>
    public long Capped { get; private set; }

    /// <summary>Triggers noted from this tick's events and not decided yet.</summary>
    public int Pending => _noted.Count;

    /// <summary>Milliseconds until the trigger <paramref name="index"/> of <paramref name="sourceId"/> may fire again for <paramref name="owner"/> (0 when ready).</summary>
    public long CooldownLeftMs(EntityId owner, string sourceId, int index)
    {
        if (!_cooldowns.TryGetValue(owner.Value, out var list)) return 0;
        foreach (var c in list)
            if (c.Trigger.Index == index && string.Equals(c.Trigger.SourceId, sourceId, StringComparison.Ordinal)) return Math.Max(0, c.ReadyAtMs - _nowMs);
        return 0;
    }

    /// <summary>
    /// The trigger event <c>boss_phase</c>: <paramref name="boss"/> changed phase on this instance. Every living entity of the instance with a
    /// <c>boss_phase</c> trigger is noted, with the boss as the event's other party. The system calls it for each <c>BossPhaseChanged</c> the monster
    /// AI raises (T-1018); a test may call it directly. Call it on the instance's tick thread.
    /// </summary>
    public void BossPhaseChanged(EntityId boss)
    {
        if (_instance is null || _running > 0) return;
        var entities = _instance.Entities;
        for (var i = 0; i < entities.Count; i++)
            if (!entities[i].Dead) Note(entities[i], TriggerOn.BossPhase, boss.Value, 0, 0);
    }

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        if (!ReferenceEquals(_instance, context.Instance)) Setup(context.Instance);
        _nowMs = context.SimTimeMs;
        _running = 0;   // a run always starts and ends within one tick's events
        if (_noted.Count > 0) Decide(context);
    }

    private void Setup(MapInstance instance)
    {
        _instance = instance;
        var events = instance.Events;
        events.Subscribe<DamageDealt>(OnDamage);
        events.Subscribe<EntityDied>(OnDied);
        events.Subscribe<SkillUsed>(OnSkillUsed);
        events.Subscribe<SkillInterrupted>(OnInterrupted);
        events.Subscribe<Game.Server.World.Monsters.BossPhaseChanged>(e => BossPhaseChanged(e.Boss));   // T-1018: what raises boss_phase
        events.Subscribe<TriggerRunStarted>(_ => _running++);
        events.Subscribe<TriggerRunEnded>(_ => _running = Math.Max(0, _running - 1));
        events.Subscribe<EntityEnteredMap>(e =>
        {
            if (e.Kind == EntityKind.Player && instance.TryGetEntity(e.Entity, out var player)) Learned(player);
        });
        events.Subscribe<EntityLeftMap>(e =>
        {
            if (!instance.TryGetEntity(e.Entity, out _)) _cooldowns.Remove(e.Entity.Value);   // really gone (a same-map warp re-enters at once)
        });
        events.Subscribe<PlayerProgressed>(e =>
        {
            if (e.Change is SkillLearned && instance.TryGetEntity(e.Player, out var player)) Learned(player);
        });
        events.Subscribe<SkillsReset>(e =>
        {
            if (instance.TryGetEntity(e.Player, out var player)) Learned(player);
        });
        foreach (var player in instance.Players) Learned(player);   // players that were here before this system first ran
    }

    // ---- who has which triggers ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// Brings <see cref="Entity.Triggers"/> in line with the passive skills the player has learned now: null when none of them has a trigger.
    /// Runs when a player arrives, learns a skill or resets its skills, never per event.
    /// </summary>
    private void Learned(Entity player)
    {
        if (player.Kind != EntityKind.Player) return;
        _learned.Clear();
        var count = 0;
        if (_progressions.TryGet(player.Id, out var state))
        {
            foreach (var pair in state.Skills)
            {
                if (pair.Value < 1 || !_effects.TryGetSkill(pair.Key, out var skill) || !skill.Def.Passive || skill.Triggers.Count == 0) continue;
                _learned.Add((pair.Key, pair.Value));
                count += skill.Triggers.Count;
            }
        }
        if (count == 0)
        {
            player.Triggers = null;
            return;
        }
        _learned.Sort(static (a, b) => string.CompareOrdinal(a.SkillId, b.SkillId));
        var triggers = new CompiledTrigger[count];
        var levels = new int[count];
        var at = 0;
        foreach (var (skillId, level) in _learned)
        {
            _effects.TryGetSkill(skillId, out var skill);
            foreach (var trigger in skill.Triggers)
            {
                triggers[at] = trigger;
                levels[at++] = level;
            }
        }
        player.Triggers = new EntityTriggers(triggers, levels);
    }

    // ---- events ---------------------------------------------------------------------------------------------------------------------

    private void OnDamage(DamageDealt e)
    {
        if (_running > 0 || e.Amount <= 0) return;   // only damage that took HP; a trigger's own damage fires nothing
        var instance = _instance!;
        if (e.Source != e.Target && instance.TryGetEntity(e.Source, out var source) && HasTriggers(source))
        {
            if (string.Equals(e.Result, Game.Shared.Vocabulary.HitResults.Status, StringComparison.Ordinal))
            {
                Note(source, TriggerOn.StatusTick, e.Target.Value, e.Amount, 0);
            }
            else if (e.Result is Game.Shared.Vocabulary.HitResults.Hit or Game.Shared.Vocabulary.HitResults.Crit)
            {
                Note(source, TriggerOn.Hit, e.Target.Value, e.Amount, 0);
                if (e.Result == Game.Shared.Vocabulary.HitResults.Crit) Note(source, TriggerOn.Crit, e.Target.Value, e.Amount, 0);
                if (e.Weakness) Note(source, TriggerOn.WeaknessHit, e.Target.Value, e.Amount, 0);
            }
        }
        if (instance.TryGetEntity(e.Target, out var target) && HasTriggers(target)) Note(target, TriggerOn.Damaged, e.Source.Value, e.Amount, 0);
    }

    private void OnDied(EntityDied e)
    {
        if (_running > 0 || e.Killer is not { } killer || killer == e.Entity) return;
        if (_instance!.TryGetEntity(killer, out var owner) && HasTriggers(owner)) Note(owner, TriggerOn.Kill, e.Entity.Value, 0, 0);
    }

    private void OnSkillUsed(SkillUsed e)
    {
        if (_running > 0) return;
        if (_instance!.TryGetEntity(e.Caster, out var owner) && HasTriggers(owner))
            Note(owner, TriggerOn.SkillUsed, (e.Target ?? e.Caster).Value, 0, e.SpCost);
    }

    private void OnInterrupted(SkillInterrupted e)
    {
        if (_running > 0 || e.Source == e.Target) return;
        if (_instance!.TryGetEntity(e.Source, out var owner) && HasTriggers(owner)) Note(owner, TriggerOn.InterruptedOther, e.Target.Value, 0, 0);
    }

    /// <summary>The quick way past an entity without triggers: no learned one and no status with one (statuses timed on this map only).</summary>
    private static bool HasTriggers(Entity entity) =>
        entity.Triggers is not null || (entity.Statuses is { HasTriggers: true } set && string.Equals(set.MapId, entity.MapId, StringComparison.Ordinal));

    /// <summary>Notes every trigger of <paramref name="owner"/> that listens to <paramref name="on"/>, for the next decision.</summary>
    private void Note(Entity owner, TriggerOn on, long other, int amount, int spCost)
    {
        if (owner.Stats is null) return;
        if (owner.Triggers is { } learned && (learned.Events & (1 << (int)on)) != 0)
        {
            var triggers = learned.Triggers;
            for (var i = 0; i < triggers.Count; i++)
                if (triggers[i].On == on) _noted.Add(new Candidate(owner.Id.Value, triggers[i], learned.Levels[i], other, amount, spCost, _sequence++));
        }
        if (owner.Statuses is not { HasTriggers: true } set || !string.Equals(set.MapId, owner.MapId, StringComparison.Ordinal)) return;
        var active = set.Active;
        for (var a = 0; a < active.Count; a++)
        {
            var triggers = active[a].Status.Triggers;
            for (var i = 0; i < triggers.Count; i++)
                if (triggers[i].On == on) _noted.Add(new Candidate(owner.Id.Value, triggers[i], active[a].Level, other, amount, spCost, _sequence++));
        }
    }

    // ---- the decision ---------------------------------------------------------------------------------------------------------------

    /// <summary>Sorts what the last events noted and fires what may fire: owner alive here, caps, internal cooldown, chance; in that order.</summary>
    private void Decide(TickContext context)
    {
        var instance = context.Instance;
        _noted.Sort(CandidateOrder.Instance);
        var total = 0;
        var ofOwner = 0;
        var lastOwner = long.MinValue;
        for (var i = 0; i < _noted.Count; i++)
        {
            var c = _noted[i];
            if (!instance.TryGetEntity(new EntityId(c.Owner), out var owner) || owner.Dead || owner.Stats is not { } stats) continue;
            if (c.Owner != lastOwner)
            {
                lastOwner = c.Owner;
                ofOwner = 0;
            }
            if (total >= _balance.MaxPerInstancePerTick || ofOwner >= _balance.MaxPerOwnerPerTick)
            {
                Capped++;
                continue;
            }
            var trigger = c.Trigger;
            if (trigger.CooldownMs > 0 && !Ready(c.Owner, trigger)) continue;
            Entity? other = null;
            if (c.Other != 0 && c.Other != c.Owner) instance.TryGetEntity(new EntityId(c.Other), out other);
            if (!trigger.Always)
            {
                var stacks = trigger.StacksOf is { } of ? owner.Statuses?.Find(of)?.Stacks ?? 0 : 0;
                var otherStacks = trigger.StacksOf is { } named ? (c.Other == c.Owner ? owner : other)?.Statuses?.Find(named)?.Stacks ?? 0 : 0;
                var chance = TriggerRules.Chance(trigger, _formula, stats, other?.Stats, c.Level, owner.Vitals?.HpPercent ?? AttackContext.FullHpPercent,
                    other?.Vitals?.HpPercent ?? AttackContext.FullHpPercent, stacks, otherStacks, c.Amount, c.SpCost);
                if (!TriggerRules.Fires(chance, context.Random)) continue;
            }
            if (trigger.CooldownMs > 0) Start(c.Owner, trigger);
            total++;
            ofOwner++;
            Fired++;
            context.Publish(new TriggerFired(owner.Id, trigger.SourceId, trigger.FromStatus, trigger.Index, c.Level, c.Other == 0 ? null : new EntityId(c.Other),
                c.Amount, c.SpCost));
        }
        _noted.Clear();
        _sequence = 0;
    }

    private bool Ready(long owner, CompiledTrigger trigger)
    {
        if (!_cooldowns.TryGetValue(owner, out var list)) return true;
        for (var i = 0; i < list.Count; i++)
            if (ReferenceEquals(list[i].Trigger, trigger)) return list[i].ReadyAtMs <= _nowMs;
        return true;
    }

    private void Start(long owner, CompiledTrigger trigger)
    {
        if (!_cooldowns.TryGetValue(owner, out var list)) _cooldowns[owner] = list = new List<Cooldown>();
        var next = new Cooldown(trigger, _nowMs + trigger.CooldownMs);
        for (var i = 0; i < list.Count; i++)
        {
            if (!ReferenceEquals(list[i].Trigger, trigger)) continue;
            list[i] = next;
            return;
        }
        list.Add(next);
    }

    private static TriggerBalanceDef Checked(TriggerBalanceDef balance)
    {
        ArgumentNullException.ThrowIfNull(balance);
        if (balance.MaxPerOwnerPerTick < 1) throw new ArgumentOutOfRangeException(nameof(balance), "triggers.max_per_owner_per_tick must be at least 1.");
        if (balance.MaxPerInstancePerTick < 1) throw new ArgumentOutOfRangeException(nameof(balance), "triggers.max_per_instance_per_tick must be at least 1.");
        if (balance.PartyRange < 0) throw new ArgumentOutOfRangeException(nameof(balance), "triggers.party_range must not be negative.");
        return balance;
    }

    private readonly record struct Cooldown(CompiledTrigger Trigger, long ReadyAtMs);

    /// <summary>One trigger whose event came: who has it, at which level, and what the event carried.</summary>
    private readonly record struct Candidate(long Owner, CompiledTrigger Trigger, int Level, long Other, int Amount, int SpCost, int Sequence);

    /// <summary>The firing order: owner id, a passive skill's before a status's, source id, list order, then the order the events came in.</summary>
    private sealed class CandidateOrder : IComparer<Candidate>
    {
        public static readonly CandidateOrder Instance = new();

        public int Compare(Candidate x, Candidate y)
        {
            if (x.Owner != y.Owner) return x.Owner.CompareTo(y.Owner);
            if (x.Trigger.FromStatus != y.Trigger.FromStatus) return x.Trigger.FromStatus ? 1 : -1;
            var source = string.CompareOrdinal(x.Trigger.SourceId, y.Trigger.SourceId);
            if (source != 0) return source;
            if (x.Trigger.Index != y.Trigger.Index) return x.Trigger.Index.CompareTo(y.Trigger.Index);
            return x.Sequence.CompareTo(y.Sequence);
        }
    }
}
