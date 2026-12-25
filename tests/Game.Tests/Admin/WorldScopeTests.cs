using System.Text.Json;
using Game.Server.Accounts;
using Game.Server.Admin;
using Game.Server.Worlds;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.Accounts;
using Game.Tests.Network;

namespace Game.Tests.Admin;

/// <summary>
/// T-821 (ADR-004 point 9) without a database: the world scope's header, the role table's scopes, every command under an every-world scope, its own world's and another world's, account-wide
/// commands and reads refused for a world scope, the live settings, and the audit row's world. The character and lookup filters need characters on two worlds: <c>WorldScopeDatabaseTests</c>.
/// </summary>
public class WorldScopeTests
{
    private const string East = "east";
    private const string West = "west";

    /// <summary>A rig that is world <c>east</c>, with every command, and one account playing here.</summary>
    private static async Task<(AdminRig Rig, Guid Account, string Character, TestClient Player)> EastAsync()
    {
        var time = new FakeTime { Now = DateTimeOffset.UtcNow };
        var rig = await AdminRig.StartAsync(accounts: new AccountRigOptions(new MemoryAccountStore(), new FakeHasher(), new AccountLimits(), time)
        {
            World = new LocalWorld(East, "Eastmarch"),
        }, commands: AdminCommandTable.AllCommands());
        var session = (await rig.Game.Accounts!.RegisterAsync("ada", ServiceRig.Password, "a", default)).Value!.Token;
        var character = (await rig.Game.Accounts.CreateAsync(session, "Lyra", default)).Value!.Id;
        var player = await rig.Game.PlayAsync(session, character);
        await player.WaitForAsync<WelcomeMessage>();
        rig.Http.Staff = ("oidc|ash", "Ash", StaffRoles.Admin);
        return (rig, rig.Accounts!.AccountList.Single(a => a.Username == "ada").Id, character, player);
    }

    private static Dictionary<string, object> Body(string action, Guid account, string character) => action switch
    {
        AdminActions.Kick or AdminActions.Ban or AdminActions.Unban or AdminActions.Unmute => new() { ["account_id"] = account.ToString() },
        AdminActions.Mute => new() { ["account_id"] = account.ToString(), ["minutes"] = 5 },
        AdminActions.OpenRequest => new() { ["account_id"] = account.ToString(), ["kind"] = SupportRequestKinds.Export },
        AdminActions.CompleteRequest or AdminActions.CancelRequest => new() { ["request_id"] = 1 },
        AdminActions.CloseReport => new() { ["report_id"] = 1 },
        AdminActions.GiveItem => new() { ["character_id"] = character, ["item_id"] = "item.knife", ["quantity"] = 1 },
        AdminActions.RemoveItem => new() { ["character_id"] = character, ["entry_id"] = 1, ["quantity"] = 1 },
        AdminActions.ChangeCurrency => new() { ["character_id"] = character, ["amount"] = 5 },
        AdminActions.Unstick => new() { ["character_id"] = character },
        AdminActions.Announce => new() { ["text"] = "Hello east" },
        AdminActions.StartMaintenance => new() { ["warning_seconds"] = 600 },
        AdminActions.SetPlayerLimit => new() { ["limit"] = 40 },
        _ => new(),
    };

    // ---- the header ----------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(null, true, new string[0])]
    [InlineData("*", true, new string[0])]
    [InlineData(" * ", true, new string[0])]
    [InlineData("east", false, new[] { "east" })]
    [InlineData("east, west-2", false, new[] { "east", "west-2" })]
    public void A_scope_is_every_world_or_a_list_of_world_ids(string? header, bool every, string[] worlds)
    {
        var scope = StaffScope.Parse(header).ShouldNotBeNull();
        scope.EveryWorld.ShouldBe(every);
        scope.Worlds.Order().ShouldBe(worlds.Order());
        scope.Includes("east").ShouldBe(every || worlds.Contains("east"));
        scope.Includes("north").ShouldBe(every);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("East")]
    [InlineData("east,east")]
    [InlineData("east,,west")]
    [InlineData("east,*")]
    [InlineData("-east")]
    [InlineData("a-very-long-world-id-of-25c")]
    [InlineData("east;west")]
    public void A_malformed_scope_is_refused(string header) => StaffScope.Parse(header).ShouldBeNull(header);

