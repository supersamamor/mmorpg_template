using Game.Content.Simulation;
using Game.Server.Events;
using Game.Server.World;
using Game.Server.World.Aoi;
using Game.Server.World.Combat;
using Game.Server.World.Monsters;
using Game.Shared.Combat;
using Game.Shared.Definitions;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;

namespace Game.Tests.Server;

/// <summary>Test monsters, balance and grids for the combat loop (T-302).</summary>
public static class TestCombat
{
    public const string MapId = "map.test";

    private static readonly Lazy<BalanceSimulator> Simulator = new(() => new BalanceSimulator(TestGrids.SampleContent));

    /// <summary>
    /// The sample balance with test numbers: range 1, re-path every 300 ms, respawn with 50% HP at (1, 1) of the test map, a 10% death
    /// penalty, 3 s loot priority, 10 s item lifetime, spread radius 1.
    /// </summary>
    public static BalanceDef Balance(int penaltyPercent = 10, int spreadRadius = 1, int priorityMs = 3000, int lifetimeMs = 10000,
        int attackRange = 1, int corpseMs = 0, int? regenDelayMs = null, bool healOnReturn = true)
    {
        var sample = TestGrids.SampleContent.Balance;
        return sample with
        {
            Combat = sample.Combat with { PlayerAttackRange = attackRange, PlayerRepathIntervalMs = 300 },
            Death = new DeathBalanceDef { RespawnHpPercent = 50, ExpPenaltyPercent = penaltyPercent, CorpseMs = corpseMs },
            Dialogue = sample.Dialogue with { RefineNeedsService = false },   // the refine service gate has its own tests
            Regen = new RegenBalanceDef { OutOfCombatDelayMs = regenDelayMs ?? sample.Regen.OutOfCombatDelayMs },
            Ai = sample.Ai with { HealOnReturn = healOnReturn },
            Loot = new LootBalanceDef { PriorityMs = priorityMs, LifetimeMs = lifetimeMs, SpreadRadius = spreadRadius },
            NewCharacter = sample.NewCharacter with { StartMapId = MapId, StartX = 1, StartY = 1 },
        };
    }

    /// <summary>A monster with fixed combat stats as overrides, so tests do not depend on the derived formulas.</summary>
    public static MonsterDef Monster(string id, int maxHp = 50, int atk = 10, int def = 0, int hit = 1000, int flee = 0, double aspd = 1,
        double speed = 4, long baseExp = 10, long jobExp = 6, string[]? drops = null, bool aggressive = false, int aggroRange = 0,
        int attackRange = 1, string element = Elements.Neutral, double hpRegen = 0, int chaseRange = 30) => new()
    {
        Id = id,
        Name = id,
        Level = 1,
        Race = MonsterRaces.Formless,
        Size = MonsterSizes.Small,
        Element = element,
        Stats = new Dictionary<string, double>
        {
            [PrimaryStats.Agi] = 1, [DerivedStats.MaxHp] = maxHp, [DerivedStats.Atk] = atk, [DerivedStats.Def] = def, [DerivedStats.Hit] = hit,
            [DerivedStats.Flee] = flee, [DerivedStats.Aspd] = aspd, [DerivedStats.MoveSpeed] = speed, [DerivedStats.Crit] = 0, [DerivedStats.HpRegen] = hpRegen,
        },
        AttackRange = attackRange,
        BaseExp = baseExp,
        JobExp = jobExp,
        DropTableIds = drops ?? [],
        Ai = new MonsterAiDef { Aggressive = aggressive, AggroRange = aggroRange, ChaseRange = chaseRange },
    };

    /// <summary>A drop table of the given entries.</summary>
    public static DropTableDef Drops(string id, params DropEntryDef[] entries) => new() { Id = id, Entries = entries };

