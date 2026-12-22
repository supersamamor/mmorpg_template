using Game.Content.Registry;
using Game.Server.Chat;
using Game.Server.Party;
using Game.Server.War;
using Game.Server.World;
using Game.Server.World.War;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Accounts;
using Game.Tests.Chat;
using Game.Tests.Instances;
using Game.Tests.Party;
using Game.Tests.World;

namespace Game.Tests.War;

/// <summary>
/// Content for the guild war tests (T-1026): a shared hub and a war map, both open rooms. The arena, 24 x 12 cells, has a base of eight cells at each end and
/// three capture points of four cells down the middle. One war on it: two a side, a minute to sign up, two minutes to fight, 20 points to win. Its schedule
/// is on from 10:05 to 10:15 and from 10:30 to 10:40 (Manila), so a rig that starts at 10:00 sees the sign-up open, and a day holds two wars.
/// </summary>
internal static class WarKit
{
    public const string Hub = "map.t_hub";
    public const string Arena = "map.t_arena";
    public const string War = "war.t_takeover";
    public const string Schedule = "schedule.t_war";
    public const string Protection = "status.gardening_leave";
    public const string RewardItem = "item.healing_draught";
    public const long WinnerPay = 100, LoserPay = 30;
    public const int WinnerItems = 2;

    public static readonly GridCell HubStart = new(2, 5);
    public static readonly GridCell Exit = new(15, 5);
    public static readonly GridRect FirstBase = new(0, 4, 2, 4);
    public static readonly GridRect SecondBase = new(22, 4, 2, 4);
    public static readonly GridRect PointA = new(11, 1, 2, 2);
    public static readonly GridRect PointB = new(11, 5, 2, 2);
    public static readonly GridRect PointC = new(11, 9, 2, 2);

    /// <summary>10:00 in Manila on a Tuesday: five minutes before the schedule's first window.</summary>
    public static readonly long Start = InstanceKit.Day1;

    private static MapGrid Grid(string mapId, int width, int height, GridZone[]? zones = null)
    {
        var cells = new byte[width * height];
        Array.Fill(cells, CellFlagBits.Walkable);
        return MapGrid.Create(new MapGridFile { MapId = mapId, Width = width, Height = height, Cells = Convert.ToBase64String(cells), Zones = zones ?? [] });
    }