    [Fact]
    public void A_scope_holds_at_most_32_worlds()
    {
        StaffScope.Parse(string.Join(',', Enumerable.Range(0, AdminHeaders.MaxScopeWorlds).Select(i => "w" + i))).ShouldNotBeNull();
        StaffScope.Parse(string.Join(',', Enumerable.Range(0, AdminHeaders.MaxScopeWorlds + 1).Select(i => "w" + i))).ShouldBeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("East")]
    [InlineData("east,east")]
    [InlineData("*,east")]
    public async Task A_bad_scope_header_is_invalid_staff(string header)
    {
        var (rig, _, _, _) = await EastAsync();
        await using var _rig = rig;
        rig.Http.Worlds = header;
        var (status, body, _) = await rig.Http.GetAsync(AdminPaths.Status);
        (status, body.GetProperty("error").GetString()).ShouldBe((400, AdminErrors.InvalidStaff));
        (status, body, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + AdminActions.Announce, new { text = "hi", reason = "why" });
        (status, body.GetProperty("error").GetString()).ShouldBe((400, AdminErrors.InvalidStaff));
        rig.Memory!.Audit.ShouldBeEmpty();
    }

    // ---- the role table ------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_role_table_says_the_scope_of_every_command_in_one_place()
    {
        AdminCommandTable.Rules.Keys.Order().ShouldBe(AdminActions.All.Ordered.Order());
        AdminCommandTable.AllCommands().Select(c => c.Action).Order().ShouldBe(AdminActions.All.Ordered.Order());
        AdminCommandTable.Rules.Where(r => r.Value.Scope == AdminScopes.EveryWorld).Select(r => r.Key).Order().ShouldBe(new[]
        {
            AdminActions.Ban, AdminActions.Unban, AdminActions.Mute, AdminActions.Unmute, AdminActions.OpenRequest, AdminActions.CompleteRequest, AdminActions.CancelRequest,
            AdminActions.CloseReport, AdminActions.PremiumGrant, AdminActions.PremiumRevoke,   // T-1053
        }.Order(), "account-wide: they follow the person into every world");
        AdminCommandTable.Rules.Where(r => r.Value.Target == AdminScopeTarget.Character).Select(r => r.Key).Order()
            .ShouldBe(new[] { AdminActions.GiveItem, AdminActions.RemoveItem, AdminActions.ChangeCurrency, AdminActions.Unstick, AdminActions.CloseStall, AdminActions.MoveCharacterChannel }.Order());
        AdminCommandTable.Rules[AdminActions.Kick].Target.ShouldBe(AdminScopeTarget.Player);
        foreach (var live in new[] { AdminActions.SetPlayerLimit, AdminActions.OpenLogins, AdminActions.CloseLogins, AdminActions.OpenNewCharacters, AdminActions.CloseNewCharacters })
            AdminCommandTable.Rules[live].ShouldBe(new AdminCommandRule(StaffRoles.Admin, AdminScopeTarget.World), live);
        AdminCommandTable.LowestRole.ShouldBe(AdminCommandTable.Rules.ToDictionary(r => r.Key, r => r.Value.LowestRole), ignoreOrder: true);
        AdminCommandTable.RuleOf("test_unknown", StaffRoles.Support).Scope.ShouldBe(AdminScopes.EveryWorld, "a command the table does not know needs every world");
    }

    [Fact]
    public async Task The_command_list_says_which_commands_are_account_wide()
    {
        var (rig, _, _, _) = await EastAsync();
        await using var _rig = rig;
        var (status, body, _) = await rig.Http.GetAsync(AdminPaths.Commands);
        status.ShouldBe(200);
        body.GetProperty("world").GetString().ShouldBe(East);
        var scopes = body.GetProperty("commands").EnumerateArray().ToDictionary(c => c.GetProperty("action").GetString()!, c => c.GetProperty("scope").GetString());
        scopes[AdminActions.Ban].ShouldBe(AdminScopes.EveryWorld);
        scopes[AdminActions.Kick].ShouldBe(AdminScopes.World);
        scopes[AdminActions.SetPlayerLimit].ShouldBe(AdminScopes.World);
        scopes.Count.ShouldBe(AdminActions.All.Count);
    }

