using Game.Content.Registry;
using Game.Server.Events;
using Game.Server.Hosting;
using Game.Server.Net;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Instances;
using Game.Server.World.Inventory;
using Game.Server.World.Quests;
using Game.Shared.Definitions;
using Game.Shared.Progression;
using Game.Shared.Stats;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.Instances;

/// <summary>
/// Content for the private-instance tests (T-1020): a shared hub and one private map, both open rooms. The hub's door (a warp) leads into the dungeon's entry;
/// the dungeon's way out leads back to the hub's exit cell. The dungeon holds one boss, whose death clears it, and four monsters spread by the spawner's random draws.
/// </summary>
internal static class InstanceKit
{
    public const string Hub = "map.t_hub";
    public const string Dungeon = "map.t_dungeon";
    public const string Boss = "monster.t_boss";
    public const string Trash = "monster.t_trash";
    public const string RunQuest = "quest.t_run";
    public const string NamedRunQuest = "quest.t_run_named";
    public const string CheckInQuest = "quest.t_check_in";   // T-1021: a duo_check_in objective, for the duo trial's credit
    public const string BossDrops = "drop.t_boss";           // T-1021: one item, always, when asked for (bossDrops)
    public const string BossDropItem = "item.healing_draught";

    public static readonly GridCell HubStart = new(2, 5);
    public static readonly GridCell Door = new(18, 5);
    public static readonly GridCell Exit = new(15, 5);
    public static readonly GridCell Arrival = new(2, 3);
    public static readonly GridCell WayOut = new(0, 3);
    public static readonly GridCell DungeonRespawn = new(3, 6);
    public static readonly GridCell BossCell = new(13, 3);

