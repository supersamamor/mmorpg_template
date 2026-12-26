using Game.Server.Events;
using Game.Server.World.Dialogue;
using Game.Server.World.Effects;
using Game.Server.World.Inventory;
using Game.Server.World.Monsters;
using Game.Server.World.Quests;
using Game.Shared.Combat;
using Game.Shared.Definitions;
using Game.Shared.Effects;
using Game.Shared.Formulas;
using Game.Shared.Progression;
using Game.Shared.Protocol;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Combat;

/// <summary>
/// The server's combat loop (ARCHITECTURE §6.7): resolves monster <see cref="AttackRequested"/> events and player auto-attacks through the
/// <see cref="CombatResolver"/>, keeps HP (<see cref="Entity.Vitals"/>), handles death and player respawn, splits EXP by damage share
/// through <see cref="ProgressionRules"/>, and rolls drop tables into ground items with loot priority and expiry. Owns
/// <see cref="AttackTarget"/>, <see cref="StopAttack"/> and <see cref="Respawn"/>. Runs after the monster AI.
/// </summary>
/// <remarks>
/// <para><b>Per tick</b>, in this order: the intents (in arrival order); vitals clamped to changed stat sheets and naturally regenerated; the monster attack requests
/// buffered from the last tick's events (in raise order; a ranged one also needs line of sight); the skills requested last tick, then the triggers fired
/// last tick, then the aura statuses the aura system asked to hold or end (T-1007), then the ground zone lists the zone system asked for (T-1008), then the consumables used; player auto-attacks (in entity id order); ground item expiry. A killing hit
/// handles the death at once (<see cref="Entity.Dead"/>, <see cref="EntityDied"/>, EXP, drops), so later attacks in the same tick already
/// see the target dead. All randomness is the instance's <see cref="TickContext.Random"/>, through the resolver and the drop rolls.</para>
/// <para><b>Talks to other systems only through intents and events</b> (hard rule 7): walks players with <see cref="MoveTo"/> /
/// <see cref="StopMove"/> and follows the movement events; learns about entities from <see cref="EntityEnteredMap"/> /
/// <see cref="EntityLeftMap"/> and about monster attacks from <see cref="AttackRequested"/>. The spawner despawns dead monsters; movement
/// stops dead walkers (<c>MovementStopped</c> <c>died</c>).</para>
/// <para><b>Effects and statuses</b> (T-501): combat hosts the instance's <see cref="EffectRunner"/>, because a <c>damage</c> effect must take the
/// same HP, death and EXP-share path as an auto-attack. It runs consumables (on <see cref="ItemUsed"/>, the tick after the use), skills (on
/// <see cref="SkillRequested"/>, the tick after the request, re-checked like an attack request) and every entity's statuses (each tick, in entity id
/// order: due <c>on_tick</c> effects, then expiry). Status damage is credited to the status's applier while it is on the map, and its
/// <see cref="DamageDealt"/> result is <c>status</c>. Every status ends on death (<c>died</c>) and when its bearer arrives from another map
/// (<c>warped</c>: statuses are timed by one instance's tick clock). <c>prevents_attack</c> refuses <see cref="AttackTarget"/> and monster requests
/// (<c>cannot_attack</c>) and pauses a running auto-attack; <c>prevents_move</c> pauses its walking; <c>prevents_skills</c> refuses skills.
/// What observers see of the statuses goes on <see cref="Entity.StatusLook"/> at the end of the tick.</para>
/// <para><b>Triggers</b> (T-1006): the trigger system decides which triggers fire (<c>TriggerFired</c>); combat runs their effects on its next tick,
/// after the skills, through the same runner. It also applies the stats <c>cooldown_mod</c> and <c>sp_cost_mod</c> where a player's cast is paid.</para>
/// <para><b>Currency costs</b> (T-1009): a skill's <c>currency_cost</c> is checked with its SP against <see cref="Entity.Currency"/>, the inventory's mirror of the
/// bag. Where the SP is taken combat asks the inventory to take the currency (<c>SkillCostRequested</c>). Events are delivered at the end of a tick, so the
/// inventory's answer (<c>SkillCostResolved</c>) is there one tick after a skill without a cost would resolve: such a skill is held that one tick and resolves two
/// ticks after its cast ended, only when the inventory answered that it took the cost; otherwise it is refused (<c>cannot_afford</c>) and the cast's SP and
/// cooldown are given back.</para>
/// <para><b>Auras</b> (T-1007): the aura system decides who is covered (<c>AuraCovered</c>, <c>AuraUncovered</c>); combat holds and ends the statuses on its next
/// tick, after the triggers, through the same runner, so they are statuses like any other.</para>
/// <para><b>Ground zones</b> (T-1008): a <c>zone</c> effect asks the ground zone system for a zone (<c>ZoneRequested</c>); that system decides when it acts
/// (<c>ZoneTriggered</c>) and combat runs the list on its next tick, after the auras, through the same runner, with the zone's caster as caster.</para>
/// <para><b>Allocation</b> after warm-up: none per resolved hit (one reused <see cref="AttackContext"/>, pooled damage logs); only the events
/// it raises, the chase <see cref="MoveTo"/> intents, and on a kill the progression results and the ground item entities.</para>
/// </remarks>
public sealed partial class CombatSystem : ITickSystem, Reload.IContentReloadable
{
    private static readonly IReadOnlyCollection<Type> Owned = [typeof(AttackTarget), typeof(StopAttack), typeof(Respawn), typeof(UseSkill), typeof(LearnSkill), typeof(ChangeJob), typeof(RaiseStat), typeof(Admin.StaffUnstick)];
    private static readonly int AspdStat = StatIndex.IndexOf(DerivedStats.Aspd);
    private static readonly int HpRegenStat = StatIndex.IndexOf(DerivedStats.HpRegen);
    private static readonly int SpRegenStat = StatIndex.IndexOf(DerivedStats.SpRegen);
    private static readonly int ExpGainStat = StatIndex.IndexOf(DerivedStats.ExpGain);

    private CombatContent _content;
    private readonly IPlayerProgressionStore _progressions;
    private readonly ISavePointStore? _savePoints;
    private ProgressionRules _progression;
    private Func<ProgressionState> _newCharacter;
    private readonly AttackContext _attack = new();
    private readonly FormulaContext _jobContext = new();
    private readonly Dictionary<long, Combatant> _combatants = new();
    private readonly List<Combatant> _ordered = new();               // sorted by entity id
    private readonly List<Chase> _chases = new();                     // sorted by entity id
    private readonly Dictionary<long, Chase> _chaseById = new();
    private readonly Stack<Chase> _chasePool = new();
    private readonly Stack<List<DamageShare>> _logPool = new();
    private readonly Dictionary<string, long> _refused = new(StringComparer.Ordinal);
    private readonly Queue<(EntityId Id, GroundItem Item)> _groundItems = new();
    private readonly List<RolledDrop> _rolled = new();
    private readonly List<Entity> _eligible = new();
    private readonly Party.PartyRoster? _parties;                     // T-902: who is in which party (the party service writes it)
    private readonly HashSet<long> _withheld = new();                  // T-1097: followers in support mode that have not healed or buffed lately: no party EXP share
    private FormulaContext _partyContext;
    private long[] _damage = new long[8];
    private long[] _baseShares = new long[8];
    private long[] _jobShares = new long[8];
    private List<AttackRequested> _requests = new();
    private List<AttackRequested> _resolving = new();
    private List<SkillRequested> _skillRequests = new();
    private List<SkillRequested> _skillResolving = new();
    private readonly List<SkillRequested> _skillCostWaiting = new();   // T-1009: skills with a currency cost, held one tick for the inventory's answer
    private readonly Dictionary<long, bool> _skillCostAnswers = new();   // by player: whether the inventory took the cost of its waiting skill
    private List<ItemUsed> _itemUses = new();
    private List<ItemUsed> _itemResolving = new();
    private List<DialogueEffectsRequested> _dialogueEffects = new();
    private List<DialogueEffectsRequested> _dialogueEffectsRunning = new();
    private List<EntityId> _questRewards = new();   // players with owed rewards to pay next tick
    private List<EntityId> _questRewardsRunning = new();
    private readonly List<(int Distance, long Id)> _area = new();
    private EffectRunner? _runner;
    private EffectHost? _host;
    private TickContext? _context;
    private CombatResolver? _resolver;
    private MapInstance? _instance;
    private bool[] _safe = [];
    private bool _slay;              // T-1017: this map's safe_zone_monsters is slay
    private string? _slayGuard;      // and the NPC shown dealing with the monster (safe_zone_guard_npc_id), or null
    private bool _teams;             // T-1026: this map's hostility is teams: damage between players is scaled, a death costs no EXP
    private int _pvpPercent = 100;   // war.pvp_damage_percent
    private long _tick;
    private long _nowMs;