    // ---- every command under each scope --------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("*")]
    [InlineData(East)]
    [InlineData("north," + East)]
    [InlineData(West)]
    public async Task Every_command_under_every_world_its_own_world_and_another_world(string scope)
    {
        var (rig, account, character, _) = await EastAsync();
        await using var _rig = rig;
        rig.Http.Worlds = scope;
        var parsed = StaffScope.Parse(scope)!;
        // Kick first, while the account plays here; then the rest in the table's order.
        foreach (var action in AdminActions.All.Ordered.OrderBy(a => a == AdminActions.Kick ? 0 : 1))
        {
            var (status, body, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + action, new Dictionary<string, object>(Body(action, account, character)) { ["reason"] = "T-821 " + action });
            var error = body.TryGetProperty("error", out var e) ? e.GetString() : null;
            var accountWide = AdminCommandTable.Rules[action].Target == AdminScopeTarget.EveryWorld;
            var refused = !parsed.Includes(East) || (!parsed.EveryWorld && accountWide);
            if (refused) (status, error).ShouldBe((403, AdminErrors.OutOfScope), $"{action} under '{scope}'");
            else error.ShouldNotBe(AdminErrors.OutOfScope, $"{action} under '{scope}': {body}");
        }
        var rows = rig.Memory!.Audit;
        if (!parsed.Includes(East)) rows.ShouldBeEmpty("another world's scope reaches nothing here");
        else
        {
            rows.ShouldAllBe(r => r.World == East);
            rows.Select(r => r.Action).ShouldContain(AdminActions.SetPlayerLimit);
            rows.Select(r => r.Action).ShouldContain(AdminActions.Kick);
        }
    }

    [Fact]
    public async Task A_world_scope_kicks_only_a_game_on_its_world()
    {
        var (rig, account, _, player) = await EastAsync();
        await using var _rig = rig;
        rig.Http.Worlds = East;
        var idle = (await rig.Game.Accounts!.RegisterAsync("bea", ServiceRig.Password, "a", default)).Value!;
        var bea = rig.Accounts!.AccountList.Single(a => a.Username == "bea").Id;
        var (status, body, _) = await rig.Http.KickAsync(bea);
        (status, body.GetProperty("error").GetString()).ShouldBe((403, AdminErrors.OutOfScope), "not playing here: a kick would end its sessions on every world");
        (await rig.Game.Accounts.ListAsync(idle.Token, null, default)).Value.ShouldNotBeNull("its session lives");
        (status, body, _) = await rig.Http.KickAsync(account);
        (status, body.GetProperty("outcome").GetString()).ShouldBe((200, AdminOutcomes.Accepted));
        (await player.WaitForByeAsync()).ShouldBe(ByeReasons.Kicked);
        rig.Http.Worlds = null;   // every world (the header left out, as before T-821)
        (status, _, _) = await rig.Http.KickAsync(bea);
        status.ShouldBe(200);
    }

