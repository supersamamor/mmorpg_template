using Game.Content.Registry;
using Game.Server.World;
using Game.Server.World.Aoi;
using Game.Server.World.Autopilot;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Inventory;
using Game.Server.World.Monsters;
using Game.Server.World.Quests;
using Game.Server.World.Saving;
using Game.Server.World.Outfits;
using Game.Server.World.Reload;

namespace Game.Server.Hosting;

/// <summary>
/// Command line of <c>Game.Server</c>: <c>[content-dir] [--theme name] [--seed n] [--duration seconds] [--environment name]
/// [--net-&lt;name&gt; value ...]</c>. The <c>--net-</c> options are collected for <see cref="Game.Server.Net.GatewayOptions"/>.
/// </summary>
public sealed record ServerOptions(string ContentDir, string Theme, ulong? Seed, double? DurationSeconds)
{
    /// <summary>Usage text.</summary>
    public const string Usage =
        "usage: Game.Server [content-dir] [--theme <name>] [--seed <n>] [--duration <seconds>] [--environment <Development|Production>] [--legacy-timer] [--hot-reload] [--calendar-now <UTC instant>] [--war-dev-guilds <Guild=Name,Name;Guild=Name>] [--migrate] [--save-interval <seconds>] [--save-shutdown-wait <seconds>] [--account-erase-days <days>] [--net-<name> <value> ...] [--admin-<name> <value> ...] [--chat-<name> <value> ...] [--party-<name> <value> ...] [--duo-<name> <value> ...] [--world-<name> <value> ...] [--public-address <address>]; the database connection string is the environment variable GAME_DB_CONNECTION";

    /// <summary>The environment name that enables development mode (plain ws:// on loopback, the dev login).</summary>
    public const string DevelopmentName = "Development";

    private static readonly IReadOnlyList<string> NoArgs = [];

    /// <summary>
    /// <c>--environment</c>, or null to use <c>DOTNET_ENVIRONMENT</c> (then <c>Production</c>). <see cref="DevelopmentName"/> means
    /// development; anything else is treated as production.
    /// </summary>
    public string? Environment { get; init; }

    /// <summary><c>--legacy-timer</c>: keep the ordinary wait on Windows too, to measure what the high-resolution timer buys.</summary>
    public bool LegacyTimer { get; init; }

    /// <summary><c>--hot-reload</c> (T-801): watch the content and swap a valid change in between ticks. Development, debug builds and a loopback gateway only (<see cref="HotReloadGate"/>).</summary>
    public bool HotReload { get; init; }

    /// <summary>
    /// <c>--calendar-now</c> (T-1014): the calendar's clock reads this instant at start and runs on from there, to try a schedule or a reset in local play
    /// (<c>2026-12-15T13:59:00Z</c>). It moves only the calendar: accounts, chat and saves keep the real time. Development only (<see cref="CalendarClockProblems"/>).
    /// </summary>
    public DateTimeOffset? CalendarNow { get; init; }

    /// <summary>Why <c>--calendar-now</c> is refused here, or nothing: outside development the calendar runs on the real clock, so the server does not start.</summary>
    public IReadOnlyList<string> CalendarClockProblems(bool development) =>
        CalendarNow is null || development ? NoArgs : [$"--calendar-now is for development servers only (--environment {DevelopmentName})"];

    /// <summary>
    /// <c>--war-dev-guilds</c> (T-1026): guilds for a development server without a database, so development logins can fight a guild war
    /// (<c>"Night Owls=Ada,Bo;Day Shift=Cy,Di"</c>: a guild's first name leads it). Kept in memory; development only (<see cref="WarDevGuildProblems"/>).
    /// </summary>
    public string? WarDevGuilds { get; init; }

