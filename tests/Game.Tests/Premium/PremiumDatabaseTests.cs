using Game.Server.Admin;
using Game.Server.Persistence;
using Game.Server.Premium;
using Game.Shared.Premium;
using Game.Shared.Vocabulary;
using Game.Tests.Accounts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Game.Tests.Premium;

/// <summary>
/// T-1053 against a real PostgreSQL: <see cref="PremiumStoreChecks"/> on <see cref="PostgresPremiumStore"/>, plus what only the database can show: the migration's tables, the ledger refusing
/// every change and delete (its triggers), the checks refusing a negative balance, one order id raced by two accounts on two stores, and a staff change with its audit row in one transaction.
/// </summary>
[Trait("Category", "Database")]
public sealed class PremiumDatabaseTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    private GameDatabase Database => fixture.Database ?? throw new InvalidOperationException(DatabaseFactAttribute.ConnectionVariable + " is not set.");

    private PostgresPremiumStore Store => new(Database);

    /// <summary>A delivery's mark: a staff row written in the spend's transaction (a table with no foreign key), seen only if the spend committed.</summary>
    private sealed class RowMarks(GameDatabase database) : IDeliveryMarks
    {
        public async Task MarkAsync(PremiumDeliveryScope scope, string key, CancellationToken cancellation)
        {
            scope.Database.ShouldNotBeNull("PostgreSQL delivers in the spend's transaction");
            scope.Database!.Staff.Add(new AdminStaffRow { Id = key, DisplayName = "delivery", Role = StaffRoles.Support, FirstSeenAt = PremiumStoreChecks.Now, LastSeenAt = PremiumStoreChecks.Now });
            await scope.Database.SaveChangesAsync(cancellation);
        }

        public async Task<bool> HasAsync(string key)
        {
            await using var db = database.Open();
            return await db.Staff.AnyAsync(s => s.Id == key);
        }
    }

    private RowMarks Marks => new(Database);

    [DatabaseFact] public Task The_same_order_pays_once() => PremiumStoreChecks.The_same_order_pays_once(Store);

    [DatabaseFact] public Task An_order_id_used_for_another_account_or_amount_is_a_conflict() => PremiumStoreChecks.An_order_id_used_for_another_account_or_amount_is_a_conflict(Store);

    [DatabaseFact] public Task Purchase_request_ids_are_unique_per_account() => PremiumStoreChecks.Purchase_request_ids_are_unique_per_account(Store, Marks);

    [DatabaseFact] public Task A_spend_and_its_delivery_land_together() => PremiumStoreChecks.A_spend_and_its_delivery_land_together(Store, Marks);

    [DatabaseFact] public Task A_delivery_that_fails_takes_nothing() => PremiumStoreChecks.A_delivery_that_fails_takes_nothing(Store, Marks);

    [DatabaseFact] public Task The_balance_never_goes_below_zero() => PremiumStoreChecks.The_balance_never_goes_below_zero(Store);

    [DatabaseFact] public Task Spends_at_once_never_spend_more_than_there_is() => PremiumStoreChecks.Spends_at_once_never_spend_more_than_there_is(Store);

    [DatabaseFact] public Task A_refund_revokes_down_to_zero_and_records_the_shortfall() => PremiumStoreChecks.A_refund_revokes_down_to_zero_and_records_the_shortfall(Store);

    [DatabaseFact] public Task A_refund_with_currency_left_takes_it_all_back() => PremiumStoreChecks.A_refund_with_currency_left_takes_it_all_back(Store);

    [DatabaseFact] public Task Changes_that_cannot_be_are_refused_before_anything_is_written() => PremiumStoreChecks.Changes_that_cannot_be_are_refused_before_anything_is_written(Store);

    [DatabaseFact] public Task The_ledger_is_the_record_the_balance_adds_up_to() => PremiumStoreChecks.The_ledger_is_the_record_the_balance_adds_up_to(Store);

    [DatabaseFact]
    public async Task The_migration_makes_both_tables_with_their_guards()
    {
        await using var db = Database.Open();
        db.Database.HasPendingModelChanges().ShouldBeFalse("the model changed without a migration");
        var tables = await db.Database.SqlQuery<string>($"SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public' AND table_name LIKE 'premium%' ORDER BY table_name").ToListAsync();
        tables.ShouldBe(["premium_balances", "premium_ledger"]);
        var triggers = await db.Database.SqlQuery<string>($"SELECT tgname AS \"Value\" FROM pg_trigger WHERE tgrelid = 'premium_ledger'::regclass AND NOT tgisinternal ORDER BY tgname").ToListAsync();
        triggers.ShouldBe(["premium_ledger_no_change", "premium_ledger_no_truncate"]);
    }

    [DatabaseFact]
    public async Task The_ledger_refuses_every_change_and_delete_whoever_asks()
    {
        var account = Guid.NewGuid();
        await Store.GrantAsync(new PremiumChange(account, PremiumReasons.StoreOrder, "o-" + Guid.NewGuid().ToString("N"), 10, PremiumStoreChecks.Now), default);
        await using var db = Database.Open();
        foreach (var change in new Func<Task>[]
                 {
                     () => db.Database.ExecuteSqlAsync($"UPDATE premium_ledger SET amount = 1000 WHERE account_id = {account}"),
                     () => db.Database.ExecuteSqlAsync($"DELETE FROM premium_ledger WHERE account_id = {account}"),
                     () => db.Database.ExecuteSqlAsync($"TRUNCATE premium_ledger"),
                 })
        {
            var refused = await Should.ThrowAsync<PostgresException>(change);
            refused.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
        }
        (await db.PremiumLedger.CountAsync(l => l.AccountId == account)).ShouldBe(1);
    }

    [DatabaseFact]
    public async Task The_database_refuses_a_negative_balance_and_a_row_that_does_not_add_up()
    {
        var account = Guid.NewGuid();
        await Store.GrantAsync(new PremiumChange(account, PremiumReasons.AdReward, "a-" + Guid.NewGuid().ToString("N"), 10, PremiumStoreChecks.Now), default);
        await using var db = Database.Open();
        var negative = await Should.ThrowAsync<PostgresException>(() => db.Database.ExecuteSqlAsync($"UPDATE premium_balances SET earned = -1 WHERE account_id = {account}"));
        negative.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
        var wrong = await Should.ThrowAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"INSERT INTO premium_ledger (account_id, kind, reason, ref_id, amount, paid_part, earned_part, unrecovered, balance_after, at) VALUES ({account}, 'spend', 'purchase', 'x', 10, 0, 5, 0, 0, now())"));
        wrong.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [DatabaseFact]
    public async Task One_order_raced_by_two_accounts_on_two_stores_pays_one_of_them()
    {
        for (var round = 0; round < 10; round++)
        {
            var order = "GPA." + Guid.NewGuid().ToString("N");
            var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
            var results = await Task.WhenAll(
                Task.Run(() => new PostgresPremiumStore(Database).GrantAsync(new PremiumChange(a, PremiumReasons.StoreOrder, order, 100, PremiumStoreChecks.Now), default)),
                Task.Run(() => new PostgresPremiumStore(Database).GrantAsync(new PremiumChange(b, PremiumReasons.StoreOrder, order, 100, PremiumStoreChecks.Now), default)));
            results.Count(r => r.Outcome == PremiumOutcomes.Done).ShouldBe(1);
            results.Count(r => r.Refusal == PremiumRefusals.IdConflict).ShouldBe(1);
            ((await Store.BalanceAsync(a, default)).Total + (await Store.BalanceAsync(b, default)).Total).ShouldBe(100);
        }
    }

    [DatabaseFact]
    public async Task A_staff_change_and_its_audit_row_are_one_transaction()
    {
        var account = Guid.NewGuid();
        var staff = new StaffIdentity("staff-p", "Robin Q", StaffRoles.Admin);
        var request = "req-" + Guid.NewGuid().ToString("N");
        AuditDraft Draft(PremiumBalance before, PremiumBalance after) =>
            new(staff, request, AdminActions.PremiumGrant, AdminTargetKinds.Account, account.ToString(), $"{{\"premium_balance\":{before.Total}}}", $"{{\"premium_balance\":{after.Total}}}",
                "goodwill after an outage", PremiumStoreChecks.Now);
        var granted = await Store.GrantAsync(new PremiumChange(account, PremiumReasons.StaffGrant, request, 25, PremiumStoreChecks.Now) { Audit = Draft }, default);
        granted.AuditId.ShouldNotBeNull();
        (granted.Entry!.StaffId, granted.Entry.AuditId, granted.Entry.Earned).ShouldBe(((string?)"staff-p", granted.AuditId, 25L));
        await using var db = Database.Open();
        var audit = await db.Audit.SingleAsync(a => a.Id == granted.AuditId);
        (audit.Action, audit.TargetId, audit.Reason).ShouldBe((AdminActions.PremiumGrant, account.ToString(), "goodwill after an outage"));
        audit.After.ShouldContain("25");
        // A refused staff change writes neither row.
        var audits = await db.Audit.CountAsync();
        var refused = await Store.RevokeAsync(new PremiumChange(account, PremiumReasons.StaffRevoke, "req-" + Guid.NewGuid().ToString("N"), 26, PremiumStoreChecks.Now) { Audit = Draft }, default);
        refused.Refusal.ShouldBe(PremiumRefusals.NotEnough);
        (await db.Audit.CountAsync()).ShouldBe(audits);
    }
}