    // ---- reads ---------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Another_worlds_scope_reads_nothing_and_account_wide_reads_need_every_world()
    {
        var (rig, account, _, _) = await EastAsync();
        await using var _rig = rig;
        var reads = new[] { AdminPaths.Status, AdminPaths.Commands, AdminPaths.Worlds, AdminPaths.Accounts, AdminPaths.Characters, AdminPaths.Audit, $"{AdminPaths.Accounts}/{account}" };
        var accountWide = new[] { AdminPaths.Requests, AdminPaths.ChatReports, $"{AdminPaths.Accounts}/{account}{AdminPaths.ModerationSuffix}" };
        rig.Http.Worlds = West;
        foreach (var path in reads.Concat(accountWide))
        {
            var (status, body, _) = await rig.Http.GetAsync(path);
            (status, body.GetProperty("error").GetString()).ShouldBe((403, AdminErrors.OutOfScope), path);
        }
        rig.Http.Worlds = $"{West},{East}";
        foreach (var path in reads) (await rig.Http.GetAsync(path)).Status.ShouldBe(200, path);
        foreach (var path in accountWide)
        {
            var (status, body, _) = await rig.Http.GetAsync(path);
            (status, body.GetProperty("error").GetString()).ShouldBe((403, AdminErrors.OutOfScope), path);
        }
        rig.Http.Worlds = AdminHeaders.EveryWorld;
        foreach (var path in accountWide)
        {
            var (_, body, _) = await rig.Http.GetAsync(path);
            body.GetProperty("error").GetString().ShouldNotBe(AdminErrors.OutOfScope, path);   // this rig has no moderation store: unavailable
        }
    }

    [Fact]
    public async Task The_audit_search_filters_by_world_and_a_world_scope_sees_its_own()
    {
        var (rig, _, _, _) = await EastAsync();
        await using var _rig = rig;
        var store = rig.Memory!;
        var robin = new StaffIdentity("oidc|robin", "Robin", StaffRoles.Gm);
        await store.AppendAuditAsync(new AuditDraft(robin, "r1", AdminActions.Announce, AdminTargetKinds.Server, "server", "{}", "{}", "east row", DateTime.UtcNow, East), default);
        await store.AppendAuditAsync(new AuditDraft(robin, "r2", AdminActions.Announce, AdminTargetKinds.Server, "server", "{}", "{}", "west row", DateTime.UtcNow, West), default);
        async Task<string[]> ReasonsAsync(string query)
        {
            var (status, body, _) = await rig.Http.GetAsync(AdminPaths.Audit + query);
            status.ShouldBe(200, query);
            return body.GetProperty("items").EnumerateArray().Select(i => $"{i.GetProperty("world").GetString()}:{i.GetProperty("reason").GetString()}").ToArray();
        }
        (await ReasonsAsync("")).ShouldBe(["west:west row", "east:east row"]);
        (await ReasonsAsync("?world=west")).ShouldBe(["west:west row"]);
        (await rig.Http.GetAsync(AdminPaths.Audit + "?world=West")).Status.ShouldBe(400);
        rig.Http.Worlds = East;
        (await ReasonsAsync("")).ShouldBe(["east:east row"]);
        var (refused, body, _) = await rig.Http.GetAsync(AdminPaths.Audit + "?world=west");
        (refused, body.GetProperty("error").GetString()).ShouldBe((403, AdminErrors.OutOfScope));
    }