    /// <summary>
    /// Creates the combat system for one instance; <paramref name="progressions"/> is shared by every instance, and so is <paramref name="savePoints"/> (T-601):
    /// a player with a save point respawns and teleports <c>to_save_point</c> there, one without at its map's respawn point.
    /// </summary>
    public CombatSystem(CombatContent content, IPlayerProgressionStore progressions, ISavePointStore? savePoints = null, Party.PartyRoster? parties = null)
    {
        _parties = parties;
        _partyContext = content.PartyExp.NewContext();
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _progressions = progressions ?? throw new ArgumentNullException(nameof(progressions));
        _savePoints = savePoints;
        _progression = new ProgressionRules(content.Balance, content.Progression);
        var startJob = content.Balance.NewCharacter.StartJobId;
        _newCharacter = () => _progression.NewCharacter(startJob);
        foreach (var reason in AttackReasons.All.Ordered) _refused[reason] = 0;
    }

    /// <summary>
    /// T-801: the new combat content, with the resolver and the effect runner built again over it. Monsters were removed and players taken off the map
    /// before this, so no combatant, chase or cast of the old content is left; statuses live on their bearers, and the players' end as they come back.
    /// </summary>
    public void Reload(Reload.ServerContent next)
    {
        var content = next.Combat;
        _content = content;
        _partyContext = content.PartyExp.NewContext();
        _progression = new ProgressionRules(content.Balance, content.Progression);
        var startJob = content.Balance.NewCharacter.StartJobId;
        _newCharacter = () => _progression.NewCharacter(startJob);
        _zoneRuns.Clear();   // T-1008: the zones of the old content are gone with it (the ground zone system dropped them)
        if (_instance is null) return;   // not set up yet: the first tick builds them from the new content
        _slay = _content.SlayMaps.TryGetValue(_instance.MapId, out _slayGuard);
        _teams = _content.TeamMaps.Contains(_instance.MapId);
        _pvpPercent = _content.Balance.War.PvpDamagePercent;
        _resolver = new CombatResolver(_content.Rules, _instance.Random);
        _host = new EffectHost(this);
        _runner = new EffectRunner(_content.Rules, _content.Effects, _host, _instance.Random);
    }

    /// <inheritdoc />
    public string Name => "combat";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => Owned;

    /// <summary>Entities with vitals that combat tracks on this instance.</summary>
    public int CombatantCount => _combatants.Count;

    /// <summary>Players currently auto-attacking.</summary>
    public int AttackingCount => _chases.Count;

    /// <summary>Attacks resolved so far (hits and misses).</summary>
    public long Resolved { get; private set; }

    /// <summary>Ground items waiting to expire (some may already have been picked up).</summary>
    public int GroundItemCount => _groundItems.Count;

    /// <summary>Attacks and attack intents dropped so far for an <see cref="AttackReasons"/> term.</summary>
    public long RefusedCount(string reason) => _refused.TryGetValue(reason, out var n) ? n : 0;

    /// <summary>The player's auto-attack target, or null when it is not attacking.</summary>
    public EntityId? TargetOf(EntityId player) => _chaseById.TryGetValue(player.Value, out var chase) && chase.Cast is null ? chase.Target : null;

    /// <summary>Skills resolved so far (their effects ran).</summary>
    public long SkillsUsed { get; private set; }

    /// <summary>The players who damaged a monster since its last full-HP moment and how much HP each took, in first-hit order.</summary>
    public IReadOnlyList<(EntityId Attacker, long Damage)> DamageLog(EntityId monster)
    {
        if (!_combatants.TryGetValue(monster.Value, out var c) || c.Damage is null) return [];
        return c.Damage.Select(d => (d.Attacker, d.Damage)).ToList();
    }

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        var instance = context.Instance;
        if (!ReferenceEquals(_instance, instance)) Setup(context);
        _tick = context.TickNumber;
        _nowMs = context.SimTimeMs;
        _context = context;

