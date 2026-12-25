using System.Text.Json;
using Game.Server.Admin;
using Game.Server.Premium;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.Accounts;
using Game.Tests.Admin;
using Game.Tests.Network;

namespace Game.Tests.Premium;

/// <summary>
/// T-1053 (ADR-008 R14) over the admin API without a database: who may grant, revoke and read premium currency, the fields, the audit row and ledger row each change writes, a repeated
/// request, and the balance reaching the player's client when a game starts and after a staff change.
/// </summary>
public class PremiumAdminTests
{
    private static Dictionary<string, object> Body(Guid account, long amount, string reason = "goodwill after the outage") =>
        new() { ["reason"] = reason, [AdminCommandFields.AccountId] = account.ToString(), [AdminCommandFields.Amount] = amount };

    private sealed record Setup(AdminRig Rig, MemoryPremiumStore Store, PremiumWallet Wallet, Guid Account, string Session, string Character) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Rig.DisposeAsync();
    }

    private static async Task<Setup> StartAsync()
    {
        var store = new MemoryPremiumStore();
        var log = new Game.Tests.Server.ListLog();
        var wallet = new PremiumWallet(store, log, TimeProvider.System);
        var rig = await AdminRig.StartAsync(commands: AdminCommandTable.AllCommands(), premium: wallet);
        wallet.Bus.Subscribe<PremiumBalanceChanged>(e => rig.Game.Gateway.PostPremiumBalance(e.Account, e.Balance));   // as Program wires it
        rig.Game.Gateway.Premium = wallet;
        var session = (await rig.Game.Accounts!.RegisterAsync("ada", ServiceRig.Password, "a", default)).Value!.Token;
        var character = (await rig.Game.Accounts.CreateAsync(session, "Lyra", default)).Value!.Id;
        return new Setup(rig, store, wallet, rig.Accounts!.AccountList.Single(a => a.Username == "ada").Id, session, character);
    }

    [Fact]
    public void Giving_is_the_admins_and_taking_back_the_gms_on_every_world()
    {
        AdminCommandTable.LowestRole[AdminActions.PremiumGrant].ShouldBe(StaffRoles.Admin);
        AdminCommandTable.LowestRole[AdminActions.PremiumRevoke].ShouldBe(StaffRoles.Gm);
        AdminCommandTable.Rules[AdminActions.PremiumGrant].Target.ShouldBe(AdminScopeTarget.EveryWorld);
        AdminCommandTable.Rules[AdminActions.PremiumRevoke].Target.ShouldBe(AdminScopeTarget.EveryWorld);
        AdminCommandTable.IsAccountWideRead($"/accounts/{Guid.NewGuid()}{AdminPaths.PremiumSuffix}").ShouldBeTrue();
    }

    [Theory]
    [InlineData("premium_grant", "support")]
    [InlineData("premium_grant", "gm")]
    [InlineData("premium_revoke", "support")]
    public async Task A_role_below_the_command_changes_nothing(string action, string role)
    {
        await using var s = await StartAsync();
        s.Rig.Http.Staff = ("staff-1", "Robin Q", role);
        var (status, body, _) = await s.Rig.Http.PostAsync(AdminPaths.Commands + "/" + action, Body(s.Account, 10));
        (status, body.GetProperty("error").GetString()).ShouldBe((403, AdminErrors.Forbidden));
        s.Store.Ledger.ShouldBeEmpty();
        s.Store.Audits.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_world_scoped_staff_member_reaches_neither_the_commands_nor_the_read()
    {
        await using var s = await StartAsync();
        s.Rig.Http.Staff = ("staff-1", "Robin Q", "admin");
        s.Rig.Http.Worlds = WorldIds.Main;
        (await s.Rig.Http.PostAsync(AdminPaths.Commands + "/premium_grant", Body(s.Account, 10))).Body.GetProperty("error").GetString().ShouldBe(AdminErrors.OutOfScope);
        (await s.Rig.Http.GetAsync($"{AdminPaths.Accounts}/{s.Account}{AdminPaths.PremiumSuffix}")).Body.GetProperty("error").GetString().ShouldBe(AdminErrors.OutOfScope);
        s.Store.Ledger.ShouldBeEmpty();
    }

    public static TheoryData<string, string> BadBodies => new()
    {
        { "premium_grant", """{"reason":"r"}""" },
        { "premium_grant", """{"reason":"r","account_id":"not-a-guid","amount":5}""" },
        { "premium_grant", """{"reason":"r","account_id":"00000000-0000-0000-0000-000000000001","amount":0}""" },
        { "premium_grant", """{"reason":"r","account_id":"00000000-0000-0000-0000-000000000001","amount":-5}""" },
        { "premium_grant", """{"reason":"r","account_id":"00000000-0000-0000-0000-000000000001","amount":"5"}""" },
        { "premium_grant", """{"reason":"r","account_id":"00000000-0000-0000-0000-000000000001","amount":100000001}""" },
        { "premium_revoke", """{"reason":"r","account_id":"00000000-0000-0000-0000-000000000001"}""" },
    };

    [Theory]
    [MemberData(nameof(BadBodies))]
    public async Task A_field_out_of_range_is_refused(string action, string json)
    {
        await using var s = await StartAsync();
        s.Rig.Http.Staff = ("staff-1", "Robin Q", "admin");
        var (status, body, _) = await s.Rig.Http.SendAsync(HttpMethod.Post, AdminPaths.Commands + "/" + action, json);
        (status, body.GetProperty("error").GetString()).ShouldBe((400, AdminErrors.InvalidRequest));
        s.Store.Ledger.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_change_without_a_reason_or_for_no_account_is_refused()
    {
        await using var s = await StartAsync();
        s.Rig.Http.Staff = ("staff-1", "Robin Q", "admin");
        (await s.Rig.Http.PostAsync(AdminPaths.Commands + "/premium_grant", Body(s.Account, 10, reason: "  "))).Body.GetProperty("error").GetString().ShouldBe(AdminErrors.ReasonRequired);
        (await s.Rig.Http.PostAsync(AdminPaths.Commands + "/premium_grant", Body(Guid.NewGuid(), 10))).Body.GetProperty("error").GetString().ShouldBe(AdminErrors.UnknownTarget);
        s.Store.Ledger.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_grant_writes_its_ledger_row_and_audit_row_and_the_same_request_gives_once()
    {
        await using var s = await StartAsync();
        s.Rig.Http.Staff = ("staff-9", "Robin Q", "admin");
        var (status, body, _) = await s.Rig.Http.PostAsync(AdminPaths.Commands + "/premium_grant", Body(s.Account, 40), requestId: "req-grant-1");
        (status, body.GetProperty("outcome").GetString()).ShouldBe((200, AdminOutcomes.Done), body.ToString());
        var result = body.GetProperty("result");
        (result.GetProperty("balance").GetInt64(), result.GetProperty("repeated").GetBoolean()).ShouldBe((40L, false));
        var row = s.Store.Ledger.Single();
        (row.Kind, row.Reason, row.RefId, row.Earned, row.Paid, row.StaffId, row.World).ShouldBe(
            (PremiumLedgerKinds.Grant, PremiumReasons.StaffGrant, "req-grant-1", 40L, 0L, (string?)"staff-9", (string?)null));
        var audit = s.Store.Audits.Single();
        (audit.Action, audit.TargetKind, audit.TargetId, audit.Reason).ShouldBe((AdminActions.PremiumGrant, AdminTargetKinds.Account, s.Account.ToString(), "goodwill after the outage"));
        JsonDocument.Parse(audit.Before).RootElement.GetProperty("premium_balance").GetInt64().ShouldBe(0);
        JsonDocument.Parse(audit.After).RootElement.GetProperty("earned").GetInt64().ShouldBe(40);
        body.GetProperty("audit_id").GetInt64().ShouldBe(row.AuditId!.Value);

        var (_, again, _) = await s.Rig.Http.PostAsync(AdminPaths.Commands + "/premium_grant", Body(s.Account, 40), requestId: "req-grant-1");
        again.GetProperty("result").GetProperty("repeated").GetBoolean().ShouldBeTrue();
        again.GetProperty("result").GetProperty("first_audit_id").GetInt64().ShouldBe(row.AuditId!.Value);
        again.GetProperty("audit_id").ValueKind.ShouldBe(JsonValueKind.Null, "a repeat is no new action");
        s.Store.Ledger.Count.ShouldBe(1);
        (await s.Store.BalanceAsync(s.Account, default)).Total.ShouldBe(40);
    }

    [Fact]
    public async Task A_revoke_takes_no_more_than_the_account_holds()
    {
        await using var s = await StartAsync();
        await s.Wallet.GrantAsync(s.Account, PremiumReasons.StoreOrder, "GPA.1", 30, default);
        s.Rig.Http.Staff = ("staff-2", "Robin Q", "gm");
        var (status, body, _) = await s.Rig.Http.PostAsync(AdminPaths.Commands + "/premium_revoke", Body(s.Account, 31));
        (status, body.GetProperty("error").GetString()).ShouldBe((409, AdminErrors.NotEnough));
        var (done, taken, _) = await s.Rig.Http.PostAsync(AdminPaths.Commands + "/premium_revoke", Body(s.Account, 30));
        (done, taken.GetProperty("result").GetProperty("balance").GetInt64()).ShouldBe((200, 0L));
        s.Store.Ledger.Select(e => (e.Kind, e.Reason)).ShouldBe([(PremiumLedgerKinds.Grant, PremiumReasons.StoreOrder), (PremiumLedgerKinds.Revoke, PremiumReasons.StaffRevoke)]);
        s.Store.Audits.Single().Action.ShouldBe(AdminActions.PremiumRevoke);
    }

    [Fact]
    public async Task Staff_read_the_balance_and_the_ledger_newest_first_in_pages()
    {
        await using var s = await StartAsync();
        await s.Wallet.GrantAsync(s.Account, PremiumReasons.StoreOrder, "GPA.1", 100, default);
        await s.Wallet.GrantAsync(s.Account, PremiumReasons.AdReward, "ad-1", 5, default);
        await s.Wallet.SpendAsync(s.Account, WorldIds.Main, "premium.cloak", "r-1", 20, (_, _) => Task.FromResult<string?>(null), default);
        s.Rig.Http.Staff = ("staff-1", "Robin Q", "support");   // a read: support and above
        var (status, body, _) = await s.Rig.Http.GetAsync($"{AdminPaths.Accounts}/{s.Account}{AdminPaths.PremiumSuffix}?limit=2");
        status.ShouldBe(200, body.ToString());
        (body.GetProperty("balance").GetInt64(), body.GetProperty("paid").GetInt64(), body.GetProperty("earned").GetInt64()).ShouldBe((85L, 85L, 0L));
        var items = body.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => i.GetProperty("reason").GetString()).ShouldBe([PremiumReasons.Purchase, PremiumReasons.AdReward]);
        items[0].GetProperty("entry_id").GetString().ShouldBe("premium.cloak");
        var next = body.GetProperty("next").GetString();
        var (_, rest, _) = await s.Rig.Http.GetAsync($"{AdminPaths.Accounts}/{s.Account}{AdminPaths.PremiumSuffix}?before={next}");
        rest.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("ref_id").GetString()).ShouldBe(["GPA.1"]);
        (await s.Rig.Http.GetAsync($"{AdminPaths.Accounts}/{Guid.NewGuid()}{AdminPaths.PremiumSuffix}")).Status.ShouldBe(404);
    }

    [Fact]
    public async Task The_player_is_told_the_balance_when_the_game_starts_and_after_a_change()
    {
        await using var s = await StartAsync();
        await s.Wallet.GrantAsync(s.Account, PremiumReasons.StoreOrder, "GPA.7", 70, default);
        using var client = await s.Rig.Game.PlayAsync(s.Session, s.Character);
        (await client.WaitForAsync<PremiumBalanceMessage>()).Balance.ShouldBe(70);
        s.Rig.Http.Staff = ("staff-1", "Robin Q", "admin");
        (await s.Rig.Http.PostAsync(AdminPaths.Commands + "/premium_grant", Body(s.Account, 5))).Status.ShouldBe(200);
        (await client.WaitForAsync<PremiumBalanceMessage>(m => m.Balance != 70)).Balance.ShouldBe(75);
    }
}