    // ---- the live settings ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_player_limit_changes_live_and_lowering_it_kicks_nobody()
    {
        var (rig, _, _, player) = await EastAsync();
        await using var _rig = rig;
        rig.Http.Worlds = East;
        var (status, body, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + AdminActions.SetPlayerLimit, new { limit = 1, reason = "a quiet night" });
        (status, body.GetProperty("outcome").GetString()).ShouldBe((200, AdminOutcomes.Done));
        (body.GetProperty("result").GetProperty("target_kind").GetString(), body.GetProperty("result").GetProperty("target_id").GetString()).ShouldBe((AdminTargetKinds.World, East));
        rig.Game.Gateway.PlayerLimit.ShouldBe(1);
        var row = rig.Memory!.Audit.Single();
        (row.World, row.TargetKind, row.TargetId).ShouldBe((East, AdminTargetKinds.World, East));
        JsonDocument.Parse(row.Before).RootElement.GetProperty("players").GetInt32().ShouldBe(1);
        JsonDocument.Parse(row.After).RootElement.GetProperty("player_limit").GetInt32().ShouldBe(1);

        // Nobody is sent away; a new login waits (server_full) until fewer play.
        var bea = (await rig.Game.Accounts!.RegisterAsync("bea", ServiceRig.Password, "a", default)).Value!.Token;
        var beaCharacter = (await rig.Game.Accounts.CreateAsync(bea, "Bree", default)).Value!.Id;
        var waiting = await rig.Game.PlayAsync(bea, beaCharacter);
        (await waiting.WaitForByeAsync()).ShouldBe(ByeReasons.ServerFull);
        player.Closed.ShouldBeFalse("lowering the limit ends no game");
        rig.Game.Gateway.CharacterCount.ShouldBe(1);

        (await rig.Http.PostAsync(AdminPaths.Commands + "/" + AdminActions.SetPlayerLimit, new { limit = 5, reason = "open up" })).Status.ShouldBe(200);
        var joined = await rig.Game.PlayAsync(bea, beaCharacter);
        await joined.WaitForAsync<WelcomeMessage>();

        foreach (var bad in new object[] { new { limit = -1, reason = "x" }, new { limit = AdminCommandFields.MaxPlayerLimit + 1, reason = "x" }, new { reason = "x" } })
            (await rig.Http.PostAsync(AdminPaths.Commands + "/" + AdminActions.SetPlayerLimit, bad)).Body.GetProperty("error").GetString().ShouldBe(AdminErrors.InvalidRequest);
        rig.Game.Gateway.PlayerLimit.ShouldBe(5);
        var status2 = (await rig.Http.GetAsync(AdminPaths.Status)).Body.GetProperty("world");
        (status2.GetProperty("id").GetString(), status2.GetProperty("player_limit").GetInt32(), status2.GetProperty("players").GetInt32()).ShouldBe((East, 5, 2));
    }

    [Fact]
    public async Task Closing_logins_keeps_those_playing_and_maintenance_is_apart()
    {
        var (rig, _, _, player) = await EastAsync();
        await using var _rig = rig;
        rig.Http.Worlds = East;
        async Task<JsonElement> RunAsync(string action, object? fields = null)
        {
            var body = new Dictionary<string, object> { ["reason"] = "T-821 " + action };
            if (fields is Dictionary<string, object> more) foreach (var (k, v) in more) body[k] = v;
            var (status, answer, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + action, body);
            status.ShouldBe(200, answer.ToString());
            return answer;
        }
        (await RunAsync(AdminActions.CloseLogins)).GetProperty("result").GetProperty("changed").GetBoolean().ShouldBeTrue();
        rig.Game.Gateway.InMaintenance.ShouldBeTrue("the gateway's one switch refuses new logins");
        var bea = (await rig.Game.Accounts!.RegisterAsync("bea", ServiceRig.Password, "a", default)).Value!.Token;
        var beaCharacter = (await rig.Game.Accounts.CreateAsync(bea, "Bree", default)).Value!.Id;
        (await (await rig.Game.PlayAsync(bea, beaCharacter)).WaitForByeAsync()).ShouldBe(ByeReasons.Maintenance);
        player.Closed.ShouldBeFalse("nobody playing is sent away or warned");
        (await RunAsync(AdminActions.CloseLogins)).GetProperty("result").GetProperty("changed").GetBoolean().ShouldBeFalse("closed already: done, audited, unchanged");

        // Maintenance on and off leaves a world staff closed closed; opening logins leaves maintenance on.
        await RunAsync(AdminActions.StartMaintenance, new Dictionary<string, object> { ["warning_seconds"] = 600 });
        await RunAsync(AdminActions.EndMaintenance);
        rig.Game.Gateway.InMaintenance.ShouldBeTrue("staff closed it, and ending maintenance does not open it");
        await RunAsync(AdminActions.StartMaintenance, new Dictionary<string, object> { ["warning_seconds"] = 600 });
        await RunAsync(AdminActions.OpenLogins);
        rig.Game.Gateway.InMaintenance.ShouldBeTrue("maintenance is still on");
        await RunAsync(AdminActions.EndMaintenance);
        rig.Game.Gateway.InMaintenance.ShouldBeFalse();
        await (await rig.Game.PlayAsync(bea, beaCharacter)).WaitForAsync<WelcomeMessage>();

        // New characters.
        await RunAsync(AdminActions.CloseNewCharacters);
        rig.Game.Accounts.World.OpenForCharacters.ShouldBeFalse();
        (await rig.Game.Accounts.CreateAsync(bea, "Cael", default)).Error.ShouldBe(AccountErrors.WorldClosed);
        await RunAsync(AdminActions.OpenNewCharacters);
        (await rig.Game.Accounts.CreateAsync(bea, "Cael", default)).Value.ShouldNotBeNull();

        var status = (await rig.Http.GetAsync(AdminPaths.Status)).Body.GetProperty("world");
        (status.GetProperty("open_for_logins").GetBoolean(), status.GetProperty("logins_closed").GetBoolean(), status.GetProperty("open_for_characters").GetBoolean())
            .ShouldBe((true, false, true));
        rig.Memory!.Audit.Where(r => r.TargetKind == AdminTargetKinds.World).Select(r => r.Action).ShouldBe(
            [AdminActions.CloseLogins, AdminActions.CloseLogins, AdminActions.OpenLogins, AdminActions.CloseNewCharacters, AdminActions.OpenNewCharacters]);
    }

