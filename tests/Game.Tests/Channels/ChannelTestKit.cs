using Game.Content.Registry;
using Game.Server.World;
using Game.Server.World.Channels;
using Game.Server.World.Inventory;
using Game.Server.World.Reload;
using Game.Shared.Definitions;
using Game.Shared.Items;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Instances;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.Channels;

/// <summary>
/// Content for the channel tests (T-1025): a channeled hub (a safe zone with a stall zone in it, two monsters outside it, a door into a party dungeon and a
/// gate to a plain field), the plain field, and the dungeon, whose exit is the hub. Small numbers: two characters a channel, three channels.
/// </summary>
internal static class ChannelKit
{
    public const string Hub = "map.t_plaza";
    public const string Field = "map.t_field";
    public const string Dungeon = "map.t_cellar";
    public const string Rat = "monster.t_rat";
    public const string Blade = "item.iron_blade";

    public static readonly GridCell HubStart = new(2, 5);
    public static readonly GridCell Door = new(18, 5);
    public static readonly GridCell Gate = new(18, 8);
    public static readonly GridCell Exit = new(15, 5);
    public static readonly GridCell FieldArrival = new(2, 2);
    public static readonly GridCell DungeonArrival = new(2, 3);
    public static readonly GridRect Safe = new(0, 0, 8, 10);
    public static readonly GridRect Stalls = new(1, 1, 4, 1);
    public static readonly GridCell StallCell = new(2, 1);

    private static MapGrid Grid(string mapId, int width, int height, GridSpawn[] spawns, GridWarp[] warps, GridZone[]? zones = null)
    {
        var cells = new byte[width * height];
        Array.Fill(cells, CellFlagBits.Walkable);
        return MapGrid.Create(new MapGridFile { MapId = mapId, Width = width, Height = height, Cells = Convert.ToBase64String(cells), Spawns = spawns, Warps = warps, Zones = zones ?? [] });
    }

    public static ContentDatabase Build(int players = 2, int max = 3, int cooldownSeconds = 30, int emptyCloseSeconds = 20, int rememberSeconds = 600,
        Func<MapDef, MapDef>? hub = null, Func<BalanceDef, BalanceDef>? balance = null)
    {
        var sample = TestGrids.SampleContent;
        var grids = new[]
        {
            Grid(Hub, 20, 10,
                [new GridSpawn { MonsterId = Rat, Area = new GridRect(10, 0, 6, 3), Count = 2, RespawnSeconds = 100_000 }],
                [
                    new GridWarp { Cell = Door, TargetMapId = Dungeon, TargetCell = DungeonArrival },
                    new GridWarp { Cell = Gate, TargetMapId = Field, TargetCell = FieldArrival },
                ],
                [new GridZone { Kind = ZoneKinds.Safe, Area = Safe }, new GridZone { Kind = ZoneKinds.Stall, Area = Stalls }]),
            Grid(Field, 10, 10, [], [new GridWarp { Cell = new GridCell(0, 0), TargetMapId = Hub, TargetCell = Exit }]),
            Grid(Dungeon, 16, 8, [], [new GridWarp { Cell = new GridCell(0, 3), TargetMapId = Hub, TargetCell = Exit }]),
        }.ToDictionary(g => g.MapId, StringComparer.Ordinal);
        var plaza = new MapDef
        {
            Id = Hub, Name = "Test Plaza", Respawn = new CellDef { X = HubStart.X, Y = HubStart.Y }, Channels = new MapChannelsDef { Players = players, Max = max },
        };
        var maps = new[]
        {
            hub is null ? plaza : hub(plaza),
            new MapDef { Id = Field, Name = "Test Field", Respawn = new CellDef { X = FieldArrival.X, Y = FieldArrival.Y } },
            new MapDef
            {
                Id = Dungeon, Name = "Test Cellar", Respawn = new CellDef { X = DungeonArrival.X, Y = DungeonArrival.Y }, Instance = MapInstanceModes.Party, MaxPlayers = 5,
                LifetimeSeconds = 600, EmptyGraceSeconds = 20, ClearedGraceSeconds = 10, Lockout = InstanceLockouts.None, Exit = new MapExitDef { MapId = Hub, X = Exit.X, Y = Exit.Y },
            },
        };
        var numbers = sample.Balance with
        {
            NewCharacter = sample.Balance.NewCharacter with { StartMapId = Hub, StartX = HubStart.X, StartY = HubStart.Y },
            Channels = new ChannelsBalanceDef { SwitchCooldownSeconds = cooldownSeconds, EmptyCloseSeconds = emptyCloseSeconds, RememberSeconds = rememberSeconds },
            Vending = sample.Balance.Vending with { MinBaseLevel = 1, OpenFee = 0 },
        };
        if (balance is not null) numbers = balance(numbers);
        return new ContentDatabase(sample.Jobs, sample.Skills, sample.Items, new Registry<MonsterDef>([TestCombat.Monster(Rat, maxHp: 8, atk: 1, speed: 0.5)]), sample.Statuses,
            Registry<QuestDef>.Empty(), Registry<NpcDef>.Empty(), Registry<DialogueDef>.Empty(), sample.Drops, new Registry<MapDef>(maps), sample.ExpTables, sample.Formulas,
            sample.Elements, numbers, sample.Appearance, grids: grids, refine: sample.Refine);
    }
}