        HandleIntents(context);
        for (var i = 0; i < _ordered.Count; i++)
        {
            var entity = _ordered[i].Entity;
            if (entity.Stats is { } stats && entity.Vitals is { } vitals)
            {
                vitals.Sync(stats);
                vitals.EndRestore();
                entity.Cooldowns?.Advance(_nowMs);
                // A player carrying at least inventory.burdened_percent of its weight limit does not regenerate (ARCHITECTURE §6.8).
                if (!entity.Dead && entity.Load == WeightStates.Normal) Regenerate(_ordered[i], vitals, stats, context.DeltaMs);
            }
        }
        TickStatuses();
        if (_slay) SlayInSafeZones(context);
        ResolveRequests(context);
        ResolveSkills(context);
        ResolveDuoSkills(context);
        ResolveTriggers(context);
        ResolveAuras();
        ResolveZones();
        UseItems();
        RunChases(context);
        ExpireItems(context);
        RefreshStatusLooks();
    }

    // ---- regeneration -------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Natural regeneration for one living combatant for one tick: <c>hp_regen</c> / <c>sp_regen</c> points per second of simulated time,
    /// paused until <c>regen.out_of_combat_delay_ms</c> after its last attack dealt or taken, never above max. The fractions of a point are
    /// carried, so the total follows the rate exactly whatever the tick length. Allocates nothing.
    /// </summary>
    private void Regenerate(Combatant c, Vitals vitals, StatSheet stats, int deltaMs)
    {
        if (_nowMs < c.RegenResumeMs) return;
        var hp = Regeneration.Step(ref c.HpFraction, stats.Get(HpRegenStat), deltaMs, vitals.Hp, vitals.MaxHp);
        if (hp != vitals.Hp)
        {
            vitals.Hp = hp;
            // Healed back to full: for a monster the damage race restarts, as when a hit leaves it at full HP.
            if (hp >= vitals.MaxHp && c.Entity.Kind == EntityKind.Monster) ReleaseLog(c);
        }
        vitals.Sp = Regeneration.Step(ref c.SpFraction, stats.Get(SpRegenStat), deltaMs, vitals.Sp, vitals.MaxSp);
    }

    /// <summary>
    /// A monster is back home (<see cref="MonsterReturned"/>): its damage shares reset, and with <c>ai.heal_on_return</c> it is healed. T-1018: a monster
    /// with phases that is healed this way starts over: every status it has ends (<c>removed</c>), what its phases gave it and what players put on it
    /// alike, as the AI forgets the phases it fired. Without <c>heal_on_return</c> it keeps its HP, its phases and its statuses.
    /// </summary>
    private void OnReturned(MonsterReturned e)
    {
        if (!_combatants.TryGetValue(e.Monster.Value, out var c) || c.Entity.Dead) return;
        ReleaseLog(c);
        if (!_content.Balance.Ai.HealOnReturn) return;
        if (c.Def is { Phases.Count: > 0 } && c.Entity.Statuses is { IsEmpty: false }) _runner!.EndAll(c.Entity.Id.Value, StatusEndReasons.Removed);
        if (c.Entity.Vitals is { } vitals)
        {
            if (c.Entity.Stats is { } stats) vitals.Sync(stats);   // the statuses that ended may have changed its max HP
            vitals.Hp = vitals.MaxHp;
        }
    }

    // ---- setup and bookkeeping -----------------------------------------------------------------------------------------------------

    private void Setup(TickContext context)
    {
        var instance = context.Instance;
        _instance = instance;
        _resolver = new CombatResolver(_content.Rules, context.Random);
        _host = new EffectHost(this);
        _runner = new EffectRunner(_content.Rules, _content.Effects, _host, context.Random);
        var grid = instance.Grid;
        _safe = new bool[grid.Width * grid.Height];
        foreach (var zone in grid.Zones)
        {
            if (zone.Kind != ZoneKinds.Safe) continue;
            for (var y = Math.Max(0, zone.Area.Y); y < Math.Min(grid.Height, zone.Area.Y + zone.Area.H); y++)
            for (var x = Math.Max(0, zone.Area.X); x < Math.Min(grid.Width, zone.Area.X + zone.Area.W); x++)
                _safe[y * grid.Width + x] = true;
        }
        _slay = _content.SlayMaps.TryGetValue(instance.MapId, out _slayGuard);
        _teams = _content.TeamMaps.Contains(instance.MapId);
        _pvpPercent = _content.Balance.War.PvpDamagePercent;

        var events = instance.Events;
        events.Subscribe<EntityEnteredMap>(OnEntered);
        events.Subscribe<EntityLeftMap>(OnLeft);
        events.Subscribe<AttackRequested>(e => _requests.Add(e));
        events.Subscribe<MovementStarted>(OnMovementStarted);
        events.Subscribe<MovementStopped>(OnMovementStopped);
        events.Subscribe<MoveRejected>(OnMoveRejected);
        events.Subscribe<MonsterReturned>(OnReturned);
        events.Subscribe<SkillRequested>(e => _skillRequests.Add(e));
        events.Subscribe<SkillCostResolved>(e => _skillCostAnswers[e.Player.Value] = e.Reason is null);
        events.Subscribe<ItemUsed>(e => _itemUses.Add(e));
        events.Subscribe<DialogueEffectsRequested>(e => _dialogueEffects.Add(e));
        events.Subscribe<QuestRewardsRequested>(e => _questRewards.Add(e.Player));
        events.Subscribe<Triggers.TriggerFired>(e => _triggersFired.Add(e));
        events.Subscribe<Auras.AuraCovered>(e => _auraChanges.Add(new AuraChange(e.Bearer.Value, e.Target.Value, e.StatusId, e.Level)));
        events.Subscribe<Auras.AuraUncovered>(e => _auraChanges.Add(new AuraChange(0, e.Target.Value, e.StatusId, 0)));
        events.Subscribe<StatusHoldRequested>(e => _auraChanges.Add(new AuraChange(e.Target.Value, e.Target.Value, e.StatusId, 1, Math.Max(1, e.Stacks))));   // T-1023: its own bearer, at a count
        events.Subscribe<GroundZones.ZoneTriggered>(e => _zoneRuns.Add(e));
        events.Subscribe<Duo.DuoSkillRequested>(e => _duoSkills.Add(e));
        events.Subscribe<Autopilot.SupportShareChanged>(e =>
        {
            // T-1097: the anti-leech guard, as the autopilot judges it.
            if (e.Earns) _withheld.Remove(e.Player.Value);
            else _withheld.Add(e.Player.Value);
        });

        // Entities that were there before combat first ran (tests, a system added late) join now.
        foreach (var entity in instance.Entities) Track(entity);
    }

    /// <summary>Melee (range 1 or less) needs no line of sight; a ranged attack needs it from cell to cell (ARCHITECTURE §4).</summary>
    private bool InSight(GridCell from, GridCell to, int range) => range <= 1 || LineOfSight.HasLineOfSight(_instance!.Grid, from, to);

    private bool InSafeZone(GridCell cell)
    {
        var grid = _instance!.Grid;
        return grid.InBounds(cell.X, cell.Y) && _safe[cell.Y * grid.Width + cell.X];
    }

    private void OnEntered(EntityEnteredMap e)
    {
        if (!_instance!.TryGetEntity(e.Entity, out var entity)) return;
        Track(entity);
        SetUpPlayerSkills(entity);
        if (entity.Kind == EntityKind.Player && _progressions.TryGet(entity.Id, out var progression) && progression.OwedRewards.Count > 0) _questRewards.Add(entity.Id);
        entity.Statuses?.ResumeCooldowns(_nowMs);   // nothing after a same-map warp, which never suspended them
        // Statuses timed on another map's clock end on arrival (StatusEndReasons.Warped); a same-map warp keeps them.
        if (entity.Statuses is { } set && !string.Equals(set.MapId, _instance.MapId, StringComparison.Ordinal))
        {
            if (!set.IsEmpty && _combatants.ContainsKey(entity.Id.Value)) _runner!.EndAll(entity.Id.Value, StatusEndReasons.Warped);
            set.MapId = _instance.MapId;
            RefreshLook(entity);
        }
    }

    /// <summary>Starts tracking a player or monster with stats: vitals full if it has none yet (they travel with it across warps).</summary>
    private void Track(Entity entity)
    {
        if (entity.Kind is not (EntityKind.Player or EntityKind.Monster) || entity.Stats is null) return;
        if (_combatants.ContainsKey(entity.Id.Value)) return;
        entity.Vitals ??= new Vitals(entity.Stats);
        MonsterDef? def = null;
        if (entity.Kind == EntityKind.Monster && entity.DefinitionId is { } id) _content.Monsters.TryGet(id, out def);
        var combatant = new Combatant(entity, def);
        _combatants.Add(entity.Id.Value, combatant);
        var index = _ordered.BinarySearch(combatant, CombatantOrder.Instance);
        _ordered.Insert(index < 0 ? ~index : index, combatant);
        if (entity.Kind == EntityKind.Player) _progressions.GetOrCreate(entity.Id, _newCharacter);
    }

    private void OnLeft(EntityLeftMap e)
    {
        // A same-map warp leaves and re-enters at once: only forget an entity that is really gone from this instance.
        if (_instance!.TryGetEntity(e.Entity, out _)) return;
        _withheld.Remove(e.Entity.Value);   // T-1097: a support run ends on leaving
        if (_combatants.Remove(e.Entity.Value, out var combatant))
        {
            combatant.Entity.Cooldowns?.Suspend();   // the next map has its own clock
            combatant.Entity.Statuses?.SuspendCooldowns(_nowMs);   // on_lethal cooldowns travel as time left (T-1002)
            _ordered.RemoveAt(_ordered.BinarySearch(combatant, CombatantOrder.Instance));
            ReleaseLog(combatant);
        }
        if (_chaseById.TryGetValue(e.Entity.Value, out var chase)) Drop(chase);
        if (e.Kind == EntityKind.Player && _instance.World.LocationOf(e.Entity) is null) _progressions.Release(e.Entity);
    }

    // ---- intents ---------------------------------------------------------------------------------------------------------------------

    private void HandleIntents(TickContext context)
    {
        var intents = context.Intents;
        for (var i = 0; i < intents.Count; i++)
        {
            if (!_instance!.TryGetEntity(intents[i].Entity, out var entity)) continue;   // the router already vetted this
            switch (intents[i])
            {
                case AttackTarget attack: Start(context, entity, attack.Target); break;
                case StopAttack:
                    if (_chaseById.TryGetValue(entity.Id.Value, out var chase)) End(context, chase, AttackReasons.Cancelled);
                    break;
                case Respawn: Revive(context, entity); break;
                case Admin.StaffUnstick unstick: Unstick(context, entity, unstick); break;
                case UseSkill use: StartSkill(context, entity, use); break;
                case LearnSkill learn: Learn(context, entity, learn.SkillId); break;
                case ChangeJob change: ChangeJobOf(context, entity, change.JobId); break;
                case RaiseStat raise: RaiseStatOf(context, entity, raise.StatId, raise.Amount); break;
            }
        }
    }

    private void Start(TickContext context, Entity player, EntityId targetId)
    {
        var reason = CanStart(player, targetId);
        if (reason is not null)
        {
            Refuse(context, player.Id, targetId, reason);
            return;
        }
        if (_chaseById.TryGetValue(player.Id.Value, out var running) && running.Cast is not null) End(context, running, AttackReasons.Cancelled);   // a new order cancels a cast
        if (!_chaseById.TryGetValue(player.Id.Value, out var chase))
        {
            chase = _chasePool.Count > 0 ? _chasePool.Pop() : new Chase();
            chase.Reset(player);
            _chaseById.Add(player.Id.Value, chase);
            var index = _chases.BinarySearch(chase, ChaseOrder.Instance);
            _chases.Insert(index < 0 ? ~index : index, chase);
        }
        chase.Target = targetId;
        chase.EndReason = null;
        chase.NextRepathMs = _nowMs;
        context.Publish(new AttackStarted(player.Id, targetId));
    }

    private string? CanStart(Entity player, EntityId targetId)
    {
        if (player.Kind != EntityKind.Player || !_combatants.ContainsKey(player.Id.Value)) return AttackReasons.InvalidTarget;
        if (targetId == player.Id) return AttackReasons.InvalidTarget;
        if (!_instance!.TryGetEntity(targetId, out var target)) return AttackReasons.TargetGone;
        // An enemy is a combatant of another side (T-1026, ADR-007): a monster of the wild, and on a map where teams fight a player of the other team or
        // its summon. A player's own side is never a target: no friendly fire, and outside such a map every player is of one side.
        if (target.Kind is not (EntityKind.Monster or EntityKind.Player) || target.Side == player.Side || !_combatants.ContainsKey(targetId.Value)) return AttackReasons.InvalidTarget;
        if (target.Dead) return AttackReasons.TargetDead;
        if (InSafeZone(player.Cell)) return AttackReasons.SafeZone;
        if (player.Load == WeightStates.Overweight) return AttackReasons.Overweight;
        if (player.CannotAttack) return AttackReasons.CannotAttack;
        return null;
    }

    /// <summary>
    /// Where <paramref name="player"/> comes back after death and where a <c>teleport</c> <c>to_save_point</c> takes it (T-601): the save point an NPC set
    /// (<c>set_save_point</c>), else the respawn point of the map it is on.
    /// </summary>
    internal (string MapId, GridCell Cell) SavePointOf(Entity player) =>
        _savePoints is not null && _savePoints.TryGet(player.Id, out var point) ? (point.MapId, point.Cell) : _content.RespawnPointFor(_instance!.MapId);

    /// <summary>A dead player comes back at its save point (see <see cref="SavePointOf"/>) with <c>death.respawn_hp_percent</c> of its max HP.</summary>
    private void Revive(TickContext context, Entity player)
    {
        if (player.Kind != EntityKind.Player || !player.Dead) return;
        if (player.RespawnNotBeforeMs > _nowMs) return;   // T-1026: a war's respawn delay is not over; the war system asks again when it is
        // T-1020: a player who dies inside a private instance comes back inside it, at the map's respawn cell, whatever its save point: a wipe does not end the run.
        // T-1026: a fighter with a base of its own (its team's) comes back there.
        var (mapId, cell) = _instance!.Private is null ? SavePointOf(player)
            : player.RespawnOverride is { } own && _instance.Grid.IsWalkable(own.X, own.Y) ? (_instance.MapId, own)
            : _content.RespawnPointFor(_instance.MapId);
        Revive(context, player, _content.Balance.Death.RespawnHpPercent, mapId, cell);
    }

    /// <summary>
    /// A dead player lives again on <paramref name="cell"/> of <paramref name="mapId"/> with <paramref name="hpPercent"/> of its max HP, at least 1 HP: the respawn at
    /// the save point, and the <c>revive</c> effect where the player lies (T-1019). A warp either way (to its own cell too), so the owner gets a fresh view.
    /// </summary>
    private void Revive(TickContext context, Entity player, int hpPercent, string mapId, GridCell cell)
    {
        if (player.Kind != EntityKind.Player || !player.Dead || player.Vitals is not { } vitals || player.Stats is not { } stats) return;
        vitals.Sync(stats);
        var hp = (int)Math.Max(1, (long)vitals.MaxHp * hpPercent / 100);
        vitals.Hp = Math.Min(hp, Math.Max(1, vitals.MaxHp));
        player.Dead = false;
        context.Warp(player.Id, mapId, cell);
        context.Publish(new PlayerRespawned(player.Id, mapId, cell, vitals.Hp));
    }

    /// <summary>
    /// T-806: staff move a stuck player to its save point (<see cref="SavePointOf"/>), as a respawn would: any fight it was in ends, and a dead one comes back there. The step's values are
    /// where it was and where it goes (the warp lands at the end of this tick).
    /// </summary>
    private void Unstick(TickContext context, Entity player, Admin.StaffUnstick unstick)
    {
        if (!unstick.TryStart()) return;
        if (player.Kind != EntityKind.Player)
        {
            unstick.Complete(Admin.AdminStepResult.Refused(Game.Shared.Vocabulary.AdminErrors.UnknownTarget));
            return;
        }
        var values = new Dictionary<string, object?> { ["from_map"] = player.MapId, ["from_x"] = player.Cell.X, ["from_y"] = player.Cell.Y, ["dead"] = player.Dead };
        if (_chaseById.TryGetValue(player.Id.Value, out var chase)) End(context, chase, AttackReasons.Cancelled);
        var (mapId, cell) = SavePointOf(player);
        if (player.Dead) Revive(context, player);
        else context.Warp(player.Id, mapId, cell);
        values["to_map"] = mapId;
        values["to_x"] = cell.X;
        values["to_y"] = cell.Y;
        unstick.Complete(Admin.AdminStepResult.Ok(values));
    }

    // ---- monster attack requests ----------------------------------------------------------------------------------------------------

    private void ResolveRequests(TickContext context)
    {
        (_requests, _resolving) = (_resolving, _requests);
        for (var i = 0; i < _resolving.Count; i++)
        {
            var request = _resolving[i];
            var reason = Check(request, out var attacker, out var target);
            if (reason is null) Strike(context, attacker!, target!);
            else Refuse(context, request.Attacker, request.Target, reason);
        }
        _resolving.Clear();
    }

    /// <summary>
    /// Re-checks a monster's request on the tick it is resolved: both alive here, the target hittable, within the request's range, and for a
    /// ranged attack with line of sight.
    /// </summary>
    private string? Check(AttackRequested request, out Combatant? attacker, out Combatant? target)
    {
        target = null;
        if (!_combatants.TryGetValue(request.Attacker.Value, out attacker) || attacker.Entity.Dead) return AttackReasons.AttackerDead;
        if (attacker.Entity.CannotAttack) return AttackReasons.CannotAttack;
        if (!_combatants.TryGetValue(request.Target.Value, out target)) return AttackReasons.TargetGone;
        if (target.Entity.Dead) return AttackReasons.TargetDead;
        if (target.Entity == attacker.Entity) return AttackReasons.InvalidTarget;
        if (target.Entity.Kind == EntityKind.Player && InSafeZone(target.Entity.Cell)) return AttackReasons.SafeZone;
        if (attacker.Entity.ReachTo(target.Entity) > request.Range) return AttackReasons.OutOfRange;   // T-1043: body edge to body edge
        if (!InSight(attacker.Entity.Cell, target.Entity.Cell, request.Range)) return AttackReasons.NoLineOfSight;
        return null;
    }

    // ---- player auto-attack -----------------------------------------------------------------------------------------------------------

    private void RunChases(TickContext context)
    {
        // End() removes from the list, so walk a snapshot of the count backwards-safe: index only advances when the chase survives.
        for (var i = 0; i < _chases.Count;)
        {
            var chase = _chases[i];
            if (Pursue(context, chase)) i++;
        }
    }

    /// <summary>One player's auto-attack for one tick. False when it ended (and was removed from the list).</summary>
    private bool Pursue(TickContext context, Chase chase)
    {
        var player = chase.Player;
        if (chase.Cast is not null) return PursueCast(context, chase);
        if (player.Dead) return End(context, chase, AttackReasons.AttackerDead);
        if (chase.EndReason is { } ended) return End(context, chase, ended);
        if (!_combatants.TryGetValue(chase.Target.Value, out var target)) return End(context, chase, AttackReasons.TargetGone);
        if (target.Entity.Dead) return End(context, chase, AttackReasons.TargetDead);
        if (target.Entity.Side == player.Side) return End(context, chase, AttackReasons.InvalidTarget);   // T-1026: the match ended, or one of the two changed team
        if (!_combatants.TryGetValue(player.Id.Value, out var self)) return End(context, chase, AttackReasons.AttackerDead);
        if (player.Load == WeightStates.Overweight) return End(context, chase, AttackReasons.Overweight);
        // A stun pauses the auto-attack (it keeps its target): no swing while prevents_attack holds, no walking while prevents_move does.
        if (player.CannotAttack) return true;

        // An equipped weapon brings its own range; unarmed is combat.player_attack_range.
        var range = player.Weapon?.AttackRange ?? _content.Balance.Combat.PlayerAttackRange;
        // Out of range or, for a ranged attack, out of sight: walk closer (toward the target's cell) the same way.
        // T-1043: the range is counted to the target's body (its hit radius), so the walk toward its cell ends at its edge.
        if (player.ReachTo(target.Entity) <= range && InSight(player.Cell, target.Entity.Cell, range))
        {
            if (chase.Goal is not null && (chase.Walking || chase.MovePending(_tick))) Stop(context, chase);
            player.Facing = GridDirection.Facing(player.Cell, target.Entity.Cell) ?? player.Facing;
            // In a safe zone it neither hits nor can be hit; it keeps the target and swings once it steps out.
            // T-1026: nor does it hit a player who stands in one (a monster's request is refused the same way).
            if (!InSafeZone(player.Cell) && !(target.Entity.Kind == EntityKind.Player && InSafeZone(target.Entity.Cell)) && Ready(self)) Strike(context, self, target);
            return true;
        }

        if (_nowMs < chase.NextRepathMs || player.CannotMove) return true;
        var walkingThere = chase.Goal is { } goal && Same(goal, target.Entity.Cell) && (chase.Walking || chase.MovePending(_tick));
        if (walkingThere) return true;
        Move(context, chase, target.Entity.Cell);
        chase.NextRepathMs = _nowMs + _content.Balance.Combat.PlayerRepathIntervalMs;
        return true;
    }

    /// <summary>True when the attacker's next auto-attack is due at its aspd (attacks per second); schedules the one after it.</summary>
    private bool Ready(Combatant attacker)
    {
        var aspd = attacker.Entity.Stats?.Get(AspdStat) ?? 0;
        if (!(aspd > 0) || _nowMs < attacker.NextAttackMs) return false;
        // As in the monster AI: late by less than a tick is tick rounding, so count from the due time and the average rate is exactly aspd;
        // later than that it was not attacking, so count from now and nothing is banked.
        var from = _nowMs - attacker.NextAttackMs < TickRate.IntervalMs ? attacker.NextAttackMs : _nowMs;
        attacker.NextAttackMs = from + 1000.0 / aspd;
        return true;
    }

    private void Move(TickContext context, Chase chase, GridCell cell)
    {
        chase.PreviousGoal = chase.Goal;
        chase.Goal = cell;
        chase.MoveIssuedTick = _tick;
        context.Instance.TryEnqueue(new MoveTo(chase.Player.Id, cell));
    }

    private void Stop(TickContext context, Chase chase)
    {
        chase.PreviousGoal = chase.Goal;
        chase.Goal = null;
        chase.MoveIssuedTick = _tick;
        chase.StopIssuedTick = _tick;
        context.Instance.TryEnqueue(new StopMove(chase.Player.Id));
    }

    /// <summary>Ends an auto-attack with <see cref="AttackStopped"/>; always returns false (for <see cref="Pursue"/>).</summary>
    private bool End(TickContext context, Chase chase, string reason)
    {
        if (chase.Cast is not null)
            return AbortCast(context, chase, null, reason == AttackReasons.Cancelled ? CastResults.Cancelled : CastResults.Interrupted);
        context.Publish(new AttackStopped(chase.Player.Id, chase.Target, reason));
        Drop(chase);
        return false;
    }

    private void Drop(Chase chase)
    {
        _chaseById.Remove(chase.Player.Id.Value);
        _chases.RemoveAt(_chases.BinarySearch(chase, ChaseOrder.Instance));
        chase.Reset(null);
        _chasePool.Push(chase);
    }

    // The movement events tell combat whether a player's walk is its own chase or the player's new order (which ends the attack). A move
    // combat sent is known two ticks later (drained next tick, its event dispatched at the end of that tick), so the last two goals count.

    private void OnMovementStarted(MovementStarted e)
    {
        if (!_chaseById.TryGetValue(e.Entity.Value, out var chase)) return;
        if (Same(chase.Goal, e.Goal) || (chase.MovePending(_tick) && Same(chase.PreviousGoal, e.Goal))) chase.Walking = true;
        else chase.EndReason ??= AttackReasons.Cancelled;   // the player walked somewhere else
    }

    private void OnMovementStopped(MovementStopped e)
    {
        if (!_chaseById.TryGetValue(e.Entity.Value, out var chase)) return;
        chase.Walking = false;
        if (e.Reason == MovementReasons.Cancelled && _tick - chase.StopIssuedTick > 1) chase.EndReason ??= AttackReasons.Cancelled;
    }

    private void OnMoveRejected(MoveRejected e)
    {
        if (_chaseById.TryGetValue(e.Entity.Value, out var chase) && Same(chase.Goal, e.Target)) chase.EndReason ??= AttackReasons.Unreachable;
    }

    // ---- hits and death ---------------------------------------------------------------------------------------------------------------

    /// <summary>Resolves one auto-attack through the resolver and applies it. Allocates nothing but the event.</summary>
    private void Strike(TickContext context, Combatant attacker, Combatant target)
    {
        var result = Resolve(attacker, target);
        Land(context, attacker.Entity.Id, attacker, target, result, fromStatus: false);
    }

    private AttackResult Resolve(Combatant attacker, Combatant target)
    {
        var a = _attack;
        a.Attacker = attacker.Entity.Stats!;
        a.Defender = target.Entity.Stats!;
        var weapon = attacker.Entity.Weapon;   // players: set by the inventory; monsters have none
        a.WeaponAtk = weapon?.WeaponAtk ?? 0;
        a.Refine = weapon?.Refine ?? 0;
        a.Effect = null;
        a.SkillLevel = 0;
        a.AttackerElement = weapon is not null ? weapon.Element : ElementOf(attacker.Def);
        a.DefenderElement = ElementOf(target.Def);
        a.DefenderRace = target.Def is { Race.Length: > 0 } race ? race.Race : null;
        a.DefenderSize = target.Def is { Size.Length: > 0 } size ? size.Size : null;
        a.AlwaysHits = false;
        a.AttackerHpPercent = attacker.Entity.Vitals?.HpPercent ?? AttackContext.FullHpPercent;
        a.DefenderHpPercent = target.Entity.Vitals?.HpPercent ?? AttackContext.FullHpPercent;
        a.Distance = attacker.Entity.ReachTo(target.Entity);
        a.CarriedWeight = attacker.Entity.CarriedWeight;
        return _resolver!.Resolve(a);
    }

    /// <summary>
    /// Applies a resolved hit (an auto-attack, a <c>damage</c> effect or a status tick) to <paramref name="target"/>: the one HP, <see cref="DamageDealt"/>, death and
    /// EXP-share path. <paramref name="attacker"/> is null when the source is no longer on this map (a status ticking after its applier left): the
    /// hit still lands, with <paramref name="attackerId"/> as the source and killer, but earns no EXP share.
    /// </summary>
    /// <remarks>
    /// <b>Damage intake</b> (T-1002, ARCHITECTURE §6.3): the target's statuses act on the damage first (<see cref="EffectRunner.TakeDamage"/>: immune, redirect,
    /// absorb, lethal, in that order), and only what is left reaches its HP and is the <see cref="DamageDealt"/> amount. A <paramref name="redirected"/> landing
    /// is the share a <c>redirect</c> status sent here: it is not an attack on this target (no <c>on_struck</c>, never redirected again, not counted in
    /// <see cref="Resolved"/>). The EXP share counts the HP a monster really lost to each player's hits, so absorbed damage earns none and redirected damage
    /// earns it on the monster that took it. Allocates nothing for a target without such statuses.
    /// </remarks>
    /// <returns>The HP the target lost to it (T-1003: what a leech takes its share of, and what breaks a <c>breaks_on_damage</c> status when above 0).</returns>
    /// <param name="skill">T-1092: the skill whose effects dealt it (told with the hit, for the client's effect), or null.</param>
    private int Land(TickContext context, EntityId attackerId, Combatant? attacker, Combatant target, AttackResult result, bool fromStatus, bool redirected = false, string? skill = null)
    {
        if (!redirected) Resolved++;
        var resume = _nowMs + _content.Balance.Regen.OutOfCombatDelayMs;   // any resolved attack, a miss too, is combat for both
        if (attacker is not null && !fromStatus)
        {
            attacker.RegenResumeMs = resume;
            attacker.Entity.InCombatUntilMs = resume;
        }
        target.RegenResumeMs = resume;
        target.Entity.InCombatUntilMs = resume;
        var targetId = target.Entity.Id;
        // T-1026 (ADR-007): on a map where teams fight, what a player-side attacker deals to a player-side target is scaled by war.pvp_damage_percent: the one
        // PvP scale, on top of the formulas monsters are fought with. A redirected share was scaled when it was dealt; a source that has left such a map
        // was a player (no monster leaves).
        var dealt = result.Damage;
        if (_teams && !redirected && dealt > 0 && target.Entity.OnPlayerSide && (attacker is null || (attacker.Entity.OnPlayerSide && !ReferenceEquals(attacker.Entity, target.Entity))))
            dealt = Game.Shared.War.WarRules.PvpDamage(dealt, _pvpPercent);
        var intake = target.Entity.Statuses is { Intakes: true }
            ? _runner!.TakeDamage(attackerId.Value, targetId.Value, dealt, fromStatus, redirected)
            : new DamageIntake(dealt);
        var vitals = target.Entity.Vitals!;
        var before = vitals.Hp;   // read after the intake: a redirect landed on someone else meanwhile
        vitals.Hp = (int)Math.Clamp((long)before - intake.Damage, 0, Math.Max(before, vitals.MaxHp));
        if (target.Entity.Kind == EntityKind.Monster)
        {
            if (vitals.Hp >= vitals.MaxHp) ReleaseLog(target);                                    // back to full: the damage race restarts
            else if (attacker?.Entity.Kind == EntityKind.Player && before > vitals.Hp) Credit(target, attackerId, before - vitals.Hp);
        }
        var outcome = intake.Immune ? HitResults.Immune
            : intake.Damage == 0 && dealt > 0 ? HitResults.Absorbed
            : redirected ? HitResults.Redirected
            : fromStatus ? HitResults.Status : !result.Hit ? HitResults.Miss : result.Crit ? HitResults.Crit : HitResults.Hit;
        var lost = Math.Max(0, before - vitals.Hp);
        // T-1006: an attack (not a tick, not a redirected share) that took HP with an element multiplier above 1 is a hit on a weakness.
        var weakness = lost > 0 && !fromStatus && !redirected && result.Hit && result.Multiplier > 1;
        context.Publish(new DamageDealt(attackerId, targetId, intake.Damage, outcome, vitals.Hp, weakness, fromStatus || redirected ? null : skill));
        // T-1003: a status with breaks_on_damage (a sleep) ends when its bearer really lost HP; death ends every status anyway.
        if (lost > 0 && vitals.Hp > 0 && target.Entity.Statuses is { BreaksOnDamage: true }) _runner!.BreakOnDamage(targetId.Value);
        if (intake.Prevented is { } saved) _runner!.RunLethal(attackerId.Value, targetId.Value, saved);   // at 1 HP: its on_lethal runs now
        if (vitals.Hp == 0 && !target.Entity.Dead) Die(context, target, attackerId);
        else if (!fromStatus && !redirected && result.Hit && !target.Entity.Dead && target.Entity.Statuses is { Strikes: true })
            _runner!.RunStruck(attackerId.Value, targetId.Value);
        return lost;
    }

    private static string? ElementOf(MonsterDef? def) => def is { Element.Length: > 0 } ? def.Element : null;

    private void Credit(Combatant monster, EntityId attacker, long damage)
    {
        var log = monster.Damage ??= _logPool.Count > 0 ? _logPool.Pop() : new List<DamageShare>();
        for (var i = 0; i < log.Count; i++)
        {
            if (log[i].Attacker != attacker) continue;
            log[i] = new DamageShare(attacker, log[i].Damage + damage);
            return;
        }
        log.Add(new DamageShare(attacker, damage));
    }

    private void ReleaseLog(Combatant combatant)
    {
        if (combatant.Damage is not { } log) return;
        log.Clear();
        _logPool.Push(log);
        combatant.Damage = null;
    }

    private void Die(TickContext context, Combatant dead, EntityId killer)
    {
        var entity = dead.Entity;
        entity.Dead = true;   // movement stops it (MovementStopped "died"); the AI and the router ignore it from now on
        _runner!.EndAll(entity.Id.Value, StatusEndReasons.Died);   // every status ends on death, its modifiers with it
        context.Publish(new EntityDied(entity.Id, killer, entity.Kind, entity.Kind == EntityKind.Player ? null : entity.DefinitionId, entity.Cell));
        if (entity.Kind == EntityKind.Player)
        {
            if (!_teams) Penalize(context, entity);   // T-1026: a death on a map where teams fight costs no EXP
            return;
        }
        if (dead.Def is { } def) Reward(context, dead, def);
        ReleaseLog(dead);
    }

    /// <summary>
    /// T-1017, <c>safe_zone_monsters: slay</c> (ARCHITECTURE §6.7): every living monster that is not on the players' side and stands in a safe zone dies now, whatever
    /// brought it there (a chase, a knockback, a pull). It is credited to no one: its <see cref="EntityDied"/> has no killer, no <c>MonsterKilled</c> is raised (no
    /// quest credit), no EXP is split and no drop is rolled, and nothing saves it (it is not damage: no <c>immune</c>, shield or <c>on_lethal</c> is asked). The
    /// spawner replaces it like any dead monster. <see cref="MonsterSlain"/> tells who wants to show it. One bounds check per monster and tick; allocates only on a death.
    /// </summary>
    private void SlayInSafeZones(TickContext context)
    {
        for (var i = 0; i < _ordered.Count; i++)
        {
            var entity = _ordered[i].Entity;
            if (entity.Kind != EntityKind.Monster || entity.Dead || entity.OnPlayerSide || !InSafeZone(entity.Cell)) continue;
            var hp = entity.Vitals?.Hp ?? 0;
            if (entity.Vitals is { } vitals) vitals.Hp = 0;
            entity.Dead = true;
            _runner!.EndAll(entity.Id.Value, StatusEndReasons.Died);
            context.Publish(new EntityDied(entity.Id, null, entity.Kind, entity.DefinitionId, entity.Cell));
            context.Publish(new MonsterSlain(entity.Id, entity.DefinitionId ?? string.Empty, entity.Cell, SlayGuard(entity.Cell), hp));
            ReleaseLog(_ordered[i]);
        }
    }

    /// <summary>The NPC entity of the map's <c>safe_zone_guard_npc_id</c> nearest to <paramref name="cell"/> (the lowest id of several), or null: none named, or none on the map now.</summary>
    private EntityId? SlayGuard(GridCell cell)
    {
        if (_slayGuard is null) return null;
        Entity? best = null;
        var bestDistance = int.MaxValue;
        var entities = _instance!.Entities;
        for (var i = 0; i < entities.Count; i++)
        {
            var entity = entities[i];
            if (entity.Kind != EntityKind.Npc || !string.Equals(entity.DefinitionId, _slayGuard, StringComparison.Ordinal)) continue;
            var distance = GridDistance.Chebyshev(entity.Cell, cell);
            if (distance < bestDistance || (distance == bestDistance && entity.Id.Value < best!.Id.Value)) (best, bestDistance) = (entity, distance);
        }
        return best?.Id;
    }

    /// <summary>The death penalty: <c>death.exp_penalty_percent</c> of the current level's requirement, never more than the EXP it has.</summary>
    private void Penalize(TickContext context, Entity player)
    {
        var percent = _content.Balance.Death.ExpPenaltyPercent;
        if (percent <= 0 || !_progressions.TryGet(player.Id, out var state)) return;
        var table = _content.BaseExpTable.Exp;
        if (state.BaseLevel < 1 || state.BaseLevel > table.Count) return;   // at the max level EXP is always 0
        var loss = _progression.LoseBaseExp(state, table[state.BaseLevel - 1] * percent / 100);
        if (loss <= 0) return;
        context.Publish(new ExpLost(player.Id, loss));
    }

    // ---- EXP and drops ----------------------------------------------------------------------------------------------------------------

    /// <summary>Splits the monster's EXP between the players who damaged it and are still on the map, then rolls its drops.</summary>
    private void Reward(TickContext context, Combatant monster, MonsterDef def)
    {
        _eligible.Clear();
        var log = monster.Damage;
        var count = 0;
        if (log is not null)
        {
            Grow(log.Count);
            for (var i = 0; i < log.Count; i++)
            {
                if (!_instance!.TryGetEntity(log[i].Attacker, out var player) || player.Kind != EntityKind.Player) continue;
                _eligible.Add(player);
                _damage[count++] = log[i].Damage;
            }
        }

        EntityId? owner = null;
        // Kill credit (T-602, ARCHITECTURE §6.7): every player with a damage share who is still on the map, the same players who share the EXP.
        if (def.Id is { Length: > 0 }) context.Publish(new MonsterKilled(monster.Entity.Id, def.Id, monster.Entity.Cell, _eligible.Select(p => p.Id).ToArray()));
        if (count > 0)
        {
            var damage = _damage.AsSpan(0, count);
            var top = 0;
            for (var i = 1; i < count; i++)
                if (damage[i] > damage[top]) top = i;   // ties: the first hitter
            if (!InParties(count))
            {
                ExpSplit.Split(def.BaseExp, damage, _baseShares.AsSpan(0, count));
                ExpSplit.Split(def.JobExp, damage, _jobShares.AsSpan(0, count));
                for (var i = 0; i < count; i++) Grant(context, _eligible[i], monster.Entity, def, damage[i], _baseShares[i], _jobShares[i]);
            }
            else PartyReward(context, monster.Entity, def, count);
            owner = _eligible[top].Id;
        }
        DropLoot(context, monster.Entity, def, owner);
        // T-1021: each player credited with the kill who carries a drop bonus of its own on this run (the dungeon queue's short-role bonus) gets one more
        // roll of the tables at that share of every chance, and what it drops is that player's: its loot is raised, nobody else's is touched.
        // T-1023: a risk mode's drop bonus joins it under the same cap. With any of it in the roll, what the roll drops is pouch loot: only that player may
        // ever take it, and it goes to the pouch whatever the mode is by then, so the bonus cannot be collected by a friend or after switching off.
        for (var i = 0; i < _eligible.Count; i++)
        {
            var events = context.Bonuses.DropRate;
            var run = DungeonQueue.RunBonus.Total(_eligible[i], context.Instance, BonusKinds.DropRate, events);
            var total = RiskModes.RiskBonus.Total(_eligible[i], _content.Risk, BonusKinds.DropRate, run);
            if (total > events) DropLoot(context, monster.Entity, def, _eligible[i].Id, total - events, pouch: total > run);
        }
        _eligible.Clear();
    }

    /// <summary>True when one of the first <paramref name="count"/> eligible players is in a party (T-902); otherwise the kill is split exactly as before parties.</summary>
    private bool InParties(int count)
    {
        if (_parties is not { Any: true } parties) return false;
        for (var i = 0; i < count; i++)
            if (parties.Of(_eligible[i].Id) is not null) return true;
        return false;
    }

    /// <summary>
    /// A kill with a party among the damage dealers (T-902, ARCHITECTURE §6.9). First the EXP is split by damage between the <b>shares</b>: each player in no party, and each party with
    /// its members' damage added up, in first-hit order, exactly as <see cref="ExpSplit"/> splits it between players. A player's share is its own. A party's share goes to the members who
    /// <b>share</b> it (alive, on this instance, within <c>party.exp_range</c> of the death cell; in party order): <c>party_exp</c> of it, split evenly. When none of them may (nobody in
    /// range, or their base levels differ by more than <c>party.exp_level_gap</c>), the party's damage dealers split its share by damage, as without a party. A support follower withheld
    /// by the anti-leech guard (T-1097) counts as in no party for the kill: it keeps what its own damage earns and takes no part of the party's. Allocates (a kill is rare).
    /// </summary>
    private void PartyReward(TickContext context, Entity monster, MonsterDef def, int count)
    {
        var shares = new List<(Party.PartyView? Party, List<int> Dealers, long Damage)>();
        for (var i = 0; i < count; i++)
        {
            // T-1097: a withheld support follower (anti-leech) is as if in no party: its own damage is its own share, and it shares nobody else's.
            var party = _withheld.Contains(_eligible[i].Id.Value) ? null : _parties!.Of(_eligible[i].Id);
            var at = party is null ? -1 : shares.FindIndex(s => s.Party?.Id == party.Id);
            if (at < 0)
            {
                shares.Add((party, [i], _damage[i]));
                continue;
            }
            var share = shares[at];
            share.Dealers.Add(i);
            shares[at] = share with { Damage = share.Damage + _damage[i] };
        }
        var damage = shares.Select(s => s.Damage).ToArray();
        var baseShares = new long[shares.Count];
        var jobShares = new long[shares.Count];
        ExpSplit.Split(def.BaseExp, damage, baseShares);
        ExpSplit.Split(def.JobExp, damage, jobShares);
        var rule = _content.PartyExp;
        for (var s = 0; s < shares.Count; s++)
        {
            var (party, dealers, _) = shares[s];
            if (party is null)
            {
                var i = dealers[0];
                Grant(context, _eligible[i], monster, def, _damage[i], baseShares[s], jobShares[s]);
                continue;
            }
            var sharing = new List<Entity>(party.Members.Count);
            int low = int.MaxValue, high = int.MinValue;
            foreach (var member in party.Members)
            {
                if (!_instance!.TryGetEntity(member, out var entity) || entity.Kind != EntityKind.Player || entity.Dead) continue;
                if (GridDistance.Chebyshev(entity.Cell, monster.Cell) > rule.Balance.ExpRange) continue;
                if (_withheld.Contains(member.Value)) continue;   // T-1097: a follower that has not healed or buffed lately does not share
                sharing.Add(entity);
                var level = _progressions.GetOrCreate(member, _newCharacter).BaseLevel;
                low = Math.Min(low, level);
                high = Math.Max(high, level);
            }
            if (sharing.Count == 0 || !rule.Shares(high - low))
            {
                // Nobody may share it: its dealers split it by damage, as without a party.
                var dealt = dealers.Select(i => _damage[i]).ToArray();
                var baseSplit = new long[dealt.Length];
                var jobSplit = new long[dealt.Length];
                ExpSplit.Split(baseShares[s], dealt, baseSplit);
                ExpSplit.Split(jobShares[s], dealt, jobSplit);
                for (var d = 0; d < dealers.Count; d++) Grant(context, _eligible[dealers[d]], monster, def, dealt[d], baseSplit[d], jobSplit[d]);
                continue;
            }
            var spread = high - low;
            var baseEach = new long[sharing.Count];
            var jobEach = new long[sharing.Count];
            Game.Shared.Party.PartyExpRule.Even(rule.Pool(baseShares[s], sharing.Count, spread, _partyContext), baseEach);
            Game.Shared.Party.PartyExpRule.Even(rule.Pool(jobShares[s], sharing.Count, spread, _partyContext), jobEach);
            for (var m = 0; m < sharing.Count; m++)
            {
                long own = 0;
                foreach (var i in dealers)
                    if (_eligible[i].Id == sharing[m].Id) own = _damage[i];
                Grant(context, sharing[m], monster, def, own, baseEach[m], jobEach[m]);
            }
        }
    }

    private void Grow(int count)
    {
        if (_damage.Length >= count) return;
        var size = Math.Max(count, _damage.Length * 2);
        _damage = new long[size];
        _baseShares = new long[size];
        _jobShares = new long[size];
    }

    /// <summary>
    /// Gives one player its share of a kill. The live events' <c>exp</c> and <c>job_exp</c> bonuses (T-1015, <see cref="TickContext.Bonuses"/>) are added here, to the share,
    /// rounded down: the one place every kill's EXP passes, alone or in a party. With no event on the share is unchanged.
    /// </summary>
    private void Grant(TickContext context, Entity player, Entity monster, MonsterDef def, long damage, long baseExp, long jobExp)
    {
        var bonuses = context.Bonuses;
        // T-1023: a risk mode the player has on adds its own exp and job_exp, cut at the events' cap.
        baseExp = Game.Shared.LiveEvents.LiveEventRules.Apply(baseExp, RiskModes.RiskBonus.Total(player, _content.Risk, BonusKinds.Exp, bonuses.Exp));
        jobExp = Game.Shared.LiveEvents.LiveEventRules.Apply(jobExp, RiskModes.RiskBonus.Total(player, _content.Risk, BonusKinds.JobExp, bonuses.JobExp));
        // T-1019: the player's own exp_gain (a status's modify_stat, such as the duo bond's) on top, floored, never below 0; at 0 the share is untouched.
        if (player.Stats is { } sheet && sheet.Get(ExpGainStat) != 0)
        {
            var gain = sheet.GetMultiplier(ExpGainStat);
            baseExp = (long)Math.Floor(baseExp * gain);
            jobExp = (long)Math.Floor(jobExp * gain);
        }
        var state = _progressions.GetOrCreate(player.Id, _newCharacter);
        var jobLevel = state.JobLevel;
        var baseResult = _progression.GainBaseExp(state, baseExp);
        var jobResult = _progression.GainJobExp(state, jobExp);
        context.Publish(new ExpGained(player.Id, monster.Id, def.Id, damage, baseExp, jobExp, state.BaseLevel, state.JobLevel));
        foreach (var change in baseResult.Events) context.Publish(new PlayerProgressed(player.Id, change));
        foreach (var change in jobResult.Events) context.Publish(new PlayerProgressed(player.Id, change));
        if (baseResult.LevelsGained > 0 || jobResult.LevelsGained > 0) Restat(player, state, jobLevel != state.JobLevel);
    }

    /// <summary>
    /// Brings the player's sheet to its new levels (ProgressionRules remarks): base and job level, and the job's stat bonuses re-added with the
    /// new job level. Its vitals then clamp to the new max (a higher max leaves current HP as it is).
    /// </summary>
    private void Restat(Entity player, ProgressionState state, bool jobLevelChanged)
    {
        if (player.Stats is not { } sheet) return;
        sheet.Base.BaseLevel = state.BaseLevel;
        sheet.Base.JobLevel = state.JobLevel;
        if (jobLevelChanged)
        {
            var source = "job:" + state.JobId;
            sheet.Modifiers.RemoveBySource(source);
            _jobContext[FormulaVariables.BaseLevel] = state.BaseLevel;
            _jobContext[FormulaVariables.JobLevel] = state.JobLevel;
            foreach (var bonus in _content.JobBonuses(state.JobId)) sheet.Modifiers.Add(source, bonus, _jobContext);
        }
        player.Vitals?.Sync(sheet);
    }

    /// <summary>
    /// Rolls every drop table of the monster and puts each drop on a walkable cell near the death cell. The live events' <c>drop_rate</c> bonus (T-1015) raises
    /// every entry's chance for the roll.
    /// </summary>
    /// <remarks>
    /// T-1021: with a <paramref name="sharePercent"/> the roll is an extra one at that share of every chance (a carried drop bonus), owned by <paramref name="owner"/>.
    /// T-1023: with <paramref name="pouch"/> its drops are pouch loot (<see cref="GroundItem.Pouch"/>): the owner's for their whole lifetime.
    /// </remarks>
    private void DropLoot(TickContext context, Entity monster, MonsterDef def, EntityId? owner, int sharePercent = 0, bool pouch = false)
    {
        _rolled.Clear();
        var tables = def.DropTableIds;
        for (var i = 0; i < tables.Count; i++)
        {
            if (!_content.TryGetDropTable(tables[i], out var table)) continue;
            if (sharePercent > 0) DropRoller.RollShare(table, context.Random, _rolled, sharePercent);
            else DropRoller.Roll(table, context.Random, _rolled, context.Bonuses.DropRate);
        }
        if (_rolled.Count == 0) return;

        var loot = _content.Balance.Loot;
        var grid = context.Instance.Grid;
        for (var i = 0; i < _rolled.Count; i++)
        {
            var drop = _rolled[i];
            if (!DropRoller.TryPlace(grid, monster.Cell, loot.SpreadRadius, context.Random, out var cell))
            {
                context.Log.Warn($"[{grid.MapId}] no walkable cell near {monster.Cell} for a drop of {drop.ItemId}; it is lost.");
                continue;
            }
            var item = new GroundItem(drop.ItemId, drop.Quantity, monster.Id, owner, _nowMs, _nowMs + (pouch ? loot.LifetimeMs : loot.PriorityMs), _nowMs + loot.LifetimeMs)
            {
                Loot = true,
                Pouch = pouch,
            };
            var id = context.Spawn(EntityKind.Item, cell, Directions.S, e =>
            {
                e.DefinitionId = item.ItemId;
                e.GroundItem = item;
            });
            _groundItems.Enqueue((id, item));
            context.Publish(new ItemDropped(id, item.ItemId, item.Quantity, cell, monster.Id, owner, item.OwnerUntilMs, item.ExpiresAtMs));
        }
        _rolled.Clear();
    }

    /// <summary>Despawns ground items whose lifetime is over. All share one lifetime, so the queue is in expiry order.</summary>
    private void ExpireItems(TickContext context)
    {
        while (_groundItems.Count > 0 && _groundItems.Peek().Item.ExpiresAtMs <= _nowMs)
        {
            var (id, item) = _groundItems.Dequeue();
            // Picked up (T-401) or otherwise removed meanwhile: nothing to do.
            if (!_instance!.TryGetEntity(id, out var entity) || !ReferenceEquals(entity.GroundItem, item)) continue;
            context.Despawn(id);
            context.Publish(new ItemExpired(id, item.ItemId, item.Quantity, entity.Cell));
        }
    }

    private void Refuse(TickContext context, EntityId attacker, EntityId target, string reason)
    {
        _refused[reason]++;
        context.Publish(new AttackRefused(attacker, target, reason));
    }

    private static bool Same(GridCell a, GridCell b) => a.X == b.X && a.Y == b.Y;

    private static bool Same(GridCell? a, GridCell b) => a is { } cell && Same(cell, b);

    private readonly record struct DamageShare(EntityId Attacker, long Damage);

    private sealed class Combatant(Entity entity, MonsterDef? def)
    {
        public readonly Entity Entity = entity;
        public readonly MonsterDef? Def = def;   // null for players
        public double NextAttackMs;              // players' auto-attack timer (monsters are paced by the AI)
        public List<DamageShare>? Damage;        // monsters: HP taken per player since the last full-HP moment, in first-hit order
        public long RegenResumeMs;               // no natural regeneration before this time (the out-of-combat delay after the last attack)
        public double HpFraction;                // regenerated HP not yet worth a whole point, carried to the next tick
        public double SpFraction;
    }

    private sealed class Chase
    {
        private const long Never = -1_000_000;   // a tick long past (not long.MinValue: "tick - Never" must not overflow)

        public Entity Player = null!;
        public EntityId Target;
        public string? EndReason;          // set by the movement handlers: the player moved, or no path leads to the target
        public GridCell? Goal;             // where combat's last MoveTo went (null after a StopMove)
        public GridCell? PreviousGoal;
        public bool Walking;
        public long MoveIssuedTick = Never;
        public long StopIssuedTick = Never;
        public long NextRepathMs;
        public PlayerCast? Cast;           // set when this chase is a skill cast (T-502), not an auto-attack
        public EntityId? InterruptedBy;    // an interrupt effect landed on the running cast (T-1003): it ends when the cast is next looked at

        public bool MovePending(long tick) => tick - MoveIssuedTick <= 1;

        public void Reset(Entity? player)
        {
            Player = player!;
            Target = default;
            EndReason = null;
            Goal = null;
            PreviousGoal = null;
            Walking = false;
            MoveIssuedTick = Never;
            StopIssuedTick = Never;
            NextRepathMs = 0;
            Cast = null;
            InterruptedBy = null;
        }
    }

    private sealed class CombatantOrder : IComparer<Combatant>
    {
        public static readonly CombatantOrder Instance = new();

        public int Compare(Combatant? x, Combatant? y) => x!.Entity.Id.Value.CompareTo(y!.Entity.Id.Value);
    }

    private sealed class ChaseOrder : IComparer<Chase>
    {
        public static readonly ChaseOrder Instance = new();

        public int Compare(Chase? x, Chase? y) => x!.Player.Id.Value.CompareTo(y!.Player.Id.Value);
    }
}
