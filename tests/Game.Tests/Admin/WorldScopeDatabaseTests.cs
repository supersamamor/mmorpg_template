using System.Text.Json;
using Game.Server.Accounts;
using Game.Server.Admin;
using Game.Server.Persistence;
using Game.Server.World.Saving;
using Game.Server.Worlds;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.Accounts;
using Game.Tests.Network;
using Game.Tests.Server;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Game.Tests.Admin;

/// <summary>
/// T-821 (ADR-004 points 9 and 10) against a real PostgreSQL, with two worlds in one test process as T-819 runs them (ADR-002 row 630): each world is a gateway rig with its own admin API, on
/// one database. Character fixes and lookups follow the character's world, a kick the game's; the live settings reach the world's row at its heartbeat and so the players' list; a restart
/// takes the start options again; the audit row has its world, the search filters by it, and the append-only triggers still hold.
/// </summary>
[Trait("Category", "Database")]
public sealed class WorldScopeDatabaseTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    private readonly ListLog _log = new();

    private GameDatabase Database => fixture.Database ?? throw new InvalidOperationException(DatabaseFactAttribute.ConnectionVariable + " is not set.");

    private PostgresWorldStore Worlds => new(Database);

    private static string Tag() => new(System.Security.Cryptography.RandomNumberGenerator.GetItems<char>("abcdefghijklmnopqrstuvwxyz", 10));

    /// <summary>A world id no other test uses.</summary>
    private static string WorldId() => "s" + Tag();

    private Task<AdminRig> WorldAsync(string world, bool openForCharacters = true) => AdminRig.StartAsync(store: new PostgresAdminStore(Database),
        accounts: new AccountRigOptions(new PostgresAccountStore(Database), new FakeHasher(), new AccountLimits(), new FakeTime { Now = DateTimeOffset.UtcNow })
        {
            Characters = new PostgresCharacterStore(Database), SaveOptions = new CharacterSaveOptions { SpacingMs = 20 },
            World = new LocalWorld(world, "World " + world[1..5], null, openForCharacters), Worlds = Worlds,
        },
        commands: AdminCommandTable.AllCommands(), moderation: new PostgresModerationStore(Database));

    private static async Task<(string Token, Guid Account)> AccountAsync(AdminRig rig)
    {
        var username = "s" + Tag();
        var token = (await rig.Game.Accounts!.RegisterAsync(username, ServiceRig.Password, "a", default)).Value!.Token;
        var account = (await rig.Store.FindAccountsAsync(new AccountQuery(username, null, null, 1), default)).Items.Single().Id;
        return (token, account);
    }

    private static async Task<(int Status, string? Error, JsonElement Body)> RunAsync(AdminRig rig, string action, Dictionary<string, object> fields)
    {
        var (status, body, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + action, new Dictionary<string, object>(fields) { ["reason"] = "T-821 " + action });
        return (status, body.TryGetProperty("error", out var e) ? e.GetString() : null, body);
    }

    private static string? ErrorOf(JsonElement body) => body.ValueKind == JsonValueKind.Object && body.TryGetProperty("error", out var e) ? e.GetString() : null;

    // ---- character fixes, kicks and lookups ----------------------------------------------------------------------------------------------------

    [DatabaseFact]
    public async Task Character_fixes_kicks_and_lookups_follow_the_world_the_character_or_game_is_on()
    {
        var (east, west) = (WorldId(), WorldId());
        await using var eastRig = await WorldAsync(east);
        await using var westRig = await WorldAsync(west);
        var (token, account) = await AccountAsync(eastRig);
        var onEast = (await eastRig.Game.Accounts!.CreateAsync(token, "E" + Tag(), default)).Value!.Id;
        var onWest = (await westRig.Game.Accounts!.CreateAsync(token, "W" + Tag(), default)).Value!.Id;
        var http = eastRig.Http;   // east's admin API
        http.Staff = ("oidc|gale", "Gale", StaffRoles.Gm);

        // A GM of east: east's characters only.
        http.Worlds = east;
        foreach (var (action, fields) in new (string, Dictionary<string, object>)[]
                 {
                     (AdminActions.GiveItem, new() { ["item_id"] = eastRig.Game.Content.Items.All.First().Id, ["quantity"] = 1 }), (AdminActions.ChangeCurrency, new() { ["amount"] = 5 }),
                     (AdminActions.RemoveItem, new() { ["entry_id"] = 1, ["quantity"] = 1 }), (AdminActions.Unstick, new()),
                 })
        {
            var mine = await RunAsync(eastRig, action, new Dictionary<string, object>(fields) { ["character_id"] = onEast });
            mine.Error.ShouldNotBe(AdminErrors.OutOfScope, $"{action} on east's character: {mine.Body}");
            var theirs = await RunAsync(eastRig, action, new Dictionary<string, object>(fields) { ["character_id"] = onWest });
            (theirs.Status, theirs.Error).ShouldBe((403, AdminErrors.OutOfScope), $"{action} on west's character");
            var missing = await RunAsync(eastRig, action, new Dictionary<string, object>(fields) { ["character_id"] = Guid.NewGuid().ToString() });
            missing.Error.ShouldBe(AdminErrors.UnknownTarget, "a character that is not there is the command's to say");
        }
        // Every world: west's character through east's API too (offline, in the database, as before T-821).
        http.Worlds = AdminHeaders.EveryWorld;
        (await RunAsync(eastRig, AdminActions.Unstick, new() { ["character_id"] = onWest })).Error.ShouldNotBe(AdminErrors.OutOfScope);

        // A kick reaches a game on the world answering only.
        var playing = await westRig.Game.PlayAsync(token, onWest);
        await playing.WaitForAsync<WelcomeMessage>();
        http.Worlds = east;
        (await RunAsync(eastRig, AdminActions.Kick, new() { ["account_id"] = account.ToString() })).Error.ShouldBe(AdminErrors.OutOfScope, "its game is on west");
        playing.Closed.ShouldBeFalse();
        westRig.Http.Staff = http.Staff;
        westRig.Http.Worlds = west;
        (await RunAsync(westRig, AdminActions.Kick, new() { ["account_id"] = account.ToString() })).Status.ShouldBe(200, "west's GM, on west");
        (await playing.WaitForByeAsync()).ShouldBe(ByeReasons.Kicked);

        // Lookups: a GM of east sees the account (shared) and east's characters only.
        http.Worlds = east;
        var list = (await http.GetAsync($"{AdminPaths.Characters}?account={account}")).Body.GetProperty("items").EnumerateArray().ToList();
        list.Select(c => (c.GetProperty("id").GetString(), c.GetProperty("world").GetString())).ShouldBe([(onEast, east)]);
        var detail = (await http.GetAsync($"{AdminPaths.Accounts}/{account}")).Body;
        detail.GetProperty("characters").EnumerateArray().Select(c => c.GetProperty("id").GetString()).ShouldBe([onEast]);
        detail.GetProperty("account").GetProperty("characters").GetInt32().ShouldBe(1, "counted on its worlds only");
        (await http.GetAsync($"{AdminPaths.Accounts}?id={account}")).Body.GetProperty("items")[0].GetProperty("characters").GetInt32().ShouldBe(1);
        foreach (var path in new[] { $"{AdminPaths.Characters}/{onWest}", $"{AdminPaths.Characters}/{onWest}{AdminPaths.StaffChangesSuffix}" })
        {
            var (status, body, _) = await http.GetAsync(path);
            (status, ErrorOf(body)).ShouldBe((404, AdminErrors.UnknownTarget), path);
        }
        (await http.GetAsync($"{AdminPaths.Characters}/{onEast}")).Body.GetProperty("character").GetProperty("world").GetString().ShouldBe(east);

        // Every world sees both, each with its world.
        http.Worlds = null;
        list = (await http.GetAsync($"{AdminPaths.Characters}?account={account}")).Body.GetProperty("items").EnumerateArray().ToList();
        list.Select(c => c.GetProperty("world").GetString()).Order().ShouldBe(new[] { east, west }.Order());
        (await http.GetAsync($"{AdminPaths.Accounts}/{account}")).Body.GetProperty("account").GetProperty("characters").GetInt32().ShouldBe(2);
        (await http.GetAsync($"{AdminPaths.Characters}/{onWest}")).Status.ShouldBe(200);

        // A GM of west reads nothing on east's API.
        http.Worlds = west;
        ErrorOf((await http.GetAsync($"{AdminPaths.Characters}?account={account}")).Body).ShouldBe(AdminErrors.OutOfScope);
    }

    // ---- the live settings reach the world's row and the players' list -------------------------------------------------------------------------

    [DatabaseFact]
    public async Task The_live_settings_show_in_the_players_list_at_the_next_heartbeat_and_a_restart_takes_the_start_options()
    {
        var (east, west) = (WorldId(), WorldId());
        await using var eastRig = await WorldAsync(east);
        await using var westRig = await WorldAsync(west);
        var startLimit = eastRig.Game.Gateway.PlayerLimit;
        var beacon = new WorldBeacon(Worlds, eastRig.Game.Accounts!.World, 60_000, 15_000, _log);
        (await beacon.ClaimAsync(startLimit, openForLogins: true, default)).ShouldBeTrue();
        beacon.Start(eastRig.Game.Gateway, null);
        var (token, _) = await AccountAsync(westRig);
        var onEast = (await eastRig.Game.Accounts.CreateAsync(token, "E" + Tag(), default)).Value!.Id;
        var player = await eastRig.Game.PlayAsync(token, onEast);
        await player.WaitForAsync<WelcomeMessage>();
        eastRig.Http.Staff = ("oidc|ash", "Ash", StaffRoles.Admin);
        eastRig.Http.Worlds = east;

        async Task<WorldRecord> ListedAsync()
        {
            await beacon.BeatOnceAsync(default);   // the heartbeat (every --world-heartbeat-ms; called here at once)
            return (await westRig.Game.Accounts!.ListWorldsAsync(token, default)).Value!.Worlds.Single(w => w.Id == east);   // GET /account/worlds, asked of the other world
        }
        async Task RunOkAsync(string action, Dictionary<string, object>? fields = null)
        {
            var (status, error, body) = await RunAsync(eastRig, action, fields ?? new());
            (status, error).ShouldBe((200, null), $"{action}: {body}");
        }

        (await ListedAsync()).Status.ShouldBe(WorldStatuses.Normal);

        // The player limit: zero, and nobody is kicked; the list says full; a new login waits.
        await RunOkAsync(AdminActions.SetPlayerLimit, new() { ["limit"] = 0 });
        (await ListedAsync()).Status.ShouldBe(WorldStatuses.Full);
        player.Closed.ShouldBeFalse("lowering the limit ends no game");
        var other = await AccountAsync(eastRig);
        var waiting = await eastRig.Game.PlayAsync(other.Token, (await eastRig.Game.Accounts.CreateAsync(other.Token, "O" + Tag(), default)).Value!.Id);
        (await waiting.WaitForByeAsync()).ShouldBe(ByeReasons.ServerFull);
        await RunOkAsync(AdminActions.SetPlayerLimit, new() { ["limit"] = 50 });
        (await ListedAsync()).Status.ShouldBe(WorldStatuses.Normal);

        // Logins: closed, then open.
        await RunOkAsync(AdminActions.CloseLogins);
        (await ListedAsync()).Status.ShouldBe(WorldStatuses.Closed);
        player.Closed.ShouldBeFalse("closing logins sends nobody away");
        await RunOkAsync(AdminActions.OpenLogins);
        (await ListedAsync()).Status.ShouldBe(WorldStatuses.Normal);

        // New characters: closed, then open; a creation from the other world reads the row.
        await RunOkAsync(AdminActions.CloseNewCharacters);
        (await ListedAsync()).NewCharacters.ShouldBeFalse();
        (await westRig.Game.Accounts!.CreateAsync(token, "N" + Tag(), null, east, default)).Error.ShouldBe(Game.Shared.Vocabulary.AccountErrors.WorldClosed);
        await RunOkAsync(AdminActions.OpenNewCharacters);
        (await ListedAsync()).NewCharacters.ShouldBeTrue();

        // Staff's view of the list: the admin API's worlds, scoped.
        await RunOkAsync(AdminActions.SetPlayerLimit, new() { ["limit"] = 7 });
        await RunOkAsync(AdminActions.CloseNewCharacters);
        await beacon.BeatOnceAsync(default);
        westRig.Http.Staff = eastRig.Http.Staff;
        westRig.Http.Worlds = $"{east},{west}";
        var rows = (await westRig.Http.GetAsync(AdminPaths.Worlds)).Body;
        rows.GetProperty("current").GetString().ShouldBe(west);
        var row = rows.GetProperty("worlds").EnumerateArray().Single(w => w.GetProperty("id").GetString() == east);
        (row.GetProperty("player_limit").GetInt32(), row.GetProperty("players").GetInt32(), row.GetProperty("open_for_characters").GetBoolean(), row.GetProperty("status").GetString())
            .ShouldBe((7, 1, false, WorldStatuses.Normal));
        westRig.Http.Worlds = west;
        (await westRig.Http.GetAsync(AdminPaths.Worlds)).Body.GetProperty("worlds").EnumerateArray().Select(w => w.GetProperty("id").GetString())
            .ShouldNotContain(east, "a GM of west does not see east in the list");

        // A restart: the start options win (--net-max-sessions, --world-new-characters, logins open), not the database's last value.
        await RunOkAsync(AdminActions.CloseLogins);
        await beacon.BeatOnceAsync(default);
        await beacon.StopAsync();
        var restarted = new WorldBeacon(Worlds, new LocalWorld(east, "World " + east[1..5]), 60_000, 15_000, _log);
        await using (restarted)
        {
            (await restarted.ClaimAsync(startLimit, openForLogins: true, default)).ShouldBeTrue();
            await using var db = Database.Open();
            var stored = await db.Worlds.AsNoTracking().SingleAsync(w => w.Id == east);
            (stored.PlayerLimit, stored.OpenForLogins, stored.OpenForCharacters).ShouldBe((startLimit, true, true));
        }
    }

    // ---- a lost row (T-824) --------------------------------------------------------------------------------------------------------------------

    [DatabaseFact]
    public async Task A_row_taken_by_a_second_process_closes_this_ones_logins_once_and_the_games_go_on()
    {
        var east = WorldId();
        await using var rig = await WorldAsync(east);
        await using var beacon = new WorldBeacon(Worlds, rig.Game.Accounts!.World, 60_000, 15_000, _log);
        var raised = 0;
        beacon.RowLost += () => raised++;
        beacon.RowLost += rig.Road.Logins.LoseRow;   // as Program wires it
        (await beacon.ClaimAsync(rig.Game.Gateway.PlayerLimit, openForLogins: true, default)).ShouldBeTrue();
        beacon.Start(rig.Game.Gateway, rig.Game.Gateway.Presence);
        var (token, _) = await AccountAsync(rig);
        var player = await rig.Game.PlayAsync(token, (await rig.Game.Accounts.CreateAsync(token, "E" + Tag(), default)).Value!.Id);
        await player.WaitForAsync<WelcomeMessage>();
        var other = await AccountAsync(rig);
        var theirs = (await rig.Game.Accounts.CreateAsync(other.Token, "O" + Tag(), default)).Value!.Id;
        await beacon.BeatOnceAsync(default);
        raised.ShouldBe(0, "the row is this one's");

        // This process is silent too long, and a second one takes the row.
        await using (var db = Database.Open())
            await db.Database.ExecuteSqlAsync($"UPDATE worlds SET seen_at = now() - interval '16 seconds' WHERE id = {east}");
        var second = Guid.NewGuid();
        (await Worlds.StartAsync(new WorldBeat(east, "Successor", null, 0, 10, true, true), second, 15_000, default)).ShouldBe(WorldStartOutcome.Started);
        await beacon.BeatOnceAsync(default);
        await beacon.BeatOnceAsync(default);
        raised.ShouldBe(1, "raised once");
        _log.Lines.Count(l => l.Contains("was taken by another process")).ShouldBe(1);

        // No new login, as with closed logins; the game running plays on.
        (await (await rig.Game.PlayAsync(other.Token, theirs)).WaitForByeAsync()).ShouldBe(ByeReasons.Maintenance);
        await player.SendAsync(new PingMessage(824));
        (await player.WaitForAsync<PongMessage>()).Seq.ShouldBe(824);
        player.Closed.ShouldBeFalse();

        rig.Http.Staff = ("oidc|ash", "Ash", StaffRoles.Admin);
        rig.Http.Worlds = east;
        var status = (await rig.Http.GetAsync(AdminPaths.Status)).Body.GetProperty("world");
        (status.GetProperty("row_lost").GetBoolean(), status.GetProperty("open_for_logins").GetBoolean()).ShouldBe((true, false));
        var open = await RunAsync(rig, AdminActions.OpenLogins, new());
        (open.Status, open.Error).ShouldBe((409, AdminErrors.RowLost));
        rig.Game.Gateway.InMaintenance.ShouldBeTrue();

        // Its clean stop leaves the successor's row alone.
        await beacon.StopAsync();
        await using var after = Database.Open();
        var stored = await after.Worlds.AsNoTracking().SingleAsync(w => w.Id == east);
        (stored.Instance, stored.Name, stored.OpenForLogins, stored.StoppedAt).ShouldBe((second, "Successor", true, (DateTime?)null));
    }

    // ---- the audit log -------------------------------------------------------------------------------------------------------------------------

    [DatabaseFact]
    public async Task Audit_rows_have_their_world_the_search_filters_by_it_and_the_triggers_still_refuse_changes()
    {
        var (east, west) = (WorldId(), WorldId());
        await using var eastRig = await WorldAsync(east);
        await using var westRig = await WorldAsync(west);
        foreach (var rig in new[] { eastRig, westRig })
        {
            rig.Http.Staff = ("oidc|gale", "Gale", StaffRoles.Gm);
            (await RunAsync(rig, AdminActions.Announce, new() { ["text"] = "Hello" })).Status.ShouldBe(200);
        }
        var store = new PostgresAdminStore(Database);
        var eastRows = (await store.SearchAuditAsync(new AuditQuery(null, "oidc|gale", AdminActions.Announce, null, null, null, 50, [east]), default)).Items;
        eastRows.ShouldHaveSingleItem().World.ShouldBe(east);
        var both = (await store.SearchAuditAsync(new AuditQuery(null, "oidc|gale", AdminActions.Announce, null, null, null, 200, [east, west]), default)).Items;
        both.Select(r => r.World).Order().ShouldBe(new[] { east, west }.Order());

        // Through the API: by world, and a GM of east sees east's rows only.
        eastRig.Http.Worlds = east;
        var seen = (await eastRig.Http.GetAsync($"{AdminPaths.Audit}?staff=oidc%7Cgale&action=announce&limit=100")).Body.GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("world").GetString()).Distinct().ToList();
        seen.ShouldBe([east]);
        eastRig.Http.Worlds = null;
        (await eastRig.Http.GetAsync($"{AdminPaths.Audit}?world={west}&action=announce")).Body.GetProperty("items").EnumerateArray()
            .ShouldAllBe(i => i.GetProperty("world").GetString() == west);

        // Append-only, the new column too.
        var id = eastRows[0].Id;
        await using var db = Database.Open();
        foreach (var sql in new[] { $"UPDATE admin_audit SET world_id = 'elsewhere' WHERE id = {id}", $"DELETE FROM admin_audit WHERE id = {id}", "TRUNCATE admin_audit" })
        {
            var e = await Should.ThrowAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql), sql);
            (e.SqlState, e.MessageText.Contains("append-only")).ShouldBe((PostgresErrorCodes.InsufficientPrivilege, true), sql);
        }
        (await db.Audit.AsNoTracking().SingleAsync(a => a.Id == id)).WorldId.ShouldBe(east);
    }
}
