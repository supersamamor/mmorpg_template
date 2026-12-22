using Game.Server.Events;
using Game.Server.World.Effects;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Formulas;
using Game.Shared.Protocol;
using Game.Shared.Skills;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Monsters;

/// <summary>What the AI currently thinks of one monster (for tests, admin and logs).</summary>
/// <param name="State">An <see cref="AiStates"/> term.</param>
/// <param name="Target">The entity it chases or attacks, or null.</param>
/// <param name="Home">Its spawn cell; wandering stays near it and giving up walks back to it.</param>
public readonly record struct MonsterAiView(string State, EntityId? Target, GridCell Home);

/// <summary>
/// The monster AI state machine (ARCHITECTURE §6.6): <c>idle</c> → <c>wander</c> near home, <c>chase</c> a target, <c>attack</c> it when in
/// range, <c>return</c> home when the target is gone or the monster is too far from home. Per-monster numbers come from
/// <see cref="MonsterDef"/> (<c>ai.aggressive</c>, <c>ai.aggro_range</c>, <c>ai.chase_range</c>, <c>attack_range</c>) and the monster's stat
/// sheet (<c>aspd</c>); shared timings from <c>balance.yaml</c> <c>ai</c>. Monsters are processed in entity id order.
/// </summary>
/// <remarks>
/// <para>The AI only decides. It walks by enqueueing <see cref="MoveTo"/> / <see cref="StopMove"/> for the movement system (they apply on
/// the next tick) and learns where moves went from the movement events; it announces attacks with <see cref="AttackRequested"/> for
/// combat (T-302) and target changes with <see cref="AggroGained"/> / <see cref="AggroLost"/>. It learns about new monsters from
/// <see cref="EntitySpawned"/> and about hits from <see cref="DamageDealt"/>. It never calls another system (hard rule 7).</para>
/// <para><b>Dormancy:</b> an <c>idle</c> or <c>wander</c> monster that no player could see (no player's AOI window of
/// <c>aoi.view_radius</c> buckets covers its bucket) does nothing: no scan, no path, no wander. Chasing, attacking and returning monsters
/// always run, so they finish what they started. Players come from <see cref="MapInstance.Players"/>, bucketed once per tick
/// (<see cref="PlayerGrid"/>), so the cost is O(players + awake monsters × nearby players), not O(entities).</para>
/// <para><b>Skills</b> (T-501): when an auto-attack is due, the monster first looks at its <c>ai.skills</c> entries in order and casts the first
/// one that is off cooldown, whose target is within the skill's <c>target.range</c> (a self skill always is; a ground skill aims at the target's
/// cell) and whose <c>chance</c> roll succeeds (a roll is drawn only for a chance strictly between 0 and 1); that cast takes the attack's place.
/// Casting: <see cref="SkillCastStarted"/> with the cast time (the skill's <c>cast_time_ms</c> at the entry's <c>level</c> × the monster's
/// <c>cast_time_mod</c>, floored), the monster stands and neither attacks nor walks, and when the time is up it raises
/// <see cref="SkillRequested"/> for combat to resolve; the cooldown (<c>cooldown_ms</c>) starts then. A cast of 0 ms requests at once. Losing the
/// target or a <c>prevents_skills</c> status drops the cast, and so does an <c>interrupt</c> effect (T-1003: combat raises <c>InterruptRequested</c>, the AI
/// answers with <c>SkillCastEnded</c> <c>interrupted</c> and <c>SkillInterrupted</c>).</para>
/// <para><b>Threat and taunt</b> (T-1004), monsters of the wild side only. A monster keeps the target it has: that rule is unchanged. Each one keeps a
/// small threat table (<see cref="ThreatSlots"/> attackers): a hit adds its damage × the attacker's <c>threat</c> stat / 100 to that attacker's
/// entry, so a hit by an attacker with <c>threat</c> 0 adds nothing. After a hit the monster turns to the living attacker whose entry is strictly
/// above its target's (<c>AggroGained</c> <c>threat</c>); with every <c>threat</c> at 0 every entry is 0 and nothing ever changes. A <c>taunt</c>
/// effect arrives as <c>TauntRequested</c>: unless the monster resists (<c>ai.taunt_resist</c>, one roll per taunt, drawn only for a chance strictly
/// between 0 and 1) it fights the taunter from its next tick (<c>AggroGained</c> <c>taunted</c>) until the time is up, whatever the table says. The
/// latest taunt that lands replaces the one before. The taunt ends early when the taunter dies, leaves the instance or stands farther from the
/// monster's home than <c>ai.chase_range</c>; then the monster goes back to the target it had before the first taunt if that one is still alive here
/// (<c>AggroGained</c> <c>taunt_ended</c>), else it keeps the taunter as an ordinary target, and the table decides again. The monster's own leash, an
/// unreachable target and the return home are as before and clear the taunt and the table. A returning monster ignores taunts as it ignores hits.
/// A running cast is not dropped by a change of target: it finishes on the entity it was started on.</para>
/// <para><b>Phases</b> (T-1018), monsters of the wild side only. A monster whose definition has <c>phases</c> is looked at on every tick it is not walking
/// home, dormant or not: when its HP is at or below the next phase's <c>at_hp_percent</c> of its max HP that phase fires, and so does every later one the
/// same HP is at or below, in list order within the tick. Firing raises <see cref="BossPhaseChanged"/> and one <see cref="SkillRequested"/> (marked
/// <c>Phase</c>) per skill of the phase, on the monster itself: no cast time, no cooldown, no chance, not dropped by a silence. From then on its
/// <c>ai.skills</c> entries whose <c>from_phase</c> is at most the number of phases fired may be cast. A phase fires once: healing back above the
/// threshold does not arm it again. Everything starts over (phases fired 0, skill cooldowns over) when the monster arrives home after giving up and
/// <c>ai.heal_on_return</c> heals it; a respawn is a new monster. No random number is drawn, and a monster without phases costs one comparison a tick.</para>
/// <para><b>Statuses:</b> a monster held by <c>prevents_move</c> sends no moves (it keeps its state and retries later), one held by
/// <c>prevents_attack</c> requests no attacks, and one held by <c>prevents_skills</c> casts nothing.</para>
/// <para>Allocation after warm-up: only the intents and events it raises, and the per-monster state when a monster spawns (the threat table is part of
/// it: two fixed arrays, never grown).</para>
/// </remarks>
public sealed class MonsterAiSystem : ITickSystem, Reload.IContentReloadable
{
    private static readonly IReadOnlyCollection<Type> Owned = [];
    private static readonly int AspdStat = StatIndex.IndexOf(DerivedStats.Aspd);
    private static readonly int CastTimeModStat = StatIndex.IndexOf(DerivedStats.CastTimeMod);
    private static readonly int ThreatStat = StatIndex.IndexOf(DerivedStats.Threat);
    private static readonly int LevelSlot = FormulaSymbols.Default.SlotOf(FormulaVariables.SkillLevel);