    /// <summary>Why <c>--war-dev-guilds</c> is refused here, or nothing: outside development, and beside a database (whose guilds are the real ones), the server does not start.</summary>
    public IReadOnlyList<string> WarDevGuildProblems(bool development, bool database) =>
        WarDevGuilds is null ? NoArgs
        : !development ? [$"--war-dev-guilds is for development servers only (--environment {DevelopmentName})"]
        : database ? ["--war-dev-guilds is for a server without a database: with one, guilds are the database's"]
        : NoArgs;

    /// <summary><c>--migrate</c>: apply the database migrations and exit. Development applies them at start; everywhere else this is how it is done (T-701).</summary>
    public bool Migrate { get; init; }

    /// <summary><c>--save-interval</c>: how often a character in the world is saved (T-702).</summary>
    public int SaveIntervalSeconds { get; init; } = 60;

    /// <summary><c>--save-shutdown-wait</c>: how long a shutdown waits for the last saves (T-702).</summary>
    public int SaveShutdownWaitSeconds { get; init; } = 20;

    /// <summary><c>--account-erase-days</c>: how long a deleted account waits before it is erased (T-703).</summary>
    public int AccountEraseDays { get; init; } = 14;

    /// <summary>The <c>--net-</c> options and their values, in order, for <see cref="Game.Server.Net.GatewayOptions.Parse"/>.</summary>
    public IReadOnlyList<string> NetArgs { get; init; } = NoArgs;

    /// <summary>The <c>--admin-</c> options and their values, in order, for <see cref="Game.Server.Admin.AdminOptions.Parse"/> (T-804).</summary>
    public IReadOnlyList<string> AdminArgs { get; init; } = NoArgs;

    /// <summary>The <c>--chat-</c> options and their values, in order, for <see cref="Game.Server.Chat.ChatOptions.Parse"/> (T-901).</summary>
    public IReadOnlyList<string> ChatArgs { get; init; } = NoArgs;

    /// <summary>The <c>--party-</c> options and their values, in order, for <see cref="Game.Server.Party.PartyOptions.Parse"/> (T-902).</summary>
    public IReadOnlyList<string> PartyArgs { get; init; } = NoArgs;

    /// <summary>The <c>--trade-</c> options and their values, in order, for <see cref="Game.Server.Trade.TradeOptions.Parse"/> (T-903).</summary>
    public IReadOnlyList<string> TradeArgs { get; init; } = NoArgs;

    /// <summary>The <c>--guild-</c> options and their values, in order, for <see cref="Game.Server.Guild.GuildOptions.Parse"/> (T-904).</summary>
    public IReadOnlyList<string> GuildArgs { get; init; } = NoArgs;

    /// <summary>The <c>--duo-</c> options and their values, in order, for <see cref="Game.Server.Duo.DuoOptions.Parse"/> (T-1019).</summary>
    public IReadOnlyList<string> DuoArgs { get; init; } = NoArgs;

    /// <summary>The <c>--world-</c> options and <c>--public-address</c> with their values, in order, for <see cref="Game.Server.Worlds.WorldOptions.Parse"/> (T-819).</summary>
    public IReadOnlyList<string> WorldArgs { get; init; } = NoArgs;

    /// <summary>The environment name in effect: <see cref="Environment"/>, else <paramref name="environmentVariable"/>, else <c>Production</c>.</summary>
    public string EnvironmentName(string? environmentVariable) =>
        Environment ?? (string.IsNullOrWhiteSpace(environmentVariable) ? "Production" : environmentVariable);