    /// <summary>
    /// A new character's sheet (base/job level 1, start stats, start job bonuses), the way the gateway builds it, with test overrides for
    /// aspd and move speed (null keeps the formula) and optional extra overrides.
    /// </summary>
    public static StatSheet PlayerSheet(double? aspd = 2, double? speed = 5, int? flee = null, int? maxHp = null, double? hpRegen = null,
        double? spRegen = null, int? maxSp = null)
    {
        var simulator = Simulator.Value;
        StatSheet sheet;
        lock (simulator)
        {
            var job = TestGrids.SampleContent.Balance.NewCharacter.StartJobId;
            var state = simulator.Progression.NewCharacter(job);
            sheet = simulator.Player(job, state.BaseLevel, state.JobLevel, state.Stats, state.StatPoints, weapon: null).Sheet;
        }
        if (aspd is { } a) sheet.Modifiers.Add("test", DerivedStats.Aspd, ModifierOp.Override, a);
        if (speed is { } s) sheet.Modifiers.Add("test", DerivedStats.MoveSpeed, ModifierOp.Override, s);
        if (flee is { } f) sheet.Modifiers.Add("test", DerivedStats.Flee, ModifierOp.Override, f);
        if (maxHp is { } h) sheet.Modifiers.Add("test", DerivedStats.MaxHp, ModifierOp.Override, h);
        if (hpRegen is { } hr) sheet.Modifiers.Add("test", DerivedStats.HpRegen, ModifierOp.Override, hr);
        if (spRegen is { } sr) sheet.Modifiers.Add("test", DerivedStats.SpRegen, ModifierOp.Override, sr);
        if (maxSp is { } sp) sheet.Modifiers.Add("test", DerivedStats.MaxSp, ModifierOp.Override, sp);
        return sheet;
    }

    /// <summary>A grid from rows (<c>.</c> walkable, <c>#</c> wall) with spawns and safe zones.</summary>
    public static MapGrid Grid(string[] rows, GridSpawn[]? spawns = null, GridRect[]? safe = null)
    {
        var width = rows[0].Length;
        var cells = new byte[width * rows.Length];
        for (var y = 0; y < rows.Length; y++)
        for (var x = 0; x < width; x++)
            cells[y * width + x] = rows[y][x] == '.' ? CellFlagBits.Walkable : CellFlagBits.BlocksLos;
        return MapGrid.Create(new MapGridFile
        {
            MapId = MapId, Width = width, Height = rows.Length, Cells = Convert.ToBase64String(cells), Spawns = spawns ?? [],
            Zones = (safe ?? []).Select(r => new GridZone { Kind = ZoneKinds.Safe, Area = r }).ToArray(),
        });
    }

    public static MapGrid Open(int width, int height, GridSpawn[]? spawns = null, GridRect[]? safe = null) =>
        Grid(Enumerable.Repeat(new string('.', width), height).ToArray(), spawns, safe);

    public static CombatContent Content(MonsterCatalog catalog, BalanceDef balance, IEnumerable<DropTableDef>? drops = null,
        IReadOnlyDictionary<string, (string MapId, GridCell Cell)>? respawns = null, Game.Content.Registry.ContentDatabase? content = null,
        IReadOnlyDictionary<string, string?>? slayMaps = null, IReadOnlySet<string>? teamMaps = null)
    {
        var sample = content ?? TestGrids.SampleContent;   // T-1006: a test's own content set (its jobs, skills and formulas) in place of the sample's
        var tables = sample.Drops.All.ToDictionary(d => d.Id, StringComparer.Ordinal);
        foreach (var d in drops ?? []) tables[d.Id] = d;
        return new CombatContent(CombatRules.Compile(sample.Formulas, sample.Elements, balance.Combat), catalog, balance, tables,
            new ContentProgression(sample), respawns)
        {
            PartyExp = Game.Shared.Party.PartyExpRule.Of(sample.Formulas, balance),   // T-902: the sample's party_exp
            SlayMaps = slayMaps ?? new Dictionary<string, string?>(),                 // T-1017: the maps whose safe zones slay monsters (none unless a test says so)
            TeamMaps = teamMaps ?? new HashSet<string>(StringComparer.Ordinal),       // T-1026: the maps where teams fight (none unless a test says so)
        };
    }
}

