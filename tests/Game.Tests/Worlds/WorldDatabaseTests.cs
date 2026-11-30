using Game.Server.Accounts;
using Game.Server.Persistence;
using Game.Server.World;
using Game.Server.World.Saving;
using Game.Server.Worlds;
using Game.Shared.Accounts;
using Game.Shared.Guild;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.Accounts;
using Game.Tests.Network;
using Game.Tests.Server;
using Game.Tests.World;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Game.Tests.Worlds;

/// <summary>
/// T-819 (ADR-004) against a real PostgreSQL: the world's row written, refreshed and marked offline, a second process with the same id refused, a dead row offline, the list, names and slots per
/// world, the migration of existing rows, a creation on a closed world, guilds and storage per world, <c>bye wrong_world</c>, and one account playing on two worlds. Two worlds are two gateways
/// (two <see cref="GatewayRig"/>s, each with its own server run and saves) in this one test process on one database: nothing in a world is static, so nothing keeps them from sharing a process.
/// </summary>
[Trait("Category", "Database")]
public sealed class WorldDatabaseTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    private static readonly DateTime Now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
    private static readonly IReadOnlyList<GuildRankRecord> Ranks = [new("Leader", []), new("Officer", [GuildPermissions.Invite]), new("Member", [])];
    private readonly ListLog _log = new();

    private GameDatabase Database => fixture.Database ?? throw new InvalidOperationException(DatabaseFactAttribute.ConnectionVariable + " is not set.");

    private PostgresAccountStore Accounts => new(Database);

    private PostgresWorldStore Worlds => new(Database);

    private static string Tag() => new(System.Security.Cryptography.RandomNumberGenerator.GetItems<char>("abcdefghijklmnopqrstuvwxyz", 10));

    /// <summary>A world id no other test uses.</summary>
    private static string WorldId() => "w" + Tag();

    private static WorldBeat Beat(string id, int players = 0, int limit = 100, bool logins = true, bool characters = true) => new(id, "World " + id[..4], null, players, limit, logins, characters);

    private async Task<Guid> AccountAsync()
    {
        var account = Guid.NewGuid();
        (await Accounts.TryCreateAccountAsync(account, "w" + Tag(), "hash", Now, default)).ShouldBeTrue();
        return account;
    }

    private async Task<Guid> CharacterAsync(Guid account, string world, string? name = null)
    {
        name ??= "C" + Tag();
        var (outcome, made) = await Accounts.CreateCharacterAsync(account, world, Guid.NewGuid(), name, CharacterNameRules.Key(name), "job.wanderer", 3, null, Now, default);
        outcome.ShouldBe(CreateCharacterOutcome.Created);
        return made!.Id;
    }

    private async Task<WorldRow> RowAsync(string world)
    {
        await using var db = Database.Open();
        return await db.Worlds.AsNoTracking().SingleAsync(w => w.Id == world);
    }

    private async Task AgeAsync(string world, int ms)
    {
        await using var db = Database.Open();
        await db.Database.ExecuteSqlAsync($"UPDATE worlds SET seen_at = now() - {ms} * interval '1 millisecond' WHERE id = {world}");
    }

    // ---- the world's row -------------------------------------------------------------------------------------------------------------------------

    [DatabaseFact]
    public async Task The_row_is_written_at_start_refreshed_by_each_heartbeat_and_marked_offline_at_a_clean_stop()
    {
        var id = WorldId();
        await using var rig = await GatewayRig.StartAsync(o => o with { MaxSessions = 4 });
        var world = new LocalWorld(id, "Ashford", "wss://ashford.example/ws");
        await using var beacon = new WorldBeacon(Worlds, world, 60_000, 15_000, _log);
        (await beacon.ClaimAsync(rig.Gateway.PlayerLimit, true, default)).ShouldBeTrue();
        var first = await RowAsync(id);
        (first.Name, first.PublicAddress, first.Players, first.PlayerLimit, first.OpenForLogins, first.OpenForCharacters, first.StoppedAt, first.Instance)
            .ShouldBe(("Ashford", "wss://ashford.example/ws", 0, 4, true, true, (DateTime?)null, beacon.Instance));

        beacon.Start(rig.Gateway, null);
        await rig.JoinAsync("a");
        await rig.JoinAsync("b");
        rig.Gateway.SetPlayerLimit(2);
        rig.Gateway.InMaintenance = true;
        world.OpenForCharacters = false;
        await Task.Delay(20);
        await beacon.BeatOnceAsync(default);
        var second = await RowAsync(id);
        (second.Players, second.PlayerLimit, second.OpenForLogins, second.OpenForCharacters).ShouldBe((2, 2, false, false), "as the player limit counts them, the live limit, maintenance");
        second.SeenAt.ShouldBeGreaterThan(first.SeenAt, "the database's clock");
        beacon.Beats.ShouldBe(1);
        var listed = (await Worlds.FindAsync(id, default))!;
        WorldStatus.Of(listed, TestGrids.SampleContent.Balance.Worlds).ShouldBe(WorldStatuses.Closed);

        await beacon.StopAsync();
        var stopped = await RowAsync(id);
        stopped.StoppedAt.ShouldNotBeNull();
        WorldStatus.Of((await Worlds.FindAsync(id, default))!, TestGrids.SampleContent.Balance.Worlds).ShouldBe(WorldStatuses.Offline, "offline at once, not after the timeout");
    }

    [DatabaseFact]
    public async Task A_second_process_with_the_same_world_id_is_refused_while_the_first_ones_row_is_alive()
    {
        var id = WorldId();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        (await Worlds.StartAsync(Beat(id), first, 15_000, default)).ShouldBe(WorldStartOutcome.Started);
        (await Worlds.StartAsync(Beat(id), second, 15_000, default)).ShouldBe(WorldStartOutcome.AlreadyRunning);
        (await RowAsync(id)).Instance.ShouldBe(first, "nothing of the first one's row was changed");
        (await Worlds.StartAsync(Beat(id, players: 3), first, 15_000, default)).ShouldBe(WorldStartOutcome.Started, "a process may take its own row again");

        await AgeAsync(id, 16_000);   // the first one died: its row went stale
        (await Worlds.StartAsync(Beat(id), second, 15_000, default)).ShouldBe(WorldStartOutcome.Started);
        (await Worlds.BeatAsync(Beat(id), first, default)).ShouldBeFalse("the old process never writes over its successor");
        (await Worlds.BeatAsync(Beat(id), second, default)).ShouldBeTrue();

        await Worlds.StopAsync(id, second, default);
        var third = Guid.NewGuid();
        (await Worlds.StartAsync(Beat(id), third, 15_000, default)).ShouldBe(WorldStartOutcome.Started, "after a clean stop at once");

        // Two at once: exactly one gets the row.
        var raced = WorldId();
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Worlds.StartAsync(Beat(raced), Guid.NewGuid(), 15_000, default)));
        outcomes.Count(o => o == WorldStartOutcome.Started).ShouldBe(1);
    }

    [DatabaseFact]
    public async Task A_beacon_that_finds_its_world_alive_elsewhere_refuses_to_start()
    {
        var id = WorldId();
        var twin = Guid.NewGuid();
        (await Worlds.StartAsync(Beat(id), twin, 15_000, default)).ShouldBe(WorldStartOutcome.Started);
        using var stop = new CancellationTokenSource();
        var alive = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(100);
                await Worlds.BeatAsync(Beat(id), twin, default);   // the other process's heartbeat
            }
        });
        await using var beacon = new WorldBeacon(Worlds, new LocalWorld(id, "Twin"), 5_000, 15_000, _log) { RecheckMs = 300 };
        (await beacon.ClaimAsync(10, true, default)).ShouldBeFalse();
        await stop.CancelAsync();
        await alive;
        _log.Lines.ShouldContain(l => l.Contains("wrote its row again"));
        (await RowAsync(id)).Instance.ShouldBe(twin);
    }

    [DatabaseFact]
    public async Task A_beacon_takes_the_row_of_a_crashed_process_once_it_is_stale()
    {
        var id = WorldId();
        (await Worlds.StartAsync(Beat(id), Guid.NewGuid(), 15_000, default)).ShouldBe(WorldStartOutcome.Started);
        await AgeAsync(id, 13_500);   // killed a moment ago: it never writes again
        await using var beacon = new WorldBeacon(Worlds, new LocalWorld(id, "Next"), 5_000, 15_000, _log) { RecheckMs = 200 };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        (await beacon.ClaimAsync(10, true, default)).ShouldBeTrue();
        watch.ElapsedMilliseconds.ShouldBeInRange(1_000, 10_000, "it waited for the row to go stale, not longer");
        (await RowAsync(id)).Instance.ShouldBe(beacon.Instance);
        _log.Lines.ShouldContain(l => l.Contains("waiting up to"));
    }

    [DatabaseFact]
    public async Task A_dead_row_becomes_offline_and_the_list_has_every_world_with_the_accounts_characters_but_no_player_counts()
    {
        var (live, dead) = (WorldId(), WorldId());
        (await Worlds.StartAsync(Beat(live, players: 90, limit: 100), Guid.NewGuid(), 15_000, default)).ShouldBe(WorldStartOutcome.Started);
        (await Worlds.StartAsync(Beat(dead), Guid.NewGuid(), 15_000, default)).ShouldBe(WorldStartOutcome.Started);
        await AgeAsync(dead, 15_000);
        var account = await AccountAsync();
        await CharacterAsync(account, live);
        await CharacterAsync(account, live);
        await CharacterAsync(account, dead);

        var service = new ServiceRig(store: Accounts).Service;
        service.Worlds = Worlds;
        var token = (await service.RegisterAsync("w" + Tag(), ServiceRig.Password, "a", default)).Value!.Token;
        var list = (await Worlds.ListAsync(account, default)).Where(w => w.Beat.Id == live || w.Beat.Id == dead).ToDictionary(w => w.Beat.Id);
        (list[live].Characters, list[dead].Characters).ShouldBe((2, 1));
        var content = TestGrids.SampleContent.Balance.Worlds;
        (WorldStatus.Of(list[live], content), WorldStatus.Of(list[dead], content)).ShouldBe((WorldStatuses.Busy, WorldStatuses.Offline));
        var answer = (await service.ListWorldsAsync(token, default)).Value!;
        answer.Worlds.Single(w => w.Id == live).ShouldBe(new WorldRecord(live, "World " + live[..4], null, WorldStatuses.Busy, true, 0), "another account: none of its characters");
        typeof(WorldRecord).GetProperties().Select(p => p.Name).ShouldBe(["Id", "Name", "Address", "Status", "NewCharacters", "Characters"]);
    }

    // ---- characters per world ---------------------------------------------------------------------------------------------------------------

    [DatabaseFact]
    public async Task Names_and_slots_are_per_world()
    {
        var (east, west) = (WorldId(), WorldId());
        var name = "N" + Tag();
        var (ada, bea) = (await AccountAsync(), await AccountAsync());
        await CharacterAsync(ada, east, name);
        await CharacterAsync(bea, west, name.ToUpperInvariant()[..1] + name[1..]);   // the same name on another world
        (await Accounts.CreateCharacterAsync(bea, east, Guid.NewGuid(), name, CharacterNameRules.Key(name), "job.x", 3, null, Now, default)).Outcome
            .ShouldBe(CreateCharacterOutcome.NameTaken, "taken on that world only");
        for (var i = 0; i < 2; i++) await CharacterAsync(ada, east);
        (await Accounts.CreateCharacterAsync(ada, east, Guid.NewGuid(), "X" + Tag(), Tag(), "job.x", 3, null, Now, default)).Outcome.ShouldBe(CreateCharacterOutcome.NoFreeSlot);
        await CharacterAsync(ada, west);   // three slots on each world
        (await Accounts.ListCharactersAsync(ada, east, default)).Select(c => c.Slot).ShouldBe([0, 1, 2]);
        (await Accounts.ListCharactersAsync(ada, west, default)).ShouldHaveSingleItem().Slot.ShouldBe(0);
        (await Accounts.ListCharactersAsync(ada, west, default)).Single().World.ShouldBe(west);
    }

    [DatabaseFact]
    public async Task A_creation_on_a_world_closed_to_new_characters_or_unknown_is_refused()
    {
        var (open, closed) = (WorldId(), WorldId());
        await Worlds.StartAsync(Beat(open), Guid.NewGuid(), 15_000, default);
        await Worlds.StartAsync(Beat(closed, characters: false), Guid.NewGuid(), 15_000, default);
        var rig = new ServiceRig(store: Accounts);
        rig.Service.Worlds = Worlds;
        var token = (await rig.Service.RegisterAsync("w" + Tag(), ServiceRig.Password, "a", default)).Value!.Token;
        (await rig.Service.CreateAsync(token, "C" + Tag(), null, closed, default)).Error.ShouldBe(AccountErrors.WorldClosed);
        (await rig.Service.CreateAsync(token, "C" + Tag(), null, WorldId(), default)).Error.ShouldBe(AccountErrors.UnknownWorld);
        var made = (await rig.Service.CreateAsync(token, "C" + Tag(), null, open, default)).Value!;
        (await rig.Service.ListAsync(token, open, default)).Value!.Characters.ShouldHaveSingleItem().Id.ShouldBe(made.Id);
        (await rig.Service.ListAsync(token, default)).Value!.Characters.ShouldBeEmpty("this process is world main");
        (await rig.Service.DeleteAsync(token, Guid.Parse(made.Id), default)).Error.ShouldBe(AccountErrors.UnknownCharacter, "left out, the world is main: not this character's");
        (await rig.Service.DeleteAsync(token, Guid.Parse(made.Id), open, default)).Error.ShouldBeNull();
    }

    [DatabaseFact]
    public async Task The_migration_puts_existing_characters_guilds_and_storage_in_main()
    {
        var connection = fixture.NewConnectionString();
        await using (var db = new GameDb(new DbContextOptionsBuilder<GameDb>().UseNpgsql(connection).Options))
        {
            await db.GetService<IMigrator>().MigrateAsync("20261130031125_AccountStorage");   // the schema before T-819
            var (account, character) = (Guid.NewGuid(), Guid.NewGuid());
            await db.Database.ExecuteSqlAsync($"INSERT INTO accounts (id, username, password_hash, created_at, password_changed_at) VALUES ({account}, 'olduser', 'h', {Now}, {Now})");
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO characters (id, account_id, slot, name, name_key, job_id, created_at) VALUES ({character}, {account}, 0, 'Oldname', 'oldname', 'job.wanderer', {Now})");
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO guilds (name, name_key, emblem, notice, version, created_at, founded_at) VALUES ('Old Guild', 'old guild', 'icon.emblem.oak', '', 1, {Now}, {Now})");
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO account_storage (account_id, quantity, cards, refine, currency, created_at) VALUES ({account}, 0, ARRAY[]::text[], 0, 77, {Now})");
            await db.GetService<IMigrator>().MigrateAsync();
        }
        var database = new GameDatabase(connection);
        await using (database)
        {
            (await database.CheckSchemaAsync()).ShouldBe(SchemaState.UpToDate);
            await using var db = database.Open();
            (await db.Characters.AsNoTracking().SingleAsync()).WorldId.ShouldBe(WorldIds.Main);
            (await db.Guilds.AsNoTracking().SingleAsync()).WorldId.ShouldBe(WorldIds.Main);
            var head = await db.AccountStorage.AsNoTracking().SingleAsync();
            (head.WorldId, head.Currency).ShouldBe((WorldIds.Main, 77L));
            var account = head.AccountId;
            var accounts = new PostgresAccountStore(database);
            (await accounts.ListCharactersAsync(account, default)).ShouldHaveSingleItem().Name.ShouldBe("Oldname", "a call without a world is main, as before");
            (await accounts.CreateCharacterAsync(account, Guid.NewGuid(), "OLDNAME", "oldname", "job.x", 3, null, Now, default)).Outcome.ShouldBe(CreateCharacterOutcome.NameTaken);
            (await accounts.CreateCharacterAsync(account, "east", Guid.NewGuid(), "Oldname", "oldname", "job.x", 3, null, Now, default)).Outcome.ShouldBe(CreateCharacterOutcome.Created);
            (await new PostgresPersonalStorageStore(database).ReadAsync(account, default)).Currency.ShouldBe(77, "main's storage is the old one");
            (await new PostgresPersonalStorageStore(database, "east").ReadAsync(account, default)).Currency.ShouldBe(0);
        }
    }

    // ---- guilds and storage per world ------------------------------------------------------------------------------------------------------

    [DatabaseFact]
    public async Task Guilds_belong_to_their_founders_world_and_never_take_anyone_from_another()
    {
        var (east, west) = (WorldId(), WorldId());
        var (leaderEast, leaderWest, stranger) = (await CharacterAsync(await AccountAsync(), east), await CharacterAsync(await AccountAsync(), west), await CharacterAsync(await AccountAsync(), west));
        var (eastStore, westStore) = (new PostgresGuildStore(Database, east), new PostgresGuildStore(Database, west));
        var name = "Oak " + char.ToUpperInvariant(Tag()[0]) + Tag()[1..6];
        var key = name.ToLowerInvariant();
        var (refused, eastGuild) = await eastStore.ReserveAsync(leaderEast, name, key, "icon.emblem.oak", Ranks, [], Now, default);
        refused.ShouldBeNull();
        var (refusedWest, westGuild) = await westStore.ReserveAsync(leaderWest, name, key, "icon.emblem.oak", Ranks, [], Now, default);
        refusedWest.ShouldBeNull("guild names are unique per world");
        await using (var db = Database.Open())
        {
            await db.Database.ExecuteSqlAsync($"UPDATE guilds SET founded_at = now() WHERE id IN ({eastGuild}, {westGuild})");
            (await db.Guilds.AsNoTracking().SingleAsync(g => g.Id == eastGuild)).WorldId.ShouldBe(east);
        }
        var sameWorld = await CharacterAsync(await AccountAsync(), east);
        (await eastStore.ReserveAsync(sameWorld, name, key, "icon.emblem.oak", Ranks, [], Now, default)).Refusal.ShouldBe(GuildReasons.NameTaken);

        (await eastStore.CheckInviteAsync(leaderEast, stranger, 30, default)).Refusal.ShouldBe(GuildReasons.InvalidTarget, "an invite across worlds");
        (await eastStore.JoinAsync(eastGuild, leaderEast, stranger, 30, Now, default)).Refusal.ShouldBe(GuildReasons.NoInvite, "a join across worlds");
        (await eastStore.CheckInviteAsync(leaderEast, sameWorld, 30, default)).Refusal.ShouldBeNull();
        (await eastStore.JoinAsync(eastGuild, leaderEast, sameWorld, 30, Now, default)).Refusal.ShouldBeNull();

        (await westStore.VersionsAsync([eastGuild, westGuild], default)).Keys.ShouldBe([westGuild], "the refresh reads its own world's guilds only");
        (await eastStore.VersionsAsync([eastGuild, westGuild], default)).Keys.ShouldBe([eastGuild]);
    }

    [DatabaseFact]
    public async Task Personal_storage_is_per_account_per_world()
    {
        var (east, west) = (WorldId(), WorldId());
        var account = await AccountAsync();
        var (onEast, onWest) = (await CharacterAsync(account, east), await CharacterAsync(account, west));
        var (eastStorage, westStorage) = (new PostgresPersonalStorageStore(Database, east), new PostgresPersonalStorageStore(Database, west));
        (await eastStorage.HoldDepositAsync(account, onEast, item: true, 0, size: 1, 1_000, Now, default)).Refusal.ShouldBeNull();
        (await eastStorage.HoldDepositAsync(account, onEast, item: true, 0, size: 1, 1_000, Now, default)).Refusal.ShouldBe(StorageReasons.StorageFull, "east's one place is taken");
        (await westStorage.HoldDepositAsync(account, onWest, item: true, 0, size: 1, 1_000, Now, default)).Refusal.ShouldBeNull("west has a storage of its own");
        await using var db = Database.Open();
        var heads = await db.AccountStorage.AsNoTracking().Where(s => s.AccountId == account && s.ItemId == null && s.HoldId == null).Select(s => s.WorldId).ToListAsync();
        heads.Order().ShouldBe(new[] { east, west }.Order(), "one head row per account per world");
    }

    // ---- hello and one character in play across worlds ---------------------------------------------------------------------------------------

    private Task<GatewayRig> WorldRigAsync(string world) => GatewayRig.StartAsync(accounts: new AccountRigOptions(Accounts, new FakeHasher(), new AccountLimits(), TimeProvider.System)
    {
        Characters = new PostgresCharacterStore(Database), SaveOptions = new CharacterSaveOptions { IntervalMs = 500, SpacingMs = 100 },
        World = new LocalWorld(world, "World " + world[..4]), Worlds = Worlds,
    });

    [DatabaseFact]
    public async Task A_character_of_another_world_is_bye_wrong_world_on_its_gateway()
    {
        var (east, west) = (WorldId(), WorldId());
        await using var eastRig = await WorldRigAsync(east);
        await using var westRig = await WorldRigAsync(west);
        var token = (await eastRig.Accounts!.RegisterAsync("w" + Tag(), ServiceRig.Password, "a", default)).Value!.Token;   // one account, every world
        var onWest = (await westRig.Accounts!.CreateAsync(token, "C" + Tag(), default)).Value!.Id;
        var wrong = await eastRig.PlayAsync(token, onWest);
        (await wrong.WaitForByeAsync()).ShouldBe(ByeReasons.WrongWorld);
        var right = await westRig.PlayAsync(token, onWest);
        await right.WaitForAsync<WelcomeMessage>();
    }

    [DatabaseFact]
    public async Task One_account_on_two_worlds_the_first_game_ends_saved_and_nothing_is_duplicated()
    {
        var (east, west) = (WorldId(), WorldId());
        await using var eastRig = await WorldRigAsync(east);
        await using var westRig = await WorldRigAsync(west);
        await using var eastBeacon = new WorldBeacon(Worlds, eastRig.Accounts!.World, 60_000, 15_000, _log);
        (await eastBeacon.ClaimAsync(10, true, default)).ShouldBeTrue();
        eastBeacon.Start(eastRig.Gateway, eastRig.Gateway.Presence);
        var token = (await eastRig.Accounts.RegisterAsync("w" + Tag(), ServiceRig.Password, "a", default)).Value!.Token;
        var onEast = (await eastRig.Accounts.CreateAsync(token, "C" + Tag(), default)).Value!.Id;
        var onWest = (await westRig.Accounts!.CreateAsync(token, "C" + Tag(), default)).Value!.Id;

        var first = await eastRig.PlayAsync(token, onEast);
        await first.WaitForAsync<InventoryMessage>();
        eastRig.Inventories.TryGet(new EntityId(first.Id), out var bag).ShouldBeTrue();
        bag.Currency = 4321;
        var eastItems = bag.Entries.Select(e => e.Id).ToList();
        eastItems.ShouldNotBeEmpty("the start items");

        var second = await westRig.PlayAsync(token, onWest);
        await second.WaitForAsync<WelcomeMessage>();
        first.Closed.ShouldBeFalse("east learns of it at its next heartbeat, not before");
        await eastBeacon.BeatOnceAsync(default);   // the heartbeat (every --world-heartbeat-ms; called here at once)
        (await first.WaitForByeAsync()).ShouldBe(ByeReasons.Replaced);
        await Poll.UntilAsync(() => eastRig.Gateway.HoldsCharacter(Guid.Parse(onEast)) || eastRig.Saves!.Holds(Guid.Parse(onEast)), held => !held, "the east character left and its save landed");
        second.Closed.ShouldBeFalse("the newer game plays on");

        await using var db = Database.Open();
        var state = await db.CharacterStates.AsNoTracking().SingleAsync(s => s.CharacterId == Guid.Parse(onEast));
        (state.Currency, state.HeldBy).ShouldBe((4321L, (long?)null), "saved like any leave, and released");
        (await db.Items.AsNoTracking().Where(i => i.CharacterId == Guid.Parse(onEast)).Select(i => i.Id).ToListAsync()).Order().ShouldBe(eastItems.Order());
        westRig.Inventories.TryGet(new EntityId(second.Id), out var westBag).ShouldBeTrue();
        westBag.Entries.Select(e => e.Id).Intersect(eastItems).ShouldBeEmpty("two worlds' characters never share an item");
        var owner = await db.Characters.AsNoTracking().Where(c => c.Id == Guid.Parse(onEast)).Select(c => c.AccountId).SingleAsync();
        (await db.AccountPresence.AsNoTracking().SingleAsync(p => p.AccountId == owner)).WorldId.ShouldBe(west, "the account's newest game");

        // Back on east: west's game ends at west's next look; east's does not end at its own.
        var westBeacon = new WorldBeacon(Worlds, westRig.Accounts.World, 60_000, 15_000, _log);
        await using (westBeacon)
        {
            (await westBeacon.ClaimAsync(10, true, default)).ShouldBeTrue();
            westBeacon.Start(westRig.Gateway, westRig.Gateway.Presence);
            var again = await eastRig.PlayAsync(token, onEast);
            await again.WaitForAsync<WelcomeMessage>();
            await eastBeacon.BeatOnceAsync(default);
            again.Closed.ShouldBeFalse("a world never ends a game the account began on it");
            await westBeacon.BeatOnceAsync(default);
            (await second.WaitForByeAsync()).ShouldBe(ByeReasons.Replaced);
        }
    }

    [DatabaseFact]
    public async Task A_game_that_began_here_after_the_question_is_kept()
    {
        var (east, west) = (WorldId(), WorldId());
        await using var eastRig = await WorldRigAsync(east);
        var account = (await eastRig.Accounts!.RegisterAsync("w" + Tag(), ServiceRig.Password, "a", default)).Value!.Token;
        var onEast = (await eastRig.Accounts.CreateAsync(account, "C" + Tag(), default)).Value!.Id;
        var client = await eastRig.PlayAsync(account, onEast);
        await client.WaitForAsync<WelcomeMessage>();
        var id = eastRig.Gateway.LinksOf(eastRig.Gateway.PlayingAccounts().Single()).Single().AccountId!.Value;
        // A login elsewhere, then one here again that lands while this world's look is under way: the look's answer is older.
        var slow = new SlowWorlds(Worlds);
        var presence = new WorldPresence(slow, east);
        await Worlds.TakeAccountAsync(id, west, default);
        var look = presence.EndElsewhereAsync(eastRig.Gateway, default);
        await slow.Asked.Task;
        await presence.TakeAsync(id, default);
        slow.Answer.SetResult();
        (await look).ShouldBe(0);
        client.Closed.ShouldBeFalse();
    }

    /// <summary>A world store whose <see cref="PlayingElsewhereAsync"/> reads first and answers when the test says so.</summary>
    private sealed class SlowWorlds(IWorldStore inner) : IWorldStore
    {
        public readonly TaskCompletionSource Asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<WorldStartOutcome> StartAsync(WorldBeat beat, Guid instance, int staleAfterMs, CancellationToken cancellation) => inner.StartAsync(beat, instance, staleAfterMs, cancellation);
        public Task<bool> BeatAsync(WorldBeat beat, Guid instance, CancellationToken cancellation) => inner.BeatAsync(beat, instance, cancellation);
        public Task StopAsync(string world, Guid instance, CancellationToken cancellation) => inner.StopAsync(world, instance, cancellation);
        public Task<IReadOnlyList<WorldListing>> ListAsync(Guid? account, CancellationToken cancellation) => inner.ListAsync(account, cancellation);
        public Task<WorldListing?> FindAsync(string world, CancellationToken cancellation) => inner.FindAsync(world, cancellation);
        public Task TakeAccountAsync(Guid account, string world, CancellationToken cancellation) => inner.TakeAccountAsync(account, world, cancellation);

        public async Task<IReadOnlyList<Guid>> PlayingElsewhereAsync(IReadOnlyCollection<Guid> accounts, string world, CancellationToken cancellation)
        {
            var read = await inner.PlayingElsewhereAsync(accounts, world, cancellation);
            Asked.SetResult();
            await Answer.Task;
            return read;
        }
    }
}