    /// <summary>A Monday at 10:00 in Manila (02:00 UTC), no schedule active: the instant the scripted runs use.</summary>
    public static readonly long Day1 = new DateTimeOffset(2026, 11, 10, 2, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    private static MapGrid Grid(string mapId, int width, int height, GridSpawn[] spawns, GridWarp[] warps)
    {
        var cells = new byte[width * height];
        Array.Fill(cells, CellFlagBits.Walkable);
        return MapGrid.Create(new MapGridFile { MapId = mapId, Width = width, Height = height, Cells = Convert.ToBase64String(cells), Spawns = spawns, Warps = warps });
    }

    public static ContentDatabase Build(int maxPlayers = 5, int lifetimeSeconds = 600, int emptyGraceSeconds = 20, int clearedGraceSeconds = 10, string lockout = InstanceLockouts.Daily,
        Func<MapDef, MapDef>? dungeon = null, Func<BalanceDef, BalanceDef>? balance = null, bool liveEvents = false, bool bossDrops = false)
    {
        var sample = TestGrids.SampleContent;
        var grids = new[]
        {
            Grid(Hub, 20, 10, [], [new GridWarp { Cell = Door, TargetMapId = Dungeon, TargetCell = Arrival }]),
            Grid(Dungeon, 16, 8,
            [
                new GridSpawn { MonsterId = Boss, Area = new GridRect(BossCell.X, BossCell.Y, 1, 1), Count = 1, RespawnSeconds = 100_000 },
                new GridSpawn { MonsterId = Trash, Area = new GridRect(6, 0, 6, 8), Count = 4, RespawnSeconds = 100_000 },
            ],
            [new GridWarp { Cell = WayOut, TargetMapId = Hub, TargetCell = Exit }]),
        }.ToDictionary(g => g.MapId, StringComparer.Ordinal);
        var private_ = new MapDef
        {
            Id = Dungeon, Name = "Test Dungeon", Respawn = new CellDef { X = DungeonRespawn.X, Y = DungeonRespawn.Y }, Instance = MapInstanceModes.Party, MaxPlayers = maxPlayers,
            LifetimeSeconds = lifetimeSeconds, EmptyGraceSeconds = emptyGraceSeconds, ClearedGraceSeconds = clearedGraceSeconds, ClearMonsterIds = [Boss], Lockout = lockout,
            Exit = new MapExitDef { MapId = Hub, X = Exit.X, Y = Exit.Y },
        };
        var maps = new[] { new MapDef { Id = Hub, Name = "Test Hub", Respawn = new CellDef { X = HubStart.X, Y = HubStart.Y } }, dungeon is null ? private_ : dungeon(private_) };
        var monsters = new[]
        {
            TestCombat.Monster(Boss, maxHp: 40, atk: 1, speed: 0.5) with { Boss = true, DropTableIds = bossDrops ? [BossDrops] : [] },
            TestCombat.Monster(Trash, maxHp: 8, atk: 1, speed: 0.5),
        };
        var quests = new[]
        {
            new QuestDef { Id = RunQuest, Name = "Run", Steps = [new QuestStepDef { Description = "Clear any dungeon", Objectives = [new ClearDungeonObjective()] }], Rewards = [new CurrencyReward { Amount = 10 }] },
            new QuestDef { Id = CheckInQuest, Name = "Check in", Steps = [new QuestStepDef { Description = "Check in with your duo", Objectives = [new DuoCheckInObjective()] }], Rewards = [new CurrencyReward { Amount = 10 }] },
            new QuestDef { Id = NamedRunQuest, Name = "Named run", Steps = [new QuestStepDef { Description = "Clear the hub", Objectives = [new ClearDungeonObjective { MapId = Hub }] }], Rewards = [new CurrencyReward { Amount = 10 }] },
        };
        var numbers = sample.Balance with { NewCharacter = sample.Balance.NewCharacter with { StartMapId = Hub, StartX = HubStart.X, StartY = HubStart.Y } };
        if (balance is not null) numbers = balance(numbers);
        var drops = bossDrops
            ? new Registry<DropTableDef>([new DropTableDef { Id = BossDrops, Entries = [new DropEntryDef { ItemId = BossDropItem, Chance = 1, Min = 1, Max = 1 }] }])
            : sample.Drops;
        return new ContentDatabase(sample.Jobs, sample.Skills, sample.Items, new Registry<MonsterDef>(monsters), sample.Statuses, new Registry<QuestDef>(quests), Registry<NpcDef>.Empty(),
            Registry<DialogueDef>.Empty(), drops, new Registry<MapDef>(maps), sample.ExpTables, sample.Formulas, sample.Elements, numbers, sample.Appearance, grids: grids,
            refine: sample.Refine, schedules: liveEvents ? sample.Schedules : null, liveEvents: liveEvents ? sample.LiveEvents : null);
    }
}

/// <summary>The whole server pipeline on <see cref="InstanceKit"/>'s content (or any other), ticked by hand, with every event of every instance recorded (T-1020).</summary>
internal sealed class InstanceRig
{
    public readonly ContentDatabase Content;
    public readonly GameWorld World;
    public readonly ManualClock Clock = new();
    public readonly ListLog Log = new();
    public readonly InMemoryInventoryStore Inventories = new();
    public readonly InMemoryProgressionStore Progressions = new();
    public readonly InMemorySavePointStore SavePoints = new();
    public readonly Game.Server.World.Party.PartyRoster Parties = new();
    public readonly Game.Server.World.Duo.DuoRoster Duos = new();
    public readonly Game.Server.World.DungeonQueue.QueueRoster Queue = new();   // T-1021: what every instance's queue system reads and answers
    public readonly Game.Server.World.War.WarRoster Wars = new();   // T-1026: what every instance's war system reads and answers
    public readonly Game.Server.World.Calendar.WorldTime Time = new();
    public readonly List<(MapInstance Instance, long Tick, IGameEvent Event)> Events = new();
    public readonly List<MapInstance> Dropped = new();
    private readonly NewCharacters _start;

    public InstanceRig(ContentDatabase? content = null, ulong seed = 1020, int? maxOpen = null, long? utcNowMs = null)
    {
        Content = content ?? InstanceKit.Build();
        _start = new NewCharacters(Content);
        var pipeline = ServerPipeline.Create(Content, Progressions, Inventories, Clock, SavePoints, parties: Parties, partyStatusTicks: 1, worldTime: Time, duos: Duos, queue: Queue, wars: Wars);
        if (maxOpen is { } most) pipeline.Instancing = new Instancing(pipeline.Instancing!.Rules, pipeline.Instancing.Policy) { MaxOpen = most };
        World = new GameWorld(Content.Grids.Values, pipeline, seed, Clock, Log);
        World.OnInstance(instance => instance.Events.SubscribeAll(e => Events.Add((instance, instance.TickNumber, e))));
        World.InstanceDropped += Dropped.Add;
        Time.Advance(utcNowMs ?? InstanceKit.Day1);
        Ticks(2);
    }

    public string StartMap => _start.MapId;