/// <summary>
/// One map running movement, the monster spawner, optionally the monster AI, and combat, with every event recorded with its tick.
/// Monsters and players are added with <see cref="AddMonster"/> / <see cref="AddPlayer"/> and join on the next tick (with full vitals).
/// </summary>
public sealed class CombatRig
{
    public readonly GameWorld World;
    public readonly ListLog Log = new();
    public readonly List<(long Tick, IGameEvent Event)> Events = new();
    public readonly InMemoryProgressionStore Progressions = new();
    public readonly MonsterCatalog Catalog;
    public readonly CombatContent Content;
    public readonly ManualClock Clock = new();   // the world's monotonic clock: a test moves it (T-1019: the duo cooldowns)

    public CombatRig(MapGrid grid, IEnumerable<MonsterDef> monsters, BalanceDef? balance = null, IEnumerable<DropTableDef>? drops = null,
        bool ai = false, ulong seed = 1, AiBalanceDef? aiBalance = null, int bucketSize = 4, int viewRadius = 1,
        Func<ITickSystem, ITickSystem>? wrap = null, bool aoi = false, IReadOnlyDictionary<string, (string MapId, GridCell Cell)>? respawns = null,
        int maxVisible = int.MaxValue, int capHysteresis = 0, CapReservations reservations = default, Game.Shared.Effects.EffectLibrary? effects = null,
        MapGrid[]? moreMaps = null, Game.Server.World.Party.PartyRoster? parties = null, bool triggers = false,
        Game.Content.Registry.ContentDatabase? content = null, bool auras = false, bool zones = false, IReadOnlyDictionary<string, string?>? slayMaps = null,
        Game.Server.World.Duo.DuoRoster? duos = null, Game.Server.World.Duo.DuoContent? duo = null, bool teams = false)
    {
        _mapId = grid.MapId;
        Catalog = effects is null ? TestMonsters.Catalog(monsters.ToArray()) : new MonsterCatalog(monsters.ToArray(), TestMonsters.Catalog().CreateStats, effects);
        Content = TestCombat.Content(Catalog, balance ?? TestCombat.Balance(), drops, respawns, content, slayMaps, teams ? new HashSet<string>(StringComparer.Ordinal) { grid.MapId } : null);   // T-1026: teams: the rig's own map is one where teams fight
        wrap ??= s => s;
        var timings = aiBalance ?? TestMonsters.Ai;
        var pipeline = new SystemPipeline()
            .Add(() => wrap(new MovementSystem(TestGrids.Roomy)))
            .Add(() => wrap(new MonsterSpawnerSystem(Catalog, Content.Balance.Death.CorpseMs)));
        if (ai) pipeline.Add(() => wrap(new MonsterAiSystem(Catalog, timings, bucketSize, viewRadius)));
        pipeline.Add(() => wrap(new CombatSystem(Content, Progressions, null, parties)));
        // T-1006: the trigger system, where the server has it (right after combat).
        if (triggers) pipeline.Add(() => new Game.Server.World.Triggers.TriggerSystem(Content.Effects, Content.Balance.Triggers, Progressions));
        // T-1007: the aura system, where the server has it (after the trigger system).
        if (auras) pipeline.Add(() => new Game.Server.World.Auras.AuraSystem(Content.Effects, Content.Balance.Auras, Progressions, parties));
        // T-1008: the ground zone system, where the server has it (after the aura system).
        if (zones) pipeline.Add(() => wrap(new Game.Server.World.GroundZones.GroundZoneSystem(Content.Effects, Content.Balance.Zones)));
        if (parties is not null) pipeline.Add(() => new Game.Server.World.Party.PartySystem(parties, Content.Balance.Party, 1));   // T-902
        // T-1019: the duo system, where the server has it (beside the party system); it looks at who is near every tick here.
        if (duos is not null) pipeline.Add(() => new Game.Server.World.Duo.DuoSystem(duos, duo ?? Game.Server.World.Duo.DuoContent.None, Progressions, Clock, 1));
        if (aoi) pipeline.Add(() => new AoiSystem(bucketSize, viewRadius, maxVisible, capHysteresis, reservations, timings.HealOnReturn));   // T-1046: as AoiSystem.Create reads it
        World = new GameWorld([grid, .. moreMaps ?? []], pipeline, seed, Clock, Log);
        Instance.Events.SubscribeAll(e => Events.Add((Instance.TickNumber, e)));
    }