    public static ContentDatabase Build(int teamSize = 2, int minFighters = 1, int lowTurnoutPercent = 0, int scoreToWin = 20, int matchSeconds = 120, int signupSeconds = 60,
        int respawnSeconds = 3, int protectionSeconds = 2, int pvpPercent = 50, int rematchPercent = 0, int clearedGraceSeconds = 5, int emptyGraceSeconds = 20,
        Func<WarDef, WarDef>? war = null, Func<MapDef, MapDef>? arena = null, Func<BalanceDef, BalanceDef>? balance = null)
    {
        var sample = TestGrids.SampleContent;
        var grids = new[]
        {
            Grid(Hub, 20, 10),
            Grid(Arena, 24, 12,
            [
                new GridZone { Kind = ZoneKinds.Capture, Area = PointA }, new GridZone { Kind = ZoneKinds.Capture, Area = PointB }, new GridZone { Kind = ZoneKinds.Capture, Area = PointC },
                new GridZone { Kind = ZoneKinds.TeamBase, Area = FirstBase, Team = WarTeams.First }, new GridZone { Kind = ZoneKinds.TeamBase, Area = SecondBase, Team = WarTeams.Second },
            ]),
        }.ToDictionary(g => g.MapId, StringComparer.Ordinal);
        var field = new MapDef
        {
            Id = Arena, Name = "Test Arena", Respawn = new CellDef { X = 12, Y = 3 }, Instance = MapInstanceModes.War, Hostility = MapHostility.Teams, MaxPlayers = Math.Max(2, 2 * teamSize),
            LifetimeSeconds = Math.Max(600, matchSeconds), EmptyGraceSeconds = emptyGraceSeconds, ClearedGraceSeconds = clearedGraceSeconds, Lockout = InstanceLockouts.None,
            Exit = new MapExitDef { MapId = Hub, X = Exit.X, Y = Exit.Y },
        };
        var maps = new[] { new MapDef { Id = Hub, Name = "Test Hub", Respawn = new CellDef { X = HubStart.X, Y = HubStart.Y } }, arena is null ? field : arena(field) };
        var def = new WarDef
        {
            Id = War, Name = "Test Takeover", Description = "Two guilds, one arena.", ScheduleId = Schedule, MapId = Arena, TeamSize = teamSize, MinFighters = minFighters,
            LowTurnoutRewardPercent = lowTurnoutPercent, SignupSeconds = signupSeconds, MatchSeconds = matchSeconds, ScoreToWin = scoreToWin, CaptureScorePerSecond = 1,
            RespawnSeconds = respawnSeconds, RespawnProtectionSeconds = protectionSeconds, ProtectionStatusId = protectionSeconds > 0 ? Protection : null,
            Rewards = new WarRewardsDef
            {
                Winner = [new CurrencyReward { Amount = WinnerPay }, new ItemReward { ItemId = RewardItem, Count = WinnerItems }],
                Loser = [new CurrencyReward { Amount = LoserPay }],
            },
        };
        var schedule = new ScheduleDef
        {
            Id = Schedule, Name = "Test War",
            Windows = [new ScheduleWindowDef { Time = new ScheduleTimeDef { From = "10:05", To = "10:15" } }, new ScheduleWindowDef { Time = new ScheduleTimeDef { From = "10:30", To = "10:40" } }],
        };
        var numbers = sample.Balance with
        {
            NewCharacter = sample.Balance.NewCharacter with { StartMapId = Hub, StartX = HubStart.X, StartY = HubStart.Y },
            War = new WarBalanceDef { PvpDamagePercent = pvpPercent, RematchRewardPercent = rematchPercent },
        };
        return new ContentDatabase(sample.Jobs, sample.Skills, sample.Items, Registry<MonsterDef>.Empty(), sample.Statuses, Registry<QuestDef>.Empty(), Registry<NpcDef>.Empty(),
            Registry<DialogueDef>.Empty(), sample.Drops, new Registry<MapDef>(maps), sample.ExpTables, sample.Formulas, sample.Elements, balance is null ? numbers : balance(numbers), sample.Appearance, grids: grids,
            refine: sample.Refine, schedules: new Registry<ScheduleDef>([schedule]), riskModes: sample.RiskModes, wars: new Registry<WarDef>([war is null ? def : war(def)]));
    }
}

/// <summary>Who is in which guild, as a test says (T-1026): the war service's one seam to guilds.</summary>
internal sealed class FakeWarGuilds(IPartyDirectory directory) : IWarGuilds
{
    public readonly Dictionary<EntityId, WarGuildView> Views = new();

    public WarGuildView? Of(EntityId character) => Views.TryGetValue(character, out var view) ? view : null;

    public IReadOnlyList<EntityId> Members(long guild) => Views.Where(v => v.Value.Guild == guild && directory.Playing(v.Key) is not null).Select(v => v.Key).OrderBy(e => e.Value).ToList();
}

/// <summary>
/// The guild war on the whole server pipeline, ticked by hand (T-1026): <see cref="WarKit"/>'s hub and arena, the real war service over a directory and
/// guilds the test sets, the rig's wall time for the schedule and the match's time, and its manual clock for the way in.
/// </summary>
internal sealed class WarRig
{
    public const long Owls = 11, Shift = 22, Crew = 33;