    /// <summary>How many attackers a monster's threat table holds (T-1004). When it is full a new attacker takes the place of the lowest entry.</summary>
    public const int ThreatSlots = 8;

    private const int PercentScale = 100;   // at_hp_percent is a percentage of the max HP

    private MonsterCatalog _catalog;
    private AiBalanceDef _ai;
    private readonly int _bucketSize;
    private readonly int _viewRadius;
    private readonly FormulaContext _formula = new(FormulaSymbols.Default);
    private readonly Dictionary<long, Brain> _byId = new();
    private readonly List<Brain> _brains = new();     // sorted by entity id
    private readonly List<Brain> _allies = new();     // the brains of players' summons
    private PlayerGrid? _players;
    private MapInstance? _instance;
    private long _tick = -1;
    private long _nowMs;

    /// <summary>Creates the AI with shared timings <paramref name="ai"/> and the AOI's bucket size and view radius (for dormancy).</summary>
    public MonsterAiSystem(MonsterCatalog catalog, AiBalanceDef ai, int bucketSize, int viewRadius)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _ai = ai ?? throw new ArgumentNullException(nameof(ai));
        Positive(ai.ThinkIntervalMs, nameof(ai.ThinkIntervalMs));
        Positive(ai.WanderPauseMinMs, nameof(ai.WanderPauseMinMs));
        Positive(ai.WanderRadius, nameof(ai.WanderRadius));
        Positive(ai.RepathIntervalMs, nameof(ai.RepathIntervalMs));
        Positive(ai.ReturnTimeoutMs, nameof(ai.ReturnTimeoutMs));
        if (ai.WanderPauseMaxMs < ai.WanderPauseMinMs)
            throw new ArgumentOutOfRangeException(nameof(ai), "WanderPauseMaxMs must not be below WanderPauseMinMs.");
        Positive(bucketSize, nameof(bucketSize));
        Positive(viewRadius, nameof(viewRadius));
        _bucketSize = bucketSize;
        _viewRadius = viewRadius;
    }

    /// <summary>Creates the AI with <c>balance.yaml</c> <c>ai</c> and <c>aoi</c>.</summary>
    public static MonsterAiSystem Create(MonsterCatalog catalog, BalanceDef balance) =>
        new(catalog, balance.Ai, balance.Aoi.BucketSize, balance.Aoi.ViewRadius);

    /// <summary>T-801: new monsters and timings. Every monster was removed before this (its brain went with its <c>EntityLeftMap</c>); the new ones get brains as they spawn.</summary>
    public void Reload(Reload.ServerContent next)
    {
        var ai = next.Balance.Ai;
        Positive(ai.ThinkIntervalMs, nameof(ai.ThinkIntervalMs));
        Positive(ai.WanderPauseMinMs, nameof(ai.WanderPauseMinMs));
        Positive(ai.WanderRadius, nameof(ai.WanderRadius));
        Positive(ai.RepathIntervalMs, nameof(ai.RepathIntervalMs));
        Positive(ai.ReturnTimeoutMs, nameof(ai.ReturnTimeoutMs));
        if (ai.WanderPauseMaxMs < ai.WanderPauseMinMs) throw new ArgumentOutOfRangeException(nameof(next), "WanderPauseMaxMs must not be below WanderPauseMinMs.");
        _catalog = next.Monsters;
        _ai = ai;
    }

    /// <inheritdoc />
    public string Name => "monster_ai";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => Owned;

    /// <summary>Monsters the AI runs.</summary>
    public int Count => _brains.Count;

    /// <summary>Monsters that ran their state machine in the last tick.</summary>
    public int AwakeCount { get; private set; }

    /// <summary>Monsters skipped as dormant in the last tick.</summary>
    public int DormantCount { get; private set; }

    /// <summary>Skill casts started so far (monster <c>ai.skills</c>).</summary>
    public long Casts { get; private set; }

    /// <summary>Aggro scans done so far (each looks only at the player buckets the aggro range touches).</summary>
    public long Scans { get; private set; }

    /// <summary>The AI's view of a monster, or false when it does not run it.</summary>
    public bool TryGetView(EntityId id, out MonsterAiView view)
    {
        if (_byId.TryGetValue(id.Value, out var brain))
        {
            view = new MonsterAiView(brain.State, brain.Target, brain.Home);
            return true;
        }
        view = default;
        return false;
    }

    /// <summary>How many of the monster's phases have fired in this fight (T-1018); 0 for none, for a monster without phases and for one the AI does not run.</summary>
    public int PhaseOf(EntityId id) => _byId.TryGetValue(id.Value, out var brain) ? brain.Phase : 0;

    /// <summary>Who holds the monster by a taunt now (T-1004), or null: for tests, admin and logs.</summary>
    public EntityId? TaunterOf(EntityId id) => _byId.TryGetValue(id.Value, out var brain) && brain.TauntHeld ? brain.Taunter : null;

    /// <summary>The threat <paramref name="attacker"/> has on monster <paramref name="id"/> (T-1004); 0 when it has none or is not in the table.</summary>
    public double ThreatOf(EntityId id, EntityId attacker) => _byId.TryGetValue(id.Value, out var brain) ? brain.ThreatOf(attacker.Value) : 0;

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        var instance = context.Instance;
        Subscribe(instance);
        _tick = context.TickNumber;
        _nowMs = context.SimTimeMs;
        if (_players is null || !ReferenceEquals(_players.Grid, instance.Grid)) _players = new PlayerGrid(instance.Grid, _bucketSize, _viewRadius);
        _players.Rebuild(instance.Players);

        var awake = 0;
        var dormant = 0;
        foreach (var brain in _brains)
        {
            if (brain.Entity.Dead) continue;   // combat owns death; the spawner removes it
            if (Think(context, brain)) awake++;
            else dormant++;
        }
        AwakeCount = awake;
        DormantCount = dormant;
    }

    /// <summary>Runs one monster for one tick; false when it was dormant.</summary>
    private bool Think(TickContext context, Brain brain)
    {
        var provoker = brain.Provoker;
        brain.Provoker = null;

        if (brain.Entity.SummonedByPlayer && brain.Entity.Owner is { } owner)
        {
            Ally(context, brain, owner, provoker);
            return true;
        }

        if (brain.State == AiStates.Return)
        {
            Return(context, brain);
            return true;
        }

        if (brain.Phase < brain.Def.Phases.Count) Phases(context, brain);

        if (brain.State is AiStates.Idle or AiStates.Wander)
        {
            if (TauntWaiting(context, brain))
            {
                // Choose (below) takes the taunter as the target.
            }
            else if (provoker is { } source && Alive(context, source, out _))
            {
                // The latest attacker, as ever, unless another attacker of this tick has more threat on it (T-1004).
                Engage(context, brain, Strongest(context, brain, source) ?? source, AggroReasons.Attacked);
                brain.ThreatDirty = false;
            }
            else
            {
                brain.ForgetThreat();   // hits it did not answer (the attacker died first) count for nothing later
                if (!_players!.IsAwake(brain.Entity.Cell)) return false;
                if (!Scan(context, brain)) Stroll(context, brain);
                if (brain.State is AiStates.Idle or AiStates.Wander) return true;
            }
        }

        Choose(context, brain);
        Pursue(context, brain);
        return true;
    }

    // ---- phases (T-1018) -------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Fires every phase whose threshold the monster's HP is at or below and that has not fired yet, in list order (the validator keeps the list
    /// descending, so the first that does not fire ends the look). Whole numbers only: HP x 100 against percent x max HP.
    /// </summary>
    private void Phases(TickContext context, Brain brain)
    {
        var entity = brain.Entity;
        if (entity.Vitals is not { MaxHp: > 0 } vitals) return;
        var phases = brain.Def.Phases;
        while (brain.Phase < phases.Count)
        {
            var phase = phases[brain.Phase];
            if ((long)vitals.Hp * PercentScale > (long)phase.AtHpPercent * vitals.MaxHp) return;
            brain.Phase++;
            context.Publish(new BossPhaseChanged(entity.Id, brain.Def.Id, brain.Phase, phase.AtHpPercent));
            for (var i = 0; i < phase.Skills.Count; i++)
                context.Publish(new SkillRequested(entity.Id, phase.Skills[i].SkillId, Math.Max(1, phase.Skills[i].Level), null, null, _nowMs, Phase: true));
        }
    }

    // ---- threat and taunt (T-1004) ---------------------------------------------------------------------------------------------------
    //
    // The rule (class remarks): the target is kept; a taunt overrides it for a time; after a hit the attacker with strictly more threat than the
    // target takes its place. With no taunt and every threat at 0 none of this changes anything.

    /// <summary>True when a taunt landed since the last think and can take hold of an idle monster; a taunt that cannot is dropped.</summary>
    private bool TauntWaiting(TickContext context, Brain brain)
    {
        if (!brain.TauntNew || brain.Taunter is not { } taunter) return false;
        if (TauntHolds(context, brain, taunter)) return true;
        brain.ForgetTaunt();
        return false;
    }

    /// <summary>The taunter is alive on this instance, the time is not up, and it stands within the monster's leash of the monster's home.</summary>
    private bool TauntHolds(TickContext context, Brain brain, EntityId taunter) =>
        _nowMs < brain.TauntEndsMs && Alive(context, taunter, out var by) &&
        GridDistance.Chebyshev(by.Cell, brain.Home) <= brain.Def.Ai.ChaseRange;

    /// <summary>Before the monster pursues: a new taunt takes hold, a taunt in force keeps the target, one that ended gives it back; then the threat table.</summary>
    private void Choose(TickContext context, Brain brain)
    {
        if (brain.Taunter is { } taunter)
        {
            var holds = TauntHolds(context, brain, taunter);
            if (brain.TauntNew)
            {
                brain.TauntNew = false;
                if (holds)
                {
                    if (!brain.TauntHeld)
                    {
                        // A second taunt over a first keeps what the first remembered: the target from before any taunt.
                        brain.TauntHeld = true;
                        brain.TauntPrior = brain.Target == taunter ? null : brain.Target;
                    }
                    if (brain.Target != taunter) Engage(context, brain, taunter, AggroReasons.Taunted);
                }
            }
            if (holds && brain.TauntHeld) return;

            var back = brain.TauntHeld ? brain.TauntPrior : null;
            brain.ForgetTaunt();
            if (back is { } prior && prior != brain.Target && Alive(context, prior, out _)) Engage(context, brain, prior, AggroReasons.TauntEnded);
            brain.ThreatDirty = true;
        }

        if (!brain.ThreatDirty) return;
        brain.ThreatDirty = false;
        // A target that is gone is the pursuit's to give up, as before: the table never keeps a monster from going home.
        if (brain.Target is { } current && Alive(context, current, out _) && Strongest(context, brain, current) is { } stronger)
            Engage(context, brain, stronger, AggroReasons.Threat);
    }

    /// <summary>
    /// The living attacker here whose threat is strictly above that of <paramref name="current"/> and the highest (ties: the one that attacked
    /// first), or null. Attackers that are gone from the instance are dropped from the table on the way.
    /// </summary>
    private static EntityId? Strongest(TickContext context, Brain brain, EntityId current)
    {
        EntityId? best = null;
        var bestScore = brain.ThreatOf(current.Value);
        for (var i = 0; i < brain.ThreatCount; i++)
        {
            var id = new EntityId(brain.ThreatIds[i]);
            if (id == current || !(brain.ThreatScores[i] > bestScore)) continue;
            if (!Alive(context, id, out _))
            {
                brain.RemoveThreatAt(i--);
                continue;
            }
            best = id;
            bestScore = brain.ThreatScores[i];
        }
        return best;
    }

    /// <summary>An aggressive monster's look around, every <c>think_interval_ms</c>. True when it found a target.</summary>
    private bool Scan(TickContext context, Brain brain)
    {
        var def = brain.Def.Ai;
        if (!def.Aggressive || def.AggroRange <= 0 || _nowMs < brain.NextThinkMs) return false;
        brain.NextThinkMs = _nowMs + _ai.ThinkIntervalMs;
        Scans++;
        var player = _players!.Nearest(brain.Entity.Cell, def.AggroRange);
        if (player is null) return false;
        Engage(context, brain, player.Id, AggroReasons.Sighted);
        return true;
    }

    /// <summary>Idle: wait a random pause, then walk to a random walkable cell within <c>wander_radius</c> of home. Wander: wait to arrive.</summary>
    private void Stroll(TickContext context, Brain brain)
    {
        if (brain.State == AiStates.Wander)
        {
            if (brain.Walking || brain.MovePending(_tick)) return;
            brain.State = AiStates.Idle;
            brain.NextWanderMs = _nowMs + Pause(context);
            return;
        }

        if (brain.NextWanderMs < 0) brain.NextWanderMs = _nowMs + Pause(context);
        if (_nowMs < brain.NextWanderMs) return;

        var r = _ai.WanderRadius;
        var cell = new GridCell(brain.Home.X + context.Random.Next(2 * r + 1) - r, brain.Home.Y + context.Random.Next(2 * r + 1) - r);
        if (!Same(cell, brain.Entity.Cell) && context.Instance.Grid.IsWalkable(cell.X, cell.Y))
        {
            Move(context, brain, cell);
            brain.State = AiStates.Wander;
        }
        else
        {
            brain.NextWanderMs = _nowMs + Pause(context);   // a blocked pick: try again after another pause
        }
    }

    /// <summary>Chase and attack: keep after the target until it is in range, then request attacks at the monster's aspd.</summary>
    private void Pursue(TickContext context, Brain brain)
    {
        var entity = brain.Entity;
        if (brain.Target is not { } targetId || !Alive(context, targetId, out var target))
        {
            GiveUp(context, brain, AggroReasons.TargetGone);
            return;
        }
        if (!entity.SummonedByPlayer && GridDistance.Chebyshev(entity.Cell, brain.Home) > brain.Def.Ai.ChaseRange)
        {
            GiveUp(context, brain, AggroReasons.Leash);
            return;
        }
        if (brain.Unreachable)
        {
            GiveUp(context, brain, AggroReasons.Unreachable);
            return;
        }
        if (brain.Casting is not null)
        {
            entity.Facing = GridDirection.Facing(entity.Cell, target.Cell) ?? entity.Facing;
            Cast(context, brain);
            return;
        }

        var range = Math.Max(0, brain.Def.AttackRange);
        if (entity.ReachTo(target) <= range)   // T-1043: from its body's edge (hit_radius), so a wide monster stops with its edge at its range
        {
            if (brain.State != AiStates.Attack)
            {
                brain.State = AiStates.Attack;
                if (brain.Walking || brain.MovePending(_tick)) Stop(context, brain);
            }
            entity.Facing = GridDirection.Facing(entity.Cell, target.Cell) ?? entity.Facing;
            Attack(context, brain, target, range);
            return;
        }

        brain.State = AiStates.Chase;
        if (_nowMs < brain.NextRepathMs) return;
        var walkingThere = (brain.Walking || brain.MovePending(_tick)) && Same(brain.Goal, target.Cell);
        if (walkingThere) return;
        Move(context, brain, target.Cell);
        brain.NextRepathMs = _nowMs + _ai.RepathIntervalMs;
    }

    /// <summary>
    /// One <see cref="AttackRequested"/> per 1000 / aspd ms while in range; the first as soon as the last one's cooldown is over. When one is due a
    /// ready skill may take its place (class remarks).
    /// </summary>
    private void Attack(TickContext context, Brain brain, Entity target, int range)
    {
        var aspd = brain.Entity.Stats?.Get(AspdStat) ?? 0;
        if (!(aspd > 0) || _nowMs < brain.NextAttackMs) return;
        // Late by less than a tick is the 100 ms tick rounding: count from the due time so the average rate is exactly aspd. Later than
        // that, it was not attacking (first attack, back in range): count from now, so no attacks are banked while away.
        var from = _nowMs - brain.NextAttackMs < TickRate.IntervalMs ? brain.NextAttackMs : _nowMs;
        brain.NextAttackMs = from + 1000.0 / aspd;
        if (TryStartCast(context, brain, target)) return;
        if (brain.Entity.CannotAttack) return;
        context.Publish(new AttackRequested(brain.Entity.Id, target.Id, brain.Entity.Cell, target.Cell, range, _nowMs));
    }

    /// <summary>The first <c>ai.skills</c> entry that is ready, in range and wins its chance roll starts casting. False when none does.</summary>
    private bool TryStartCast(TickContext context, Brain brain, Entity target)
    {
        var entries = brain.Def.Ai.Skills;
        if (entries.Count == 0 || brain.Entity.CannotUseSkills || brain.Entity.Stats is not { } stats) return false;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry.FromPhase > brain.Phase) continue;   // T-1018: not before that many of its phases have fired
            if (_nowMs < brain.SkillReadyMs[i] || !_catalog.Effects.TryGetSkill(entry.SkillId, out var skill)) continue;
            var aim = skill.Def.Target;
            var self = !aim.Ground && aim.Range <= 0;
            if (!self && brain.Entity.ReachTo(target) > SkillRules.Range(aim, stats)) continue;
            if (!(entry.Chance > 0) || (entry.Chance < 1 && context.Random.NextDouble() >= entry.Chance)) continue;

            var level = Math.Max(1, entry.Level);
            WriteCaster(stats, level);
            var castMs = (int)Math.Max(0, Math.Floor(skill.CastTimeMs.Evaluate(_formula) * stats.Get(CastTimeModStat) + 1e-9));
            var cast = brain.Casting = new CastState(i, skill, level, aim.Ground || self ? null : target.Id, aim.Ground ? target.Cell : null, _nowMs + castMs, castMs);
            Casts++;
            if (castMs > 0)
            {
                if (brain.Walking || brain.MovePending(_tick)) Stop(context, brain);
                context.Publish(new SkillCastStarted(brain.Entity.Id, skill.Id, level, cast.Target, cast.Cell, castMs));
            }
            Cast(context, brain);
            return true;
        }
        return false;
    }

    /// <summary>A cast in progress: dropped by a <c>prevents_skills</c> status, requested when its time is up (the cooldown starts then).</summary>
    private void Cast(TickContext context, Brain brain)
    {
        var cast = brain.Casting!;
        if (brain.Entity.CannotUseSkills)
        {
            EndCast(context, brain, CastResults.Interrupted);
            return;
        }
        if (_nowMs < cast.EndsAtMs) return;
        EndCast(context, brain, CastResults.Done);
        WriteCaster(brain.Entity.Stats!, cast.Level);
        var cooldown = Math.Max(0, cast.Skill.CooldownMs.Evaluate(_formula));
        brain.SkillReadyMs[cast.Entry] = _nowMs + (long)Math.Floor(cooldown + 1e-9);
        context.Publish(new SkillRequested(brain.Entity.Id, cast.Skill.Id, cast.Level, cast.Target, cast.Cell, _nowMs));
    }

    /// <summary>Clears the cast in progress and, when it had a cast time, tells observers how it ended (<c>SkillCastEnded</c>).</summary>
    private static void EndCast(TickContext context, Brain brain, string result)
    {
        if (brain.Casting is not { } cast) return;
        brain.Casting = null;
        if (cast.CastMs > 0) context.Publish(new SkillCastEnded(brain.Entity.Id, cast.Skill.Id, result));
    }

    // ---- a player's summon (T-502) ----------------------------------------------------------------------------------------------------
    //
    // The rule: a summon is on its owner's side. It never scans for players and never targets one; it attacks the nearest living monster that is not
    // a player's summon, within chase_range of itself and of its owner, or whoever just hit its owner or itself. With nothing to fight it follows its owner
    // to within balance ai.wander_radius cells. It has no home and no leash. It earns nobody EXP or loot (credit goes to players only).

    private void Ally(TickContext context, Brain brain, EntityId ownerId, EntityId? provoker)
    {
        var entity = brain.Entity;
        if (!Alive(context, ownerId, out var owner))
        {
            if (brain.Walking || brain.MovePending(_tick)) Stop(context, brain);
            return;
        }
        var range = brain.Def.Ai.ChaseRange;
        if (brain.Target is { } current)
        {
            if (brain.Unreachable || !Alive(context, current, out var enemy) || enemy.OnPlayerSide || GridDistance.Chebyshev(owner.Cell, enemy.Cell) > range)
            {
                context.Publish(new AggroLost(entity.Id, current, AggroReasons.TargetGone));
                EndCast(context, brain, CastResults.Interrupted);
                brain.Target = null;
                brain.Unreachable = false;
            }
        }
        if (brain.Target is null)
        {
            if (provoker is { } source && Alive(context, source, out var attacker) && !attacker.OnPlayerSide) Engage(context, brain, source, AggroReasons.Attacked);
            else if (_nowMs >= brain.NextThinkMs)
            {
                brain.NextThinkMs = _nowMs + _ai.ThinkIntervalMs;
                Scans++;
                if (NearestEnemy(entity, owner, range) is { } found) Engage(context, brain, found, AggroReasons.Sighted);
            }
        }
        if (brain.Target is not null)
        {
            Pursue(context, brain);
            return;
        }

        brain.State = AiStates.Idle;
        var follow = GridDistance.Chebyshev(entity.Cell, owner.Cell) > _ai.WanderRadius;
        if (!follow)
        {
            if (brain.Walking || brain.MovePending(_tick)) Stop(context, brain);
            return;
        }
        if (brain.Walking || brain.MovePending(_tick) || _nowMs < brain.NextRepathMs) return;
        Move(context, brain, owner.Cell);
        brain.NextRepathMs = _nowMs + _ai.RepathIntervalMs;
    }

    /// <summary>The nearest living monster of the wild side within <paramref name="range"/> of the summon and of its owner (ties: the lower id).</summary>
    private EntityId? NearestEnemy(Entity summon, Entity owner, int range)
    {
        EntityId? best = null;
        var bestDistance = int.MaxValue;
        foreach (var other in _brains)   // sorted by id, so the first of equal distances wins
        {
            var e = other.Entity;
            if (e.Dead || e.OnPlayerSide) continue;
            var distance = GridDistance.Chebyshev(summon.Cell, e.Cell);
            if (distance > range || distance >= bestDistance || GridDistance.Chebyshev(owner.Cell, e.Cell) > range) continue;
            best = e.Id;
            bestDistance = distance;
        }
        return best;
    }

    private void WriteCaster(StatSheet stats, int level)
    {
        _formula.Clear();
        stats.WriteTo(_formula);
        _formula[LevelSlot] = level;
    }

    /// <summary>Return: walk home ignoring players and hits; past <c>return_timeout_ms</c>, put it back on its home cell.</summary>
    private void Return(TickContext context, Brain brain)
    {
        var entity = brain.Entity;
        if (Same(entity.Cell, brain.Home))
        {
            brain.State = AiStates.Idle;
            brain.NextWanderMs = _nowMs + Pause(context);
            if (brain.Def.Phases.Count > 0 && _ai.HealOnReturn)
            {
                // T-1018: healed at home, the fight starts over: its phases fire again, and nothing it had on cooldown is held against the next party.
                brain.Phase = 0;
                Array.Clear(brain.SkillReadyMs);
            }
            context.Publish(new MonsterReturned(entity.Id, entity.Cell));
            return;
        }
        if (_nowMs >= brain.ReturnDeadlineMs)
        {
            if (brain.Walking || brain.MovePending(_tick)) Stop(context, brain);
            context.Warp(entity.Id, context.Instance.MapId, brain.Home);
            brain.ReturnDeadlineMs = long.MaxValue;   // once; the next tick finds it home
            return;
        }
        if (brain.Walking || brain.MovePending(_tick) || _nowMs < brain.NextRepathMs) return;
        Move(context, brain, brain.Home);
        brain.NextRepathMs = _nowMs + _ai.RepathIntervalMs;
    }

    private void Engage(TickContext context, Brain brain, EntityId target, string reason)
    {
        brain.Target = target;
        brain.State = AiStates.Chase;
        brain.Unreachable = false;
        brain.NextRepathMs = _nowMs;
        context.Publish(new AggroGained(brain.Entity.Id, target, reason));
    }

    private void GiveUp(TickContext context, Brain brain, string reason)
    {
        if (brain.Target is { } target) context.Publish(new AggroLost(brain.Entity.Id, target, reason));
        brain.Target = null;
        brain.Unreachable = false;
        brain.ForgetTaunt();
        brain.ForgetThreat();
        EndCast(context, brain, CastResults.Interrupted);
        brain.State = AiStates.Return;
        brain.ReturnDeadlineMs = _nowMs + _ai.ReturnTimeoutMs;
        if (Same(brain.Entity.Cell, brain.Home))
        {
            Return(context, brain);   // already home: straight to idle
            return;
        }
        Move(context, brain, brain.Home);   // also replaces a chase path it may still be walking
        brain.NextRepathMs = _nowMs + _ai.RepathIntervalMs;
    }

    private void Move(TickContext context, Brain brain, GridCell cell)
    {
        if (brain.Entity.CannotMove) return;   // held by a status: it tries again on its next re-path or wander
        brain.Goal = cell;
        brain.MoveIssuedTick = _tick;
        brain.MoveIssued = true;
        context.Instance.TryEnqueue(new MoveTo(brain.Entity.Id, cell));
    }

    private void Stop(TickContext context, Brain brain)
    {
        brain.Goal = null;
        brain.MoveIssuedTick = _tick;
        brain.MoveIssued = true;
        context.Instance.TryEnqueue(new StopMove(brain.Entity.Id));
    }

    private int Pause(TickContext context) =>
        _ai.WanderPauseMinMs + context.Random.Next(_ai.WanderPauseMaxMs - _ai.WanderPauseMinMs + 1);

    private static bool Alive(TickContext context, EntityId id, out Entity entity) =>
        context.Instance.TryGetEntity(id, out entity) && !entity.Dead;

    private void Subscribe(MapInstance instance)
    {
        if (ReferenceEquals(_instance, instance)) return;
        _instance = instance;
        var events = instance.Events;
        events.Subscribe<EntitySpawned>(OnSpawned);
        events.Subscribe<EntityLeftMap>(OnLeftMap);
        events.Subscribe<DamageDealt>(OnDamage);
        events.Subscribe<MovementStarted>(e => Walking(e.Entity, true));
        events.Subscribe<MovementStopped>(e => Walking(e.Entity, false));
        events.Subscribe<MoveRejected>(OnMoveRejected);
        events.Subscribe<InterruptRequested>(OnInterrupt);
        events.Subscribe<TauntRequested>(OnTaunt);
        events.Subscribe<EntityDied>(OnDied);
    }

    /// <summary>
    /// A <c>taunt</c> effect landed on a monster (T-1004). The resist roll is made here, one per taunt, from the instance's random source and only for a
    /// chance strictly between 0 and 1. A taunt that lands replaces the one before it and takes hold on the monster's next tick. A player's summon, a
    /// monster on its way home and a taunter standing beyond the monster's leash are ignored without a roll.
    /// </summary>
    private void OnTaunt(TauntRequested e)
    {
        if (e.DurationMs < 1 || e.Source == e.Target || !_byId.TryGetValue(e.Target.Value, out var brain)) return;
        if (brain.Entity.Dead || brain.Entity.SummonedByPlayer || brain.State == AiStates.Return) return;
        // From beyond the leash a taunt cannot hold: it is dropped here, so it does not replace one that does.
        if (!_instance!.TryGetEntity(e.Source, out var by) || by.Dead || GridDistance.Chebyshev(by.Cell, brain.Home) > brain.Def.Ai.ChaseRange) return;
        var resist = brain.Def.Ai.TauntResist;
        if (resist >= 1 || (resist > 0 && _instance!.Random.NextDouble() < resist)) return;
        brain.Taunter = e.Source;
        brain.TauntEndsMs = _nowMs + e.DurationMs;
        brain.TauntNew = true;
    }

    /// <summary>The dead are forgotten by every threat table (T-1004): a player who respawns starts at nothing.</summary>
    private void OnDied(EntityDied e)
    {
        foreach (var brain in _brains)
            if (brain.ThreatCount > 0) brain.RemoveThreat(e.Entity.Value);
    }

    /// <summary>
    /// An <c>interrupt</c> effect landed on a monster (T-1003): a running cast (one with a cast time) ends here, before the AI's next tick could finish it, with
    /// <c>SkillCastEnded</c> <c>interrupted</c> and <c>SkillInterrupted</c>. As for a cast a <c>prevents_skills</c> status drops, the skill's cooldown does not
    /// start. A monster that is not casting ignores it.
    /// </summary>
    private void OnInterrupt(InterruptRequested e)
    {
        if (!_byId.TryGetValue(e.Target.Value, out var brain) || brain.Entity.Dead || brain.Casting is not { CastMs: > 0 } cast) return;
        brain.Casting = null;
        var events = _instance!.Events;
        events.Publish(new SkillCastEnded(brain.Entity.Id, cast.Skill.Id, CastResults.Interrupted));
        events.Publish(new SkillInterrupted(e.Source, brain.Entity.Id, cast.Skill.Id));
    }

    private void OnSpawned(EntitySpawned e)
    {
        if (e.Kind != EntityKind.Monster || _byId.ContainsKey(e.Entity.Value)) return;
        if (!_instance!.TryGetEntity(e.Entity, out var entity) || !_catalog.TryGet(e.DefinitionId, out var def)) return;
        var brain = new Brain(entity, def, e.Cell)
        {
            // Spread the aggressive monsters' scans over the think interval by id, without spending random numbers.
            NextThinkMs = _nowMs + e.Entity.Value % Math.Max(1, _ai.ThinkIntervalMs / TickRate.IntervalMs) * TickRate.IntervalMs,
        };
        _byId.Add(e.Entity.Value, brain);
        if (entity.SummonedByPlayer) _allies.Add(brain);
        var index = _brains.BinarySearch(brain, BrainOrder.Instance);
        _brains.Insert(index < 0 ? ~index : index, brain);
    }

    private void OnLeftMap(EntityLeftMap e)
    {
        // A same-map warp (the return timeout) leaves and re-enters: only forget a monster that is really gone from this instance.
        if (e.Kind != EntityKind.Monster || _instance!.TryGetEntity(e.Entity, out _) || !_byId.Remove(e.Entity.Value, out var brain)) return;
        _brains.RemoveAt(_brains.BinarySearch(brain, BrainOrder.Instance));
        _allies.Remove(brain);
    }

    private void OnDamage(DamageDealt e)
    {
        if (e.Source == e.Target) return;
        if (_byId.TryGetValue(e.Target.Value, out var brain))
        {
            brain.Provoker = e.Source;
            NoteThreat(brain, e);
        }
        // Whoever hits a player is also set on by that player's summons.
        foreach (var ally in _allies)
            if (ally.Entity.Owner == e.Target && ally.Provoker is null && ally.Target is null) ally.Provoker = e.Source;
    }

    /// <summary>
    /// T-1004: the hit goes into the monster's threat table as damage × the attacker's <c>threat</c> / 100 (nothing for <c>threat</c> 0, less than nothing
    /// for a negative one); a hit that took no HP still makes its source a known attacker. Not for a player's summon, a dead or returning monster, or a
    /// source that is not alive on this instance.
    /// </summary>
    private void NoteThreat(Brain brain, DamageDealt e)
    {
        var entity = brain.Entity;
        if (entity.SummonedByPlayer || entity.Dead || brain.State == AiStates.Return) return;
        if (!_instance!.TryGetEntity(e.Source, out var source) || source.Dead) return;
        var threat = source.Stats?.Get(ThreatStat) ?? 0;
        brain.AddThreat(e.Source.Value, Math.Max(0, e.Amount) * threat / StatSheet.PercentScale);
        brain.ThreatDirty = true;
    }

    private void Walking(EntityId id, bool walking)
    {
        if (_byId.TryGetValue(id.Value, out var brain)) brain.Walking = walking;
    }

    private void OnMoveRejected(MoveRejected e)
    {
        if (!_byId.TryGetValue(e.Entity.Value, out var brain) || !Same(brain.Goal, e.Target)) return;
        brain.Goal = null;
        if (brain.State is AiStates.Chase) brain.Unreachable = true;
    }

    private static bool Same(GridCell a, GridCell b) => a.X == b.X && a.Y == b.Y;

    private static bool Same(GridCell? a, GridCell b) => a is { } cell && Same(cell, b);

    private static void Positive(int value, string name)
    {
        if (value <= 0) throw new ArgumentOutOfRangeException(name, value, name + " must be above 0.");
    }

    private sealed class Brain(Entity entity, MonsterDef def, GridCell home)
    {
        public readonly Entity Entity = entity;
        public readonly MonsterDef Def = def;
        public readonly GridCell Home = home;
        public string State = AiStates.Idle;
        public EntityId? Target;
        public EntityId? Provoker;        // the last entity that damaged it since the last tick
        public GridCell? Goal;            // where the last MoveTo went, if it may still be walking there
        public bool Walking;              // from MovementStarted / MovementStopped
        public bool Unreachable;          // the chase's last MoveTo was refused
        public bool MoveIssued;             // false until the first move: there is no "tick of the last move" to compare with
        public long MoveIssuedTick;
        public long NextThinkMs;
        public long NextWanderMs = -1;    // < 0: not scheduled yet
        public long NextRepathMs;
        public double NextAttackMs;
        public long ReturnDeadlineMs;
        public readonly long[] SkillReadyMs = new long[def.Ai.Skills.Count];   // per ai.skills entry: when its cooldown is over
        public CastState? Casting;             // the skill being cast, if any
        public int Phase;                      // T-1018: how many of the definition's phases have fired in this fight

        // ---- taunt (T-1004) ----
        public EntityId? Taunter;         // who taunted it: waiting for the next think (TauntNew) or in force (TauntHeld)
        public long TauntEndsMs;
        public bool TauntNew;             // landed since the last think
        public bool TauntHeld;            // in force: Target is the taunter
        public EntityId? TauntPrior;      // the target it had before the first taunt, to go back to

        // ---- threat table (T-1004): fixed arrays, in the order the attackers first hit ----
        public readonly long[] ThreatIds = entity.SummonedByPlayer ? [] : new long[ThreatSlots];
        public readonly double[] ThreatScores = entity.SummonedByPlayer ? [] : new double[ThreatSlots];
        public int ThreatCount;
        public bool ThreatDirty;          // the table changed since the monster last chose

        public void ForgetTaunt()
        {
            Taunter = null;
            TauntPrior = null;
            TauntNew = false;
            TauntHeld = false;
        }

        public void ForgetThreat()
        {
            ThreatCount = 0;
            ThreatDirty = false;
        }

        public double ThreatOf(long id)
        {
            for (var i = 0; i < ThreatCount; i++)
                if (ThreatIds[i] == id) return ThreatScores[i];
            return 0;
        }

        /// <summary>Adds to the attacker's entry, or gives it one; in a full table the new attacker takes the place of the lowest entry that is neither the target nor the taunter.</summary>
        public void AddThreat(long id, double amount)
        {
            if (ThreatIds.Length == 0 || double.IsNaN(amount)) return;
            for (var i = 0; i < ThreatCount; i++)
            {
                if (ThreatIds[i] != id) continue;
                ThreatScores[i] += amount;
                return;
            }
            if (ThreatCount == ThreatIds.Length)
            {
                var lowest = -1;
                for (var i = 0; i < ThreatCount; i++)
                {
                    if (ThreatIds[i] == Target?.Value || ThreatIds[i] == Taunter?.Value) continue;
                    if (lowest < 0 || ThreatScores[i] < ThreatScores[lowest]) lowest = i;
                }
                if (lowest < 0) return;
                RemoveThreatAt(lowest);
            }
            ThreatIds[ThreatCount] = id;
            ThreatScores[ThreatCount] = amount;
            ThreatCount++;
        }

        public void RemoveThreat(long id)
        {
            for (var i = 0; i < ThreatCount; i++)
            {
                if (ThreatIds[i] != id) continue;
                RemoveThreatAt(i);
                return;
            }
        }

        public void RemoveThreatAt(int index)
        {
            ThreatCount--;
            for (var i = index; i < ThreatCount; i++)
            {
                ThreatIds[i] = ThreatIds[i + 1];
                ThreatScores[i] = ThreatScores[i + 1];
            }
        }

        /// <summary>
        /// A move intent sent this tick or the last one has not been answered yet: it is drained on the next tick and its movement event
        /// dispatched at the end of that tick, so it is known by the AI two ticks after it was sent.
        /// </summary>
        public bool MovePending(long tick) => MoveIssued && tick - MoveIssuedTick <= 1;
    }

    private sealed record CastState(int Entry, CompiledSkill Skill, int Level, EntityId? Target, GridCell? Cell, long EndsAtMs, int CastMs);

    private sealed class BrainOrder : IComparer<Brain>
    {
        public static readonly BrainOrder Instance = new();

        public int Compare(Brain? x, Brain? y) => x!.Entity.Id.Value.CompareTo(y!.Entity.Id.Value);
    }
}