    private readonly string _mapId;

    /// <summary>The instance of the rig's own grid (other maps, if any, are in <see cref="World"/>).</summary>
    public MapInstance Instance => World.Instances.First(i => i.MapId == _mapId);

    private IEnumerable<ITickSystem> Unwrapped => Instance.Systems.Select(s => s is IWrappedSystem w ? w.Inner : s);

    public CombatSystem Combat => Unwrapped.OfType<CombatSystem>().Single();

    public Game.Server.World.Triggers.TriggerSystem Triggers => Unwrapped.OfType<Game.Server.World.Triggers.TriggerSystem>().Single();

    public Game.Server.World.Auras.AuraSystem Auras => Unwrapped.OfType<Game.Server.World.Auras.AuraSystem>().Single();

    public Game.Server.World.GroundZones.GroundZoneSystem Zones => Unwrapped.OfType<Game.Server.World.GroundZones.GroundZoneSystem>().Single();

    public MonsterSpawnerSystem Spawner => Unwrapped.OfType<MonsterSpawnerSystem>().Single();

    public long Now => Instance.TickNumber * TickRate.IntervalMs;

    /// <summary>Adds a monster that no spawner owns (it stays dead until the test removes it).</summary>
    public EntityId AddMonster(MonsterDef def, GridCell cell) =>
        World.Spawn(EntityKind.Monster, Instance.MapId, cell, Directions.S, e =>
        {
            e.DefinitionId = def.Id;
            e.Stats = Catalog.CreateStats(def);
            e.HitRadius = def.HitRadius;   // T-1043: as the spawner does
        });

    public EntityId AddPlayer(GridCell cell, StatSheet? sheet = null)
    {
        var stats = sheet ?? TestCombat.PlayerSheet();
        return World.Spawn(EntityKind.Player, Instance.MapId, cell, Directions.S, e => e.Stats = stats);
    }

    public Entity Get(EntityId id) => Instance.TryGetEntity(id, out var e) ? e : throw new InvalidOperationException($"{id} is gone");

    public bool Has(EntityId id) => Instance.TryGetEntity(id, out _);

    public int Hp(EntityId id) => Get(id).Vitals!.Hp;

    public void Send(IIntent intent) => World.TryEnqueue(intent).ShouldBe(EnqueueResult.Accepted);

    /// <summary>Publishes a monster attack request as the AI would (dispatched at the end of the next tick, resolved in the one after).</summary>
    public void Request(EntityId monster, EntityId target, int range = 1) =>
        Instance.Events.Publish(new AttackRequested(monster, target, Get(monster).Cell, Get(target).Cell, range, Now));

    public void Ticks(int n = 1)
    {
        for (var i = 0; i < n; i++) Instance.Tick();
    }

    public void TickUntil(Func<bool> done, int max = 1000, string? what = null)
    {
        for (var i = 0; i < max; i++)
        {
            Instance.Tick();
            if (done()) return;
        }
        throw new ShouldAssertException($"not reached after {max} ticks: {what}");
    }

    public List<T> Of<T>() where T : IGameEvent => Events.Select(e => e.Event).OfType<T>().ToList();

    public List<(long Tick, T Event)> TimedOf<T>() where T : IGameEvent =>
        Events.Where(e => e.Event is T).Select(e => (e.Tick, (T)e.Event)).ToList();
}
