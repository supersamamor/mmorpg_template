using System.Runtime.InteropServices;
using Game.Content.ClientExport;
using Game.Content.Loading;
using Game.Content.Validation;
using Game.Server.Accounts;
using Game.Server.Admin;
using Game.Server.Chat;
using Game.Server.Hosting;
using Game.Server.Net;
using Game.Server.Party;
using Game.Server.Persistence;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Inventory;
using Game.Server.World.Saving;

var options = ServerOptions.Parse(args, out var argError);
if (options is null)
{
    Console.Error.WriteLine(argError);
    Console.Error.WriteLine(ServerOptions.Usage);
    Console.Error.WriteLine(GatewayOptions.Usage);
    Console.Error.WriteLine(AdminOptions.Usage);
    Console.Error.WriteLine(ChatOptions.Usage);
    Console.Error.WriteLine(PartyOptions.Usage);
    Console.Error.WriteLine(Game.Server.Trade.TradeOptions.Usage);
    Console.Error.WriteLine(Game.Server.Guild.GuildOptions.Usage);
    Console.Error.WriteLine(Game.Server.Duo.DuoOptions.Usage);
    Console.Error.WriteLine(Game.Server.Worlds.WorldOptions.Usage);
    return 2;
}

var environmentName = options.EnvironmentName(Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"));
var development = string.Equals(environmentName, ServerOptions.DevelopmentName, StringComparison.OrdinalIgnoreCase);
var netOptions = GatewayOptions.Parse(options.NetArgs, Environment.GetEnvironmentVariable, development, out var netError);
if (netOptions is null)
{
    Console.Error.WriteLine(netError);
    Console.Error.WriteLine(GatewayOptions.Usage);
    return 2;
}

var adminOptions = AdminOptions.Parse(options.AdminArgs, Environment.GetEnvironmentVariable, development, out var adminError);
if (adminOptions is null)
{
    Console.Error.WriteLine(adminError);
    Console.Error.WriteLine(AdminOptions.Usage);
    return 2;
}

var chatOptions = ChatOptions.Parse(options.ChatArgs, Environment.GetEnvironmentVariable, out var chatError);   // T-901
if (chatOptions is null)
{
    Console.Error.WriteLine(chatError);
    Console.Error.WriteLine(ChatOptions.Usage);
    return 2;
}

var partyOptions = PartyOptions.Parse(options.PartyArgs, Environment.GetEnvironmentVariable, out var partyError);   // T-902
if (partyOptions is null)
{
    Console.Error.WriteLine(partyError);
    Console.Error.WriteLine(PartyOptions.Usage);
    return 2;
}

var stallOptions = Game.Server.Vending.StallGateOptions.FromEnvironment(Environment.GetEnvironmentVariable, out var stallError);   // T-1024
if (stallOptions is null)
{
    Console.Error.WriteLine(stallError);
    return 2;
}

var tradeOptions = Game.Server.Trade.TradeOptions.Parse(options.TradeArgs, Environment.GetEnvironmentVariable, out var tradeError);   // T-903
if (tradeOptions is null)
{
    Console.Error.WriteLine(tradeError);
    Console.Error.WriteLine(Game.Server.Trade.TradeOptions.Usage);
    return 2;
}

var guildOptions = Game.Server.Guild.GuildOptions.Parse(options.GuildArgs, Environment.GetEnvironmentVariable, out var guildError);   // T-904
if (guildOptions is null)
{
    Console.Error.WriteLine(guildError);
    Console.Error.WriteLine(Game.Server.Guild.GuildOptions.Usage);
    return 2;
}

var duoOptions = Game.Server.Duo.DuoOptions.Parse(options.DuoArgs, Environment.GetEnvironmentVariable, out var duoError);   // T-1019
if (duoOptions is null)
{
    Console.Error.WriteLine(duoError);
    Console.Error.WriteLine(Game.Server.Duo.DuoOptions.Usage);
    return 2;
}

var worldOptions = Game.Server.Worlds.WorldOptions.Parse(options.WorldArgs, Environment.GetEnvironmentVariable, out var worldError);   // T-819
if (worldOptions is null)
{
    Console.Error.WriteLine(worldError);
    Console.Error.WriteLine(Game.Server.Worlds.WorldOptions.Usage);
    return 2;
}

var log = new CountingLog(new ConsoleLog()); // the admin API's status reports its counts
var startedAt = DateTime.UtcNow;
log.Info($"Environment: {environmentName}{(development ? " (development: ws:// on loopback, dev login enabled)" : "")}");

// The database (T-701): accounts and characters. Optional in development (then only the dev login works), required everywhere else.
GameDatabase? database = null;
try
{
    var connection = Environment.GetEnvironmentVariable(GameDatabase.ConnectionVariable);
    if (!string.IsNullOrWhiteSpace(connection)) database = new GameDatabase(connection);
    else if (options.Migrate || !development)
        throw new DatabaseException($"{(options.Migrate ? "--migrate needs" : "outside development the server needs")} a database: set {GameDatabase.ConnectionVariable} to its connection string.");
    else log.Info($"No database ({GameDatabase.ConnectionVariable} is not set): accounts are off, only the dev login works.");
    if (database is not null) await database.PrepareAsync(development, options.Migrate, log);
}
catch (DatabaseException e)
{
    log.Error(e.Message);
    log.Error(options.Migrate ? "Not migrated." : "Refusing to start.");
    return 1;
}
if (options.Migrate) return 0;

var netProblems = netOptions.Problems().Concat(chatOptions.Problems(netOptions.MaxMessageBytes).Select(p => "chat: " + p))
    .Concat(partyOptions.Problems().Select(p => "party: " + p)).Concat(tradeOptions.Problems().Select(p => "trade: " + p))
    .Concat(guildOptions.Problems(netOptions.MaxMessageBytes).Select(p => "guild: " + p)).Concat(duoOptions.Problems().Select(p => "duo: " + p)).ToList();
netProblems.AddRange(options.CalendarClockProblems(development));   // T-1014
netProblems.AddRange(options.WarDevGuildProblems(development, database is not null));   // T-1026
if (options.HotReload) netProblems.AddRange(HotReloadGate.Problems(HotReloadGate.DebugBuild, development, netOptions.ListenAddress).Select(p => "--hot-reload: " + p));   // T-801
if (netProblems.Count > 0)
{
    foreach (var problem in netProblems) log.Error("Gateway: " + problem);
    log.Error("Refusing to start.");
    return 1;
}
// T-804: the admin API, when it is configured. Its audit log is in the database, so it needs one.
var adminProblems = adminOptions.Problems(netOptions.Port, Environment.GetEnvironmentVariable).ToList();
if (adminOptions.Enabled && database is null) adminProblems.Add($"the admin API writes its audit log to the database: set {GameDatabase.ConnectionVariable}");
if (adminProblems.Count > 0)
{
    foreach (var problem in adminProblems) log.Error("Admin API: " + problem);
    log.Error("Refusing to start.");
    return 1;
}

log.Info($"Loading content from {options.ContentDir} (theme '{options.Theme}')");
var content = ContentBoot.Load(options.ContentDir, options.Theme, out var issues);
if (issues.Count > 0) Console.WriteLine(ValidationReportFormatter.ToText(issues));
if (content is null)
{
    log.Error("Content has errors; refusing to start.");
    return 1;
}

// T-819 (ADR-004): which world this process is. Checked once content is loaded (the default name and the offline time are content); the row is taken before anything is started.
var worldProblems = worldOptions.Problems(development, content.Balance.Worlds);
if (worldProblems.Count > 0)
{
    foreach (var problem in worldProblems) log.Error("World: " + problem);
    log.Error("Refusing to start.");
    return 1;
}
var localWorld = new Game.Server.Worlds.LocalWorld(worldOptions, content.Balance.Worlds);
var worldStore = database is null ? null : new PostgresWorldStore(database);
await using var beacon = worldStore is null ? null
    : new Game.Server.Worlds.WorldBeacon(worldStore, localWorld, worldOptions.HeartbeatMs, content.Balance.Worlds.OfflineAfterMs, log);
if (beacon is not null)
{
    try
    {
        if (!await beacon.ClaimAsync(netOptions.MaxSessions, openForLogins: true, CancellationToken.None))
        {
            log.Error("Refusing to start.");
            return 1;
        }
    }
    catch (StoreUnavailableException e)
    {
        log.Error($"The world's row could not be written: {e.Message}. Refusing to start.");
        return 1;
    }
}
else log.Info($"World '{localWorld.Id}' ({localWorld.Name}); without a database there is no world list.");

var built = Game.Server.World.Reload.ServerContent.Build(content);   // what the tick's systems read; a hot reload (T-801) swaps in a new one
var live = new LiveContent(content);   // T-801: what the gateway reads per message or login; a hot reload sets it

// The seed only feeds the simulation's PCG32 streams; it is logged so a run can be replayed.
var seed = options.Seed ?? (ulong)Random.Shared.NextInt64();
var clock = new SystemClock();
var progressions = new InMemoryProgressionStore(); // combat writes it; the gateway reads it for each player's own exp messages
// Saved characters (T-702): with a database, accounts' characters are loaded before they enter and saved as they play and leave, and item ids are unique for ever.
CharacterSaves? saves = null;
CharacterLoader? loader = null;
PostgresCharacterStore? characterStore = database is null ? null : new PostgresCharacterStore(database);
// T-1022: who the crafters' stamps on items name. The database's characters when there is one; else only who joined this run (dev logins).
var crafters = new Game.Server.World.Inventory.CrafterDirectory(characterStore, TimeProvider.System);
if (characterStore is not null)
{
    saves = new CharacterSaves(characterStore,
        new CharacterSaveOptions { IntervalMs = options.SaveIntervalSeconds * 1_000, ShutdownWaitMs = options.SaveShutdownWaitSeconds * 1_000 }, clock, TimeProvider.System, log) { Crafters = crafters };
    try
    {
        await saves.StartAsync();
    }
    catch (StoreUnavailableException e)
    {
        log.Error($"The server run could not be registered: {e.Message}. Refusing to start.");
        return 1;
    }
    saves.Open(loader = new CharacterLoader(content, saves.NextItemId));
    log.Info($"Saving characters every {options.SaveIntervalSeconds} s; server run {saves.Run}.");
}
var inventories = new InMemoryInventoryStore(saves is null ? null : saves.NextItemId); // the inventory writes it; the gateway reads it for each player's own inventory messages
var savePoints = new InMemorySavePointStore();
var keeper = saves is null ? null : new CharacterKeeper(saves, progressions, inventories, savePoints, clock, TimeProvider.System);
var parties = new Game.Server.World.Party.PartyRoster();   // T-902: the party service writes who is in which party; combat and every instance's party system read it
// T-1014: the calendar. One wall time for the whole process, read off the tick threads; each instance works out schedules and resets from it at the start of its tick.
var worldTime = new Game.Server.World.Calendar.WorldTime();
var wallClock = options.CalendarNow is { } calendarNow ? Game.Server.Calendar.SystemWallClock.StartingAt(TimeProvider.System, calendarNow) : new Game.Server.Calendar.SystemWallClock(TimeProvider.System);
await using var calendar = new Game.Server.Calendar.CalendarService(wallClock, worldTime, content.Balance.Calendar.CheckIntervalMs, log);
var duos = new Game.Server.World.Duo.DuoRoster();   // T-1019: the duo service writes who is bonded with whom; every instance's duo system reads it and writes what the bonds earn
var queueRoster = new Game.Server.World.DungeonQueue.QueueRoster();   // T-1021: the queue service writes whom it asks about and whom to send in; every instance's queue system answers
var warRoster = new Game.Server.World.War.WarRoster();   // T-1026: the war service writes who has a place in which match; every instance's war system reads it and writes the scores
var pipeline = ServerPipeline.Create(built, progressions, inventories, clock, savePoints, keeper, parties, partyOptions.StatusIntervalTicks, worldTime, duos, queueRoster, warRoster); // more systems plug in in ServerPipeline: spawns (T-301), combat, ...
var world = new GameWorld(content.Grids.Values, pipeline, seed, clock, log) { Keeper = keeper };
var contentHash = ClientBundleExporter.Hash(content); // the display bundle's hash: a client packed with another one must update (ARCHITECTURE §5.4)
log.Info($"Content hash: {contentHash}");
var tokens = new ResumeTokens();
var devLogin = new DevLogin(development, netOptions.MaxNameLength, tokens);
var accounts = database is null ? null : new AccountService(new PostgresAccountStore(database), new Argon2idHasher(), HashQueue.Default(), new AccountLimits { EraseWait = TimeSpan.FromDays(options.AccountEraseDays) }, content.Balance, content.Appearance, clock,
    TimeProvider.System, log, localWorld) { Worlds = worldStore };
var gateway = new Gateway(world, new NewCharacters(() => live.Current), netOptions, clock, log, contentHash, accounts is null ? devLogin : new AccountLogin(accounts, devLogin), tokens,
    progress: new OwnProgress(() => live.Current, progressions), inventory: new OwnInventory(content.Balance.Inventory, inventories, crafters), keeper: keeper); // subscribes to instance events: before ticking

// T-806: bans and mutes are the database's, so every server with one asks it (sign-in, hello, the ban watch), admin API or not.
var moderation = database is null ? null : new PostgresModerationStore(database);
var checks = moderation is null ? null : new ModerationChecks(moderation, TimeProvider.System);
if (accounts is not null && checks is not null) accounts.BanOf = checks.BanOfAsync;
// T-901: chat. Its block lists and reports are in the database; without one nobody has an account, so nobody can be muted, block or report.
var chatStore = database is null ? null : new PostgresChatStore(database);
await using var chat = new ChatService(chatOptions, gateway, chatStore, checks is null ? null : checks.SpeakAsync, TimeProvider.System, log, chatStore);
gateway.Chat = chat;
_ = new Game.Server.Calendar.LiveEventAnnouncer(world, gateway.Announce);   // T-1015: a live event's start and end, said once to everyone playing
// T-902: parties, in this process's memory only; the party channel goes through chat's seam.
await using var party = new PartyService(content.Balance.Party, partyOptions, parties, new GatewayPartyDirectory(gateway, chat), TimeProvider.System, log);
chat.Register(Game.Shared.Vocabulary.ChatChannels.Party, party);
gateway.Party = party;
party.Start();
// T-1019: the duo bond. Cards and bonds are the database's; a server without one (development's dev login) keeps them in memory, so two dev logins can bond.
await using var duo = new Game.Server.Duo.DuoService(built.Duo, duoOptions, database is null ? new Game.Server.Duo.MemoryDuoStore() : new PostgresDuoStore(database, localWorld.Id), duos,
    new GatewayPartyDirectory(gateway, chat), i => gateway.Enqueue(i) == EnqueueResult.Accepted, clock, () => worldTime.TryGet(out var utcMs) ? built.Calendar.GameDay(utcMs) : 0,
    TimeProvider.System, log);
gateway.Duo = duo;
duo.Start();
// T-1021: the dungeon queue, in this process's memory only, beside the party service it forms its groups with.
await using var dungeonQueue = new Game.Server.DungeonQueue.QueueService(built.Queue, new Game.Server.DungeonQueue.QueueOptions(), queueRoster, parties, party,
    new GatewayPartyDirectory(gateway, chat), TimeProvider.System, clock, log);
gateway.DungeonQueue = dungeonQueue;
dungeonQueue.Start();
// T-903: trade asks are rate-limited per account and blocked like chat before the tick decides the rest; the trades themselves live on the tick.
// T-904: guilds are the database's; without one (development's dev login) there are none, and guild messages are ignored.
await using var guilds = database is null ? null : new Game.Server.Guild.GuildService(content.Balance.Guild, content.Balance.Characters, guildOptions,
    new PostgresGuildStore(database, localWorld.Id), new Game.Server.Guild.GatewayGuildDirectory(gateway, chat), i => gateway.Enqueue(i) == EnqueueResult.Accepted, chatOptions.MarksPerLetter,
    TimeProvider.System, log);
if (guilds is not null)
{
    // T-905: the guild storage's moves are held in the database, moved on the tick and landed with the character's save.
    guilds.Storage = new Game.Server.Guild.GuildStorage(content.Balance.Guild.Storage, new PostgresGuildStorageStore(database!), saves!.NextItemId,
        i => gateway.Enqueue(i) == EnqueueResult.Accepted, guildOptions.PaymentWaitMs, TimeProvider.System, log) { Crafters = crafters };
    chat.Register(Game.Shared.Vocabulary.ChatChannels.Guild, guilds);
    gateway.Guild = guilds;
    guilds.Start();
}
// T-1026: guild wars, in this process's memory only. Who is in which guild is the guild service's; a development server without a database may be given
// guilds for a run (--war-dev-guilds), as the duo bond is kept in memory there. With neither, nobody has a guild and every sign-up is refused.
Game.Server.War.IWarGuilds? warGuilds = guilds;
if (warGuilds is null && options.WarDevGuilds is { } devGuilds)
{
    warGuilds = Game.Server.War.MemoryWarGuilds.Parse(devGuilds, new GatewayPartyDirectory(gateway, chat), out var devGuildsError);
    if (warGuilds is null)
    {
        log.Error("--war-dev-guilds: " + devGuildsError);
        return 1;
    }
    log.Info("Guild wars use the development guilds of --war-dev-guilds (no database).");
}
await using var wars = warGuilds is null || built.Wars.Wars.Count == 0 ? null
    : new Game.Server.War.WarService(built.Wars, new Game.Server.War.WarOptions(), warRoster, warGuilds, new GatewayPartyDirectory(gateway, chat), built.Calendar, worldTime,
        TimeProvider.System, clock, log);
if (wars is not null)
{
    gateway.War = wars;
    wars.Start();
}
// T-818: personal storage, the account's, opened at an NPC; its moves take the guild storage's road (a hold, the tick, the save). The rate limit and the tick's wait are the guild's.
if (database is not null)
    gateway.Storage = new Game.Server.Storage.PersonalStorage(content.Balance.Storage, new PostgresPersonalStorageStore(database, localWorld.Id), saves!.NextItemId,
        i => gateway.Enqueue(i) == EnqueueResult.Accepted, guildOptions.PaymentWaitMs, guildOptions.IntentsPerMinute, guildOptions.IntentBurst, TimeProvider.System, log) { Crafters = crafters };
// T-1053 (ADR-008 R9-R14): the account's premium currency and its append-only ledger. Accounts need a database, so does it. The wallet tells the gateway of every change (rule 7),
// and the gateway sends the account's sessions their balance, display only.
var premium = database is null ? null : new Game.Server.Premium.PremiumWallet(new PostgresPremiumStore(database), log, TimeProvider.System);
if (premium is not null)
{
    premium.Bus.Subscribe<Game.Server.Premium.PremiumBalanceChanged>(e => gateway.PostPremiumBalance(e.Account, e.Balance));
    gateway.Premium = premium;
}
gateway.Trade = new Game.Server.Trade.TradeGate(tradeOptions, new GatewayPartyDirectory(gateway, chat), i => gateway.Enqueue(i), TimeProvider.System);
// T-1024: stall intents are rate-limited per account and checked against the block lists, both ways, before the tick decides the rest.
gateway.Stalls = new Game.Server.Vending.StallGate(stallOptions, gateway.StallBlocked, i => gateway.Enqueue(i), TimeProvider.System);
// T-1025: channel intents are rate-limited per account before the tick decides the rest.
gateway.Channels = new Game.Server.Channels.ChannelGate(new Game.Server.Channels.ChannelGateOptions(), i => gateway.Enqueue(i), TimeProvider.System);
// T-819: one character in play per account across worlds; the login writes the presence, the heartbeat ends games the account began elsewhere.
var presence = worldStore is null ? null : new Game.Server.Worlds.WorldPresence(worldStore, localWorld.Id);
gateway.Presence = presence;
// T-824 (ADR-002 row 651): a process whose world row another one took keeps its games and takes no new login. Wired before the heartbeat starts; the admin API shows it and refuses by it.
var worldLogins = new WorldLogins(gateway);
if (beacon is not null) beacon.RowLost += worldLogins.LoseRow;
GatewayHost host;
try
{
    if (accounts is not null) accounts.InWorld = id => gateway.HoldsCharacter(id) || saves!.Holds(id); // a character in the world, on its way in, or not saved yet is not deleted
    if (accounts is not null) accounts.SessionsEnded = gateway.EndSessions; // T-710: what played with them ends
    // T-1024: deleting a character whose stall stands without its owner closes the stall and waits (up to 5 s) for the character's last save to land.
    if (accounts is not null)
        accounts.Vacate = async (id, cancellation) =>
        {
            if (!gateway.EndOfflineStall(id)) return;
            for (var waited = 0; waited < 5000 && (gateway.HoldsCharacter(id) || saves!.Holds(id)); waited += 50) await Task.Delay(50, cancellation);
        };
    host = await GatewayHost.StartAsync(gateway, accounts: accounts is null ? null : new AccountEndpoints(accounts, log));
}
catch (Exception e) when (e is InvalidOperationException or IOException)
{
    log.Error("Gateway could not start: " + e.Message);
    if (saves is not null) await saves.DrainAsync(TimeSpan.Zero);
    if (beacon is not null) await beacon.StopAsync();
    return 1;
}
AdminHost? adminHost = null;
if (adminOptions.Enabled)
{
    try
    {
        var adminStore = new PostgresAdminStore(database!);
        var adminEvents = new AdminEvents(log);
        var road = new AdminRoad(world, gateway, adminStore, adminOptions, TimeProvider.System)
        {
            Moderation = moderation, Checks = checks, ChatReports = chatStore, NextItemId = saves is null ? null : saves.NextItemId, Content = content, EraseWait = TimeSpan.FromDays(options.AccountEraseDays),
            Local = localWorld, Worlds = worldStore,   // T-821: the world staff run, and the shared list
            Logins = worldLogins,
            Premium = premium,   // T-1053: staff read, grant and revoke premium currency
        };
        var commands = new AdminCommands(AdminCommandTable.AllCommands(), road, adminEvents, log);
        var api = new AdminApi(adminOptions, new ServiceCredential(Environment.GetEnvironmentVariable(adminOptions.CredentialEnv)!), new AdminRateLimit(adminOptions, TimeProvider.System),
            commands, adminStore, new AdminStatusSource(world, gateway, saves, log, contentHash, startedAt), gateway, log, moderation, road.Maintenance, chatStore);
        adminHost = await AdminHost.StartAsync(adminOptions, host.Endpoint.Port, api);
    }
    catch (Exception e) when (e is InvalidOperationException or IOException)
    {
        log.Error("Admin API could not start: " + e.Message);
        await host.StopAsync();
        await host.DisposeAsync();
        if (saves is not null) await saves.DrainAsync(TimeSpan.Zero);
        if (beacon is not null) await beacon.StopAsync();
        return 1;
    }
}

// T-801: hot reload (development only; refused above otherwise). A valid change swaps in between ticks; clients are told when the display bundle changed.
using var reloader = options.HotReload ? new ContentReloader(options.ContentDir, options.Theme, world, built, contentHash, next =>
{
    var start = new NewCharacters(next);
    return player => progressions.TryGet(player.Id, out var state) ? start.CreateStats(state) : null;
}, log) : null;
if (reloader is not null)
{
    reloader.Reloaded += (next, hash) =>
    {
        loader?.Swap(next.Database);
        live.Set(next.Database);
        var told = gateway.ContentChanged(hash);
        if (told > 0) log.Info($"[reload] told {told} session(s) that the content changed (hash {hash}).");
    };
}

using var stop = new ManualResetEventSlim();
void RequestStop(PosixSignalContext context)
{
    context.Cancel = true; // keep the process alive; we shut down ourselves
    stop.Set();
}
using var sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, RequestStop);
using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, RequestStop);

// T-1020: made last, so that a private instance's tick thread starts after everyone above has subscribed to its events.
var runners = new InstanceRunners(world, clock, log, !options.LegacyTimer);
log.Info($"Starting {runners.Count} map instance(s) at {TickRate.Hz} Hz, seed {seed}, {pipeline.Count} system(s): " +
         string.Join(", ", world.Instances.Select(i => $"{i.MapId} {i.Grid.Width}x{i.Grid.Height}")));
calendar.Start();   // before the first tick, so it has a wall time
var localNow = built.Calendar.LocalAt(calendar.Sample());
log.Info($"Calendar: {built.Calendar.Zone.Id}, local time {localNow.Year:0000}-{localNow.Month:00}-{localNow.Day:00} {localNow.Hour:00}:{localNow.Minute:00}, game day {built.Calendar.GameDay(calendar.Sample())}, " +
         $"{built.Calendar.ScheduleCount} schedule(s){(options.CalendarNow is null ? "" : " (clock set by --calendar-now)")}");
runners.Start();
reloader?.Start();
gateway.Start();
beacon?.Start(gateway, presence);   // T-819: the world's row every --world-heartbeat-ms, off the tick threads
chat.Start();
await using var eraser = database is null ? null : AccountEraser.Start(new PostgresAccountStore(database), TimeProvider.System, log); // T-703
await using var banWatch = moderation is null ? null : BanWatch.Start(moderation, gateway, TimeProvider.System, log); // T-806: bans made through another process end games here too
log.Info($"Gateway listening on {host.Endpoint}{(accounts is null ? "" : " (account endpoints on the same port)")}");
if (adminHost is not null) log.Info($"Admin API listening on {adminHost.Endpoint} (T-804; docs/ADMIN_API.md)");
log.Info(options.DurationSeconds is { } d ? $"Running for {d} s." : "Running. Press Ctrl+C to stop.");

if (options.DurationSeconds is { } seconds) stop.Wait(TimeSpan.FromSeconds(seconds));
else stop.Wait();

var unsaved = 0;
if (eraser is not null) await eraser.DisposeAsync(); // an erasure in progress is one transaction: it is finished or undone
if (banWatch is not null) await banWatch.DisposeAsync();
log.Info($"Stopping: saying bye to {gateway.SessionCount} session(s), releasing {gateway.CharactersInGrace} character(s) in their grace period, " +
         "then finishing the current tick of each instance.");
if (adminHost is not null)
{
    await adminHost.StopAsync(); // no admin command starts while the sessions are said bye to
    await adminHost.DisposeAsync();
}
await gateway.ShutdownAsync();
await host.StopAsync();
await host.DisposeAsync();
if (beacon is not null) await beacon.StopAsync();   // T-819: the list shows the world offline from now
if (saves is not null)
{
    // The instances still tick: every character leaves on its own, is copied there, and the copies land here.
    var report = await saves.DrainAsync(TimeSpan.FromMilliseconds(saves.Options.ShutdownWaitMs));
    var stats = saves.Stats;
    if (report.Failed.Count == 0) log.Info($"Every character is saved ({report.Took.TotalMilliseconds:0} ms; {stats.Saves} save(s) in {stats.Groups} transaction(s) since the start, {stats.Failures} failed).");
    else log.Error($"{report.Failed.Count} character(s) NOT SAVED after {report.Took.TotalMilliseconds:0} ms: {string.Join(", ", report.Failed)}.");
    unsaved = report.Failed.Count;
}
if (database is not null) await database.DisposeAsync();
foreach (var runner in runners.Stop())
    log.Info($"[{runner.Instance.MapId}] stopped after tick {runner.Instance.TickNumber}; lifetime: {runner.Lifetime}");
log.Info($"Gateway: {gateway.Stats.Accepted} connection(s), {gateway.Stats.MessagesIn} message(s) in, {gateway.Stats.MessagesOut} out " +
         $"({gateway.Stats.BytesOut} bytes), sinks {gateway.Stats.SinkCalls} call(s) in {gateway.Stats.SinkTime.TotalMilliseconds:0.0} ms");
log.Info("Server stopped.");
return unsaved == 0 ? 0 : 3;