    public EntityId Join(GridCell? at = null, string? map = null)
    {
        var id = World.Spawn(EntityKind.Player, map ?? _start.MapId, at ?? _start.Cell, Directions.S, e =>
        {
            e.Stats = _start.CreateStats();
            e.DefinitionId = _start.JobId;
        });
        Ticks(2);
        return id;
    }

    /// <summary>Hits that always land and kill at once; enough HP not to die by accident.</summary>
    public void Boost(EntityId player, int atk = 100_000)
    {
        var sheet = Get(player).Stats!;
        sheet.Modifiers.Add("test:boost", DerivedStats.Atk, ModifierOp.Flat, atk);
        sheet.Modifiers.Add("test:boost", DerivedStats.Hit, ModifierOp.Flat, 100_000);
        sheet.Modifiers.Add("test:boost", DerivedStats.MaxHp, ModifierOp.Flat, 1_000_000);
        Ticks();
        Get(player).Vitals!.Hp = Get(player).Vitals!.MaxHp;
    }

    /// <summary>Puts the players in one party, the first one leading, as the party service would.</summary>
    public void Party(long id, params EntityId[] members) => Parties.Set(new Game.Server.World.Party.PartyView(id, members[0], members));

    public MapInstance InstanceOf(EntityId id) => World.TryGetInstanceOf(id, out var instance) ? instance : throw new InvalidOperationException($"{id} is not in the world");

    public Entity Get(EntityId id) => InstanceOf(id).TryGetEntity(id, out var e) ? e : throw new InvalidOperationException($"{id} is between maps");

    public ProgressionState Progress(EntityId id) => Progressions.TryGet(id, out var s) ? s : throw new InvalidOperationException("no progression");

    public IEnumerable<MapInstance> Private => World.Instances.Where(i => i.Private is not null);

    /// <summary>Asks for the warp the door would ask for and ticks until it is decided: the player is on the other map, or a <see cref="WarpRejected"/> came.</summary>
    public string? Enter(EntityId player, string? map = null, GridCell? cell = null)
    {
        var before = Of<WarpRejected>().Count;
        World.Warp(player, map ?? InstanceKit.Dungeon, cell ?? InstanceKit.Arrival).ShouldBeTrue();
        Ticks(3);
        return Of<WarpRejected>().Skip(before).LastOrDefault(e => e.Entity == player)?.Reason;
    }

    /// <summary>Takes the way out: the warp the dungeon's own warp cell would ask for.</summary>
    public void Leave(EntityId player)
    {
        World.Warp(player, InstanceKit.Hub, InstanceKit.Exit).ShouldBeTrue();
        Ticks(3);
    }

    public void Send(IIntent intent) => World.TryEnqueue(intent).ShouldBe(EnqueueResult.Accepted);

    /// <summary>Kills the first living monster of <paramref name="monsterId"/> on the player's instance: the player is put beside it and attacks until it is dead.</summary>
    public void Kill(EntityId player, string monsterId)
    {
        var instance = InstanceOf(player);
        var monster = instance.Entities.First(e => e.Kind == EntityKind.Monster && e.DefinitionId == monsterId && !e.Dead);
        Get(player).Cell = new GridCell(monster.Cell.X - 1, monster.Cell.Y);
        Send(new AttackTarget(player, monster.Id));
        TickUntil(() => monster.Dead, 300, $"the death of {monsterId}");
        Ticks(3);
    }

    public void Accept(EntityId player, params string[] quests)
    {
        var instance = InstanceOf(player);
        foreach (var quest in quests) instance.Events.Publish(new QuestStartRequested(player, quest, "npc.test"));
        TickUntil(() => quests.All(q => Progress(player).ActiveQuests.ContainsKey(q)), 5, "accepted");
    }

    public void Ticks(int n = 1)
    {
        for (var i = 0; i < n; i++)
            foreach (var instance in World.Instances) instance.Tick();
    }

    public void Seconds(double seconds) => Ticks((int)Math.Ceiling(seconds * TickRate.Hz));

    /// <summary>Long enough after a fight that nobody counts as in combat any more (a door refuses a character that is).</summary>
    public void Calm() => Seconds(Content.Balance.Regen.OutOfCombatDelayMs / 1000.0 + 0.5);

    public void TickUntil(Func<bool> done, int max = 600, string? what = null)
    {
        for (var i = 0; i < max && !done(); i++) Ticks();
        done().ShouldBeTrue($"{what ?? "the condition"} not reached after {max} ticks");
    }

    public List<T> Of<T>() where T : IGameEvent => Events.Select(e => e.Event).OfType<T>().ToList();
}