    public readonly InstanceRig World;
    public readonly FakePartyDirectory Directory = new();
    public readonly FakeWarGuilds Guilds;
    public readonly FakeTime Time = new() { Now = new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero) };
    public readonly WarService Service;
    public readonly WarContent Content;
    private static readonly Dictionary<long, string> Names = new() { [Owls] = "Night Owls", [Shift] = "Day Shift", [Crew] = "Skeleton Crew" };
    private long _utc = WarKit.Start;

    public WarRig(ContentDatabase? content = null, WarOptions? options = null)
    {
        World = new InstanceRig(content ?? WarKit.Build(), seed: 1026, utcNowMs: WarKit.Start);
        Guilds = new FakeWarGuilds(Directory);
        Content = WarContent.From(World.Content);
        Service = new WarService(Content, options ?? new WarOptions { RequestBurst = 10_000, RequestsPerMinute = 10_000, MembershipEveryPulses = 1 }, World.Wars, Guilds, Directory,
            Game.Content.Calendar.CalendarCompiler.Compile(World.Content), World.Time, Time, World.Clock, World.Log);
    }

    public WarDef Def => Content.Wars[0].Def;

    /// <summary>A character that plays, in <paramref name="guild"/> (0: in none).</summary>
    public ChatPeer Join(string name, long guild = 0, bool leader = false)
    {
        var id = World.Join();
        var peer = Directory.Add(id.Value, name, World.StartMap);
        if (guild != 0) Guilds.Views[id] = new WarGuildView(guild, Names[guild], leader);
        return peer;
    }

    /// <summary>The world answers what the service asked and acts on what it decided; then the service looks.</summary>
    public void Pulse()
    {
        World.Ticks(3);
        Service.Pulse();
        World.Ticks(3);
        Service.Pulse();
    }

    /// <summary>The wall time moves on (the instances' simulated time does not: tick for that).</summary>
    public void Wait(double seconds)
    {
        _utc += (long)(seconds * 1000);
        World.Time.Advance(_utc);
        Pulse();
    }

    /// <summary>To 10:05: the schedule's first window, where the sign-up opens.</summary>
    public void OpenSignUp() => Wait(5 * 60 + 1);

    public void Send(ChatPeer peer, ClientMessage message)
    {
        Service.Handle(peer, message);
        Pulse();
    }

    public void SignUp(ChatPeer leader) => Send(leader, new WarSignUpMessage(WarKit.War));

    /// <summary>Past the end of the sign-up: the guilds are paired and the matches run.</summary>
    public void StartMatches() => Wait(Def.SignupSeconds + 1);

    /// <summary>Asks to join and ticks until the fighter stands in the arena or was refused.</summary>
    public void Enter(ChatPeer peer)
    {
        Send(peer, new WarJoinMessage(WarKit.War));
        World.Ticks(4);
        Pulse();
    }

    /// <summary>Two guilds of <paramref name="each"/> members sign up, are paired, and everybody enters. The first of each is its leader.</summary>
    public (ChatPeer[] Owls, ChatPeer[] Shift) Fight(int each = 1)
    {
        var owls = Enumerable.Range(0, each).Select(i => Join("Owl" + i, Owls, i == 0)).ToArray();
        var shift = Enumerable.Range(0, each).Select(i => Join("Day" + i, Shift, i == 0)).ToArray();
        OpenSignUp();
        SignUp(owls[0]);
        SignUp(shift[0]);
        StartMatches();
        foreach (var peer in owls.Concat(shift)) Enter(peer);
        foreach (var peer in owls.Concat(shift)) MapOf(peer).ShouldBe(WarKit.Arena, peer.Name);
        return (owls, shift);
    }

    public IReadOnlyList<ServerMessage> Said(ChatPeer peer) => ((ListSink)peer.Sink).Messages;

    public IReadOnlyList<string> Notices(ChatPeer peer) => Said(peer).OfType<WarNoticeMessage>().Select(n => n.Notice).ToList();

    public WarRefusedMessage? Refusal(ChatPeer peer) => Said(peer).OfType<WarRefusedMessage>().LastOrDefault();

    public WarRecord Status(ChatPeer peer)
    {
        Send(peer, new WarLookMessage());
        return Said(peer).OfType<WarMessage>().Last().Wars.Single();
    }

    public WarMatchMessage? MatchSeen(ChatPeer peer) => Said(peer).OfType<WarMatchMessage>().LastOrDefault();

    public WarResultMessage? Result(ChatPeer peer) => Said(peer).OfType<WarResultMessage>().LastOrDefault();

    public Entity Entity(ChatPeer peer) => World.Get(peer.Character);

    /// <summary>The map the character stands on; empty while it is between two maps.</summary>
    public string MapOf(ChatPeer peer) => World.World.TryGetInstanceOf(peer.Character, out var instance) && instance!.TryGetEntity(peer.Character, out _) ? instance.MapId : string.Empty;

    public long Currency(ChatPeer peer) => World.Inventories.TryGet(peer.Character, out var bag) ? bag.Currency : 0;

    public int Items(ChatPeer peer, string item) => World.Inventories.TryGet(peer.Character, out var bag) ? bag.Entries.Where(e => e.ItemId == item).Sum(e => e.Quantity) : 0;

    public WarMatch Match => Service.MatchesOf(WarKit.War).Single();

    /// <summary>Puts the fighter on a cell of its instance (a walk the test does not wait for).</summary>
    public void Stand(ChatPeer peer, int x, int y) => Entity(peer).Cell = new GridCell(x, y);

    public static bool In(GridRect area, GridCell cell) => cell.X >= area.X && cell.Y >= area.Y && cell.X < area.X + area.W && cell.Y < area.Y + area.H;
}