    /// <summary>Parses the arguments; returns null with an error message when they are malformed.</summary>
    public static ServerOptions? Parse(string[] args, out string? error)
    {
        string? content = null;
        var theme = "default";
        ulong? seed = null;
        double? duration = null;
        string? environment = null;
        var legacyTimer = false;
        var migrate = false;
        var hotReload = false;
        DateTimeOffset? calendarNow = null;
        string? warDevGuilds = null;
        var saveInterval = 60;
        var saveWait = 20;
        var eraseDays = 14;
        var net = new List<string>();
        var admin = new List<string>();
        var chat = new List<string>();
        var party = new List<string>();
        var trade = new List<string>();
        var guild = new List<string>();
        var duo = new List<string>();
        var worldArgs = new List<string>();
        error = null;
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            int Seconds(int min, int max) => int.TryParse(Value(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= min && n <= max
                ? n : throw new FormatException($"{arg} takes {min} to {max} seconds");
            string Value() => i + 1 < args.Length ? args[++i] : throw new FormatException($"{arg} needs a value");
            try
            {
                switch (arg)
                {
                    case "--theme": theme = Value(); break;
                    case "--seed": seed = ulong.Parse(Value()); break;
                    case "--duration": duration = double.Parse(Value(), System.Globalization.CultureInfo.InvariantCulture); break;
                    case "--environment": environment = Value(); break;
                    case "--legacy-timer": legacyTimer = true; break;
                    case "--migrate": migrate = true; break;
                    case "--hot-reload": hotReload = true; break;
                    case "--calendar-now":
                        calendarNow = DateTimeOffset.TryParse(Value(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var instant)
                            ? instant : throw new FormatException($"{arg} takes an instant such as 2026-12-15T13:59:00Z");
                        break;
                    case "--war-dev-guilds": warDevGuilds = Value(); break;
                    case "--save-interval": saveInterval = Seconds(1, 3_600); break;
                    case "--account-erase-days":
                        eraseDays = int.TryParse(Value(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var days) && days <= 90
                            ? days : throw new FormatException($"{arg} takes 0 to 90 days");
                        break;
                    case "--save-shutdown-wait": saveWait = Seconds(0, 600); break;
                    case var _ when arg.StartsWith(Game.Server.Net.GatewayOptions.ArgPrefix, StringComparison.Ordinal):
                        net.Add(arg);
                        net.Add(Value());
                        break;
                    case var _ when arg.StartsWith(Game.Server.Admin.AdminOptions.ArgPrefix, StringComparison.Ordinal):
                        admin.Add(arg);
                        admin.Add(Value());
                        break;
                    case var _ when arg.StartsWith(Game.Server.Chat.ChatOptions.ArgPrefix, StringComparison.Ordinal):
                        chat.Add(arg);
                        chat.Add(Value());
                        break;
                    case var _ when arg.StartsWith(Game.Server.Party.PartyOptions.ArgPrefix, StringComparison.Ordinal):
                        party.Add(arg);
                        party.Add(Value());
                        break;
                    case var _ when arg.StartsWith(Game.Server.Trade.TradeOptions.ArgPrefix, StringComparison.Ordinal):
                        trade.Add(arg);
                        trade.Add(Value());
                        break;
                    case var _ when arg.StartsWith(Game.Server.Guild.GuildOptions.ArgPrefix, StringComparison.Ordinal):
                        guild.Add(arg);
                        guild.Add(Value());
                        break;
                    case var _ when arg.StartsWith(Game.Server.Duo.DuoOptions.ArgPrefix, StringComparison.Ordinal):
                        duo.Add(arg);
                        duo.Add(Value());
                        break;
                    case var _ when arg.StartsWith(Game.Server.Worlds.WorldOptions.ArgPrefix, StringComparison.Ordinal) || arg == Game.Server.Worlds.WorldOptions.PublicAddressArg:
                        worldArgs.Add(arg);
                        worldArgs.Add(Value());
                        break;
                    default:
                        if (arg.StartsWith("--", StringComparison.Ordinal) || content is not null) throw new FormatException($"unexpected argument '{arg}'");
                        content = arg;
                        break;
                }
            }
            catch (FormatException e)
            {
                error = e.Message;
                return null;
            }
        }
        return new ServerOptions(content ?? DefaultContentDir(), theme, seed, duration)
        {
            Environment = environment,
            LegacyTimer = legacyTimer,
            Migrate = migrate,
            HotReload = hotReload,
            CalendarNow = calendarNow,
            WarDevGuilds = warDevGuilds,
            SaveIntervalSeconds = saveInterval,
            SaveShutdownWaitSeconds = saveWait,
            AccountEraseDays = eraseDays,
            NetArgs = net.Count == 0 ? NoArgs : net,
            AdminArgs = admin.Count == 0 ? NoArgs : admin,
            ChatArgs = chat.Count == 0 ? NoArgs : chat,
            PartyArgs = party.Count == 0 ? NoArgs : party,
            TradeArgs = trade.Count == 0 ? NoArgs : trade,
            GuildArgs = guild.Count == 0 ? NoArgs : guild,
            DuoArgs = duo.Count == 0 ? NoArgs : duo,
            WorldArgs = worldArgs.Count == 0 ? NoArgs : worldArgs,
        };
    }

    /// <summary><c>content/</c> under the current directory, else under the repo root (the folder holding Game.sln).</summary>
    private static string DefaultContentDir()
    {
        var local = Path.Combine(Directory.GetCurrentDirectory(), "content");
        if (Directory.Exists(local)) return local;
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Game.sln"))) return Path.Combine(dir.FullName, "content");
        return local;
    }
}

/// <summary>Builds the systems every map instance runs, in tick order, from loaded content.</summary>
public static class ServerPipeline
{
    /// <summary>
    /// Order: the calendar system (T-1014) is first: it moves the instance's calendar view to the world's wall time, so every system of the tick reads the same
    /// schedules, game day and game week. The live event system (T-1015) is second: it sets the bonuses of the events whose schedule is on. Then movement, so later systems see this tick's positions. Then the monster spawner (fills and refills the map's spawn
    /// slots; new monsters appear in phase 3) and the monster AI, which decides from this tick's positions: its move intents apply in the
    /// next tick's movement, and its attack requests are events. Combat comes after the AI: it resolves the attack requests raised in the
    /// previous tick (events are dispatched in phase 4, so this tick's arrive for the next one) and this tick's player attacks against the
    /// positions movement just produced, and a death it causes is seen by the spawner and the AI in phase 4 of the same tick. The dialogue system (NPCs and their talk) runs after the AI and before combat, and the inventory comes
    /// after combat: a drop combat makes this tick is added in phase 3 and can be picked up from the next, and a weapon put on counts from the next
    /// swing. The trade system (T-903) follows the inventory: it reads the bags the inventory just changed, and the swap it asks for is the inventory's, on its next tick, before
    /// that tick's intents. The quest system (T-602) comes after the inventory: it reacts to the previous tick's events (kills, uses, talks, bag changes) and its turn-ins go to the
    /// inventory and combat as events, applied on their next tick. The outfit system (T-708) only says what
    /// others see, so its place does not matter. The autopilot (T-604) comes after all of them: it looks at what this tick made of
    /// the world and queues intents, which the systems get in the next tick like a player's. The track system (T-1016) follows the quests: it hears their completions and their daily reset on the bus, so its place only orders its claims. The party system (T-902) reports its members' state and turns a kill into party kill credit
    /// (an event, which the quest system counts on its next tick), so its place does not matter either; it follows the quests. The duo system (T-1019) is beside it for the same reason: it hears kills, and what it asks of combat and the quests are events. The instance system (T-1020) follows: on a private instance it hears deaths, and its warps out are structural requests like any other. The risk mode system (T-1023) follows the inventory: it owns the toggle and the stacks, hears deaths on the bus, and what it asks of combat (a status held at a count) is an event. The queue system (T-1021) is beside the instance system: it answers the queue service through the shared roster and its warps in are structural requests too. The channel system (T-1025) is beside them: it answers the channel list, decides a player's side of a switch (the move is a structural request) and lets an empty extra channel go; on a map without channels it does nothing. The admin system (T-804) runs the steps of admin commands
    /// after every game system, so a step sees this tick's world and what it changes is in this tick's view messages. The AOI does
    /// its work in phase 5 (outbound), after every system, so its place in the list only orders its intents; it is last.
    /// </summary>
    /// <remarks>Player progression and inventories live in in-memory stores shared by every instance; pass them in to read
    /// them from elsewhere too (the gateway's own <c>exp</c> and <c>inventory</c> messages). <paramref name="clock"/> times item cooldowns. <paramref name="worldTime"/> (T-1014) is the wall time the calendar service
    /// writes; without one the calendar is never known and no schedule is active. With a <paramref name="keeper"/> (T-702, over the
    /// same stores) saved characters are copied for their saves in phase 5, after the AOI.</remarks>
    public static SystemPipeline Create(ContentDatabase content, IPlayerProgressionStore? progressions = null, IInventoryStore? inventories = null,
        Game.Shared.Time.IClock? clock = null, ISavePointStore? savePoints = null, CharacterKeeper? keeper = null, Game.Server.World.Party.PartyRoster? parties = null,
        int partyStatusTicks = 10, Game.Server.World.Calendar.WorldTime? worldTime = null, Game.Server.World.Duo.DuoRoster? duos = null,
        Game.Server.World.DungeonQueue.QueueRoster? queue = null, Game.Server.World.War.WarRoster? wars = null) =>
        Create(ServerContent.Build(content), progressions, inventories, clock, savePoints, keeper, parties, partyStatusTicks, worldTime, duos, queue, wars);

    /// <summary>As above, from content already built (T-801: the server keeps it to compare and swap on a hot reload).</summary>
    public static SystemPipeline Create(ServerContent built, IPlayerProgressionStore? progressions = null, IInventoryStore? inventories = null,
        Game.Shared.Time.IClock? clock = null, ISavePointStore? savePoints = null, CharacterKeeper? keeper = null, Game.Server.World.Party.PartyRoster? parties = null,
        int partyStatusTicks = 10, Game.Server.World.Calendar.WorldTime? worldTime = null, Game.Server.World.Duo.DuoRoster? duos = null,
        Game.Server.World.DungeonQueue.QueueRoster? queue = null, Game.Server.World.War.WarRoster? wars = null)
    {
        // ServerContent.Build has run the boot checks (movement limits, AI timings, AOI, combat, inventory numbers).
        var balance = built.Balance;
        var monsters = built.Monsters;
        var combat = built.Combat;
        var items = built.Items;
        progressions ??= new InMemoryProgressionStore();
        parties ??= new Game.Server.World.Party.PartyRoster();   // T-902: the party service writes it; without one nobody is ever in a party
        duos ??= new Game.Server.World.Duo.DuoRoster();             // T-1019: the duo service writes it; without one nobody is ever bonded
        inventories ??= new InMemoryInventoryStore();
        clock ??= new SystemClock();
        savePoints ??= new InMemorySavePointStore();
        var dialogue = built.Dialogue;   // the NPCs (a placement of an unknown NPC fails at the first tick)
        var quests = built.Quests;
        var shops = built.Shops;
        var outfits = built.Outfits;     // T-708
        var autopilot = built.Autopilot; // with every journey it may have to make worked out
        worldTime ??= new Game.Server.World.Calendar.WorldTime();   // T-1014: the calendar service writes it; without one no wall time is ever known
        var calendar = built.Calendar;
        var liveEvents = built.LiveEvents;
        var tracks = built.Tracks;       // T-1016
        var duo = built.Duo;             // T-1019
        queue ??= new Game.Server.World.DungeonQueue.QueueRoster();   // T-1021: the queue service writes it; without one nobody is ever asked about or sent
        // T-1020: who shares a private instance and who is locked out; T-1021: a duo's map is its bond's.
        wars ??= new Game.Server.World.War.WarRoster();   // T-1026: the war service writes it; without one nobody ever has a place in a match
        // T-1026: a guild war's map is its match's; every other private map is the party's or the duo's.
        var policy = new Game.Server.World.War.WarInstancePolicy(new Game.Server.World.Instances.PartyInstancePolicy(parties, progressions, duos), wars);
        var pipeline = new SystemPipeline()
            .Add(() => new Game.Server.World.Calendar.CalendarSystem(calendar, worldTime))   // T-1014: first, so every system of a tick reads one calendar view
            .Add(() => new Game.Server.World.LiveEvents.LiveEventSystem(liveEvents))        // T-1015: second, so every system of a tick reads one set of bonuses
            .Add(() => MovementSystem.Create(balance))
            .Add(() => new MonsterSpawnerSystem(monsters, balance.Death.CorpseMs))
            .Add(() => MonsterAiSystem.Create(monsters, balance))
            .Add(() => new DialogueSystem(dialogue, savePoints, progressions, inventories))
            .Add(() => new CombatSystem(combat, progressions, savePoints, parties))
            .Add(() => new Game.Server.World.Triggers.TriggerSystem(combat.Effects, balance.Triggers, progressions))   // T-1006: after combat, whose events it hears
            .Add(() => new Game.Server.World.Auras.AuraSystem(combat.Effects, balance.Auras, progressions, parties))    // T-1007: after combat, which holds the statuses it asks for
            .Add(() => new Game.Server.World.GroundZones.GroundZoneSystem(combat.Effects, balance.Zones))               // T-1008: after combat, which asks for zones and runs what they do
            .Add(() => new InventorySystem(items, inventories, clock, progressions, shops))
            .Add(() => new Game.Server.World.RiskModes.RiskModeSystem(built.Risk, clock))   // T-1023: after combat (its deaths) and the inventory (its pouch); what it asks of combat are events
            .Add(() => new Game.Server.World.Trade.TradeSystem(balance.Trade, items.Rules, inventories))
            .Add(() => new QuestSystem(quests, progressions, inventories))
            .Add(() => new Game.Server.World.Tracks.TrackSystem(tracks, progressions, inventories))   // T-1016: right after the quests, whose events it hears
            .Add(() => new Game.Server.World.Party.PartySystem(parties, balance.Party, partyStatusTicks))
            .Add(() => new Game.Server.World.Duo.DuoSystem(duos, duo, progressions, clock, partyStatusTicks))   // T-1019: hears kills, asks combat and the quests over the bus
            .Add(() => new Game.Server.World.Instances.InstanceSystem(progressions))   // T-1020: a private instance's clear, its end and its players' way out; nothing on a shared map
            .Add(() => new Game.Server.World.DungeonQueue.QueueSystem(queue, built.Queue, progressions, clock, built.Instances, policy))   // T-1021: after the instances, whose clears and doors it has nothing to do with: it answers the queue service and sends matched players in
            .Add(() => new Game.Server.World.War.WarSystem(wars, built.Wars, progressions, clock))   // T-1026: after the instances, whose end it asks for over the bus: a match's teams, capture points, score, respawns and rewards; three comparisons on every other map
            .Add(() => new Game.Server.World.Channels.ChannelSystem(built.Channels, parties, duos, clock))   // T-1025: a channeled map's list, a player's switch and the end of an empty extra channel; one comparison on every other map
            .Add(() => new OutfitSystem(outfits, progressions))
            .Add(() => new AutopilotSystem(autopilot, progressions, clock, parties))
            .Add(() => new Game.Server.World.Admin.AdminSystem())
            .Add(() => AoiSystem.Create(balance));
        if (keeper is not null) pipeline.Add(() => new SaveSystem(keeper, clock, keeper.Saves.Options.IntervalMs));
        // T-1020: the world built with this pipeline keeps a private instance per party for the maps that ask for one.
        pipeline.Instancing = new Game.Server.World.Instances.Instancing(built.Instances, policy);
        // T-1025: and several channels of the maps that ask for them; an arrival follows its party's leader and its duo partner.
        pipeline.Channeling = new Game.Server.World.Channels.Channeling(built.Channels, new Game.Server.World.Channels.PartyChannelPolicy(parties, duos));
        return pipeline;
    }
}