    [Fact]
    public async Task After_the_worlds_row_is_lost_logins_stay_closed_and_open_logins_is_refused()
    {
        var (rig, _, _, player) = await EastAsync();
        await using var _rig = rig;
        rig.Http.Worlds = East;
        async Task<(int Status, string? Error)> RunAsync(string action, int? warning = null)
        {
            var body = new Dictionary<string, object> { ["reason"] = "T-824 " + action };
            if (warning is { } seconds) body["warning_seconds"] = seconds;
            var (status, answer, _) = await rig.Http.PostAsync(AdminPaths.Commands + "/" + action, body);
            return (status, answer.TryGetProperty("error", out var e) ? e.GetString() : null);
        }
        async Task<(bool RowLost, bool OpenForLogins, bool LoginsClosed)> StatusAsync()
        {
            var world = (await rig.Http.GetAsync(AdminPaths.Status)).Body.GetProperty("world");
            return (world.GetProperty("row_lost").GetBoolean(), world.GetProperty("open_for_logins").GetBoolean(), world.GetProperty("logins_closed").GetBoolean());
        }

        (await StatusAsync()).ShouldBe((false, true, false));
        rig.Road.Logins.LoseRow();
        (await StatusAsync()).ShouldBe((true, false, false), "not closed by staff: its own reason");
        player.Closed.ShouldBeFalse();

        (await RunAsync(AdminActions.OpenLogins)).ShouldBe((409, AdminErrors.RowLost));
        rig.Memory!.Audit.ShouldBeEmpty("a refused command writes no audit row");

        // Nothing else opens it either: staff's switch both ways, and maintenance on and off.
        (await RunAsync(AdminActions.CloseLogins)).ShouldBe((200, null));
        (await RunAsync(AdminActions.OpenLogins)).ShouldBe((409, AdminErrors.RowLost));
        rig.Road.Logins.SetClosedByStaff(false);
        (await RunAsync(AdminActions.StartMaintenance, 600)).ShouldBe((200, null));
        (await RunAsync(AdminActions.EndMaintenance)).ShouldBe((200, null));
        rig.Game.Gateway.InMaintenance.ShouldBeTrue();
        (await StatusAsync()).ShouldBe((true, false, false));
    }

    [Fact]
    public async Task Without_a_database_the_world_list_is_this_world_alone()
    {
        var (rig, _, _, _) = await EastAsync();
        await using var _rig = rig;
        rig.Http.Worlds = East;
        var (status, body, _) = await rig.Http.GetAsync(AdminPaths.Worlds);
        status.ShouldBe(200);
        body.GetProperty("current").GetString().ShouldBe(East);
        var world = body.GetProperty("worlds").EnumerateArray().Single();
        (world.GetProperty("id").GetString(), world.GetProperty("name").GetString(), world.GetProperty("status").GetString(), world.GetProperty("players").GetInt32())
            .ShouldBe((East, "Eastmarch", WorldStatuses.Normal, 1));
    }
}