/// <summary>The whole server pipeline on <see cref="ChannelKit"/>'s content, ticked by hand (T-1020's <see cref="InstanceRig"/>), with what the channel tests ask of it.</summary>
internal sealed class ChannelRig
{
    public readonly InstanceRig Rig;
    private readonly ServerContent _built;

    public ChannelRig(ContentDatabase? content = null)
    {
        Rig = new InstanceRig(content ?? ChannelKit.Build());
        _built = ServerContent.Build(Rig.Content);
    }

    public GameWorld World => Rig.World;

    public ManualClock Clock => Rig.Clock;

    /// <summary>A player enters the world on the hub as a login does: by the arrival rule, remembered under <paramref name="key"/> when one is given.</summary>
    public EntityId Join(string? key = null, GridCell? at = null, string? map = null)
    {
        var start = new Game.Server.Net.NewCharacters(Rig.Content);
        var id = World.Spawn(EntityKind.Player, map ?? ChannelKit.Hub, at ?? ChannelKit.HubStart, Directions.S, e =>
        {
            e.Stats = start.CreateStats();
            e.DefinitionId = start.JobId;
        }, null, key);
        Rig.Ticks(2);
        return id;
    }

    public EntityId[] Join(int count) => Enumerable.Range(0, count).Select(_ => Join()).ToArray();

    /// <summary>The player leaves the world, as at a logout.</summary>
    public void Leave(EntityId id)
    {
        World.Despawn(id).ShouldBeTrue();
        Rig.Ticks(3);
    }

    public int Channel(EntityId id) => World.ChannelOf(id);

    public MapInstance ChannelInstance(int number) => World.TryGetChannel(ChannelKit.Hub, number, out var instance) ? instance : throw new InvalidOperationException($"channel {number} is not open");

    /// <summary>The open channels of the hub as "number:players".</summary>
    public string Loads() => string.Join(" ", World.ChannelsOf(ChannelKit.Hub).Select(c => $"{c.Number}:{c.Players}"));

    /// <summary>Asks for the switch and ticks until it is decided; the refusal's reason, or null when it went through.</summary>
    public string? Switch(EntityId id, int number)
    {
        var before = Rig.Of<ChannelRefused>().Count;
        Rig.Send(new SwitchChannel(id, number));
        Rig.Ticks(3);
        return Rig.Of<ChannelRefused>().Skip(before).LastOrDefault(r => r.Player == id)?.Reason;
    }

    /// <summary>The warp a warp cell would ask for, decided.</summary>
    public void Warp(EntityId id, string map, GridCell cell)
    {
        World.Warp(id, map, cell).ShouldBeTrue();
        Rig.Ticks(3);
    }

    public void ToField(EntityId id) => Warp(id, ChannelKit.Field, ChannelKit.FieldArrival);

    public void ToHub(EntityId id) => Warp(id, ChannelKit.Hub, ChannelKit.Exit);

    public InventoryState Bag(EntityId id) => Rig.Inventories.TryGet(id, out var bag) ? bag : throw new InvalidOperationException("no inventory");

    public long Put(EntityId id, string itemId, int quantity = 1)
    {
        var delta = new InventoryDelta();
        _built.Items.Rules.TryAdd(Bag(id), itemId, quantity, int.MaxValue, Rig.Inventories.NextEntryId, delta).ShouldBeNull();
        return delta.Upserted.Last().Id;
    }

    /// <summary>The list the player would be sent now.</summary>
    public Game.Shared.Protocol.ChannelsMessage Look(EntityId id)
    {
        var before = Rig.Of<ChannelsShown>().Count;
        Rig.Send(new LookChannels(id));
        Rig.Ticks(2);
        return Rig.Of<ChannelsShown>().Skip(before).Last(s => s.Player == id).Message;
    }
}
