using Game.Server.Accounts;
using Game.Server.Premium;
using Game.Shared.Premium;
using Game.Shared.Vocabulary;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Game.Server.Persistence;

/// <summary>
/// The premium currency in PostgreSQL (T-1053, ADR-008 R9-R14, R17): <c>premium_balances</c> (<see cref="PremiumBalanceRow"/>) and the append-only <c>premium_ledger</c>
/// (<see cref="PremiumLedgerRow"/>). Each change is one transaction: it takes the account's balance row (<c>FOR UPDATE</c>, made at the first change), so two changes of one account on two
/// server processes run one after the other; looks for the first row of its reason and id (a repeat answers it); changes the balance by <see cref="PremiumBalance"/>'s rules; writes the row, the
/// audit row of a staff change, and for a spend what it delivered; and commits all of it or nothing. Two accounts racing with one order id meet the unique index: the loser is run again and
/// answered <c>id_conflict</c>. The checks in the database (both parts never below zero, the row's parts adding up) back the code.
/// </summary>
public sealed class PostgresPremiumStore(GameDatabase database) : IPremiumStore
{
    /// <inheritdoc />
    public Task<PremiumBalance> BalanceAsync(Guid account, CancellationToken cancellation) => RunAsync(async db =>
    {
        var row = await db.PremiumBalances.AsNoTracking().SingleOrDefaultAsync(b => b.AccountId == account, cancellation).ConfigureAwait(false);
        return row is null ? PremiumBalance.Zero : new PremiumBalance(row.Paid, row.Earned);
    });

    /// <inheritdoc />
    public Task<IReadOnlyList<PremiumLedgerEntry>> LedgerAsync(Guid account, long? beforeId, int limit, CancellationToken cancellation) => RunAsync<IReadOnlyList<PremiumLedgerEntry>>(async db =>
    {
        var rows = db.PremiumLedger.AsNoTracking().Where(l => l.AccountId == account);
        if (beforeId is { } before) rows = rows.Where(l => l.Id < before);
        var page = await rows.OrderByDescending(l => l.Id).Take(limit).ToListAsync(cancellation).ConfigureAwait(false);
        return page.Select(Entry).ToList();
    });

    /// <inheritdoc />
    public Task<PremiumResult> GrantAsync(PremiumChange change, CancellationToken cancellation) => ChangeAsync(change, PremiumLedgerKinds.Grant, (before, _, _) =>
    {
        var paid = PremiumReasons.IsPaid(change.Reason);
        return Task.FromResult(before.TryGrant(change.Amount, paid, out var after)
            ? new Outcome(null, after, new PremiumParts(paid ? change.Amount : 0, paid ? 0 : change.Amount), 0)
            : new Outcome(PremiumRefusals.BalanceFull));
    }, cancellation);

    /// <inheritdoc />
    public Task<PremiumResult> SpendAsync(PremiumChange change, PremiumDelivery delivery, CancellationToken cancellation) => ChangeAsync(change, PremiumLedgerKinds.Spend, async (before, db, ct) =>
    {
        if (!before.TrySpend(change.Amount, out var taken, out var after)) return new Outcome(PremiumRefusals.NotEnough);
        var refused = await delivery(new PremiumDeliveryScope(change.Account, change.World, change.EntryId, db), ct).ConfigureAwait(false);
        return refused is null ? new Outcome(null, after, taken, 0) : new Outcome(refused);
    }, cancellation);

    /// <inheritdoc />
    public Task<PremiumResult> RevokeAsync(PremiumChange change, CancellationToken cancellation) => ChangeAsync(change, PremiumLedgerKinds.Revoke, (before, _, _) =>
    {
        if (change.Reason != PremiumReasons.StaffRevoke) return Task.FromResult(new Outcome(PremiumRefusals.InvalidId));
        if (change.Amount > before.Total) return Task.FromResult(new Outcome(PremiumRefusals.NotEnough));
        var revoked = before.Revoke(change.Amount);
        return Task.FromResult(new Outcome(null, revoked.After, revoked.Taken, revoked.Unrecovered));
    }, cancellation);

    /// <inheritdoc />
    public async Task<PremiumResult> RefundAsync(string orderId, DateTime at, CancellationToken cancellation)
    {
        if (!PremiumLedgerRules.ValidId(orderId)) return PremiumResult.Refused(PremiumRefusals.InvalidId, PremiumBalance.Zero);
        var order = await RunAsync(db => db.PremiumLedger.AsNoTracking().SingleOrDefaultAsync(l => l.Reason == PremiumReasons.StoreOrder && l.RefId == orderId, cancellation)).ConfigureAwait(false);
        if (order is null) return PremiumResult.Refused(PremiumRefusals.UnknownOrder, PremiumBalance.Zero);
        var change = new PremiumChange(order.AccountId, PremiumReasons.Refund, orderId, order.Amount, at);
        return await ChangeAsync(change, PremiumLedgerKinds.Revoke, (before, _, _) =>
        {
            var revoked = before.Revoke(change.Amount);   // down to zero: what is not there is the shortfall
            return Task.FromResult(new Outcome(null, revoked.After, revoked.Taken, revoked.Unrecovered));
        }, cancellation).ConfigureAwait(false);
    }

    private sealed record Outcome(string? Refusal, PremiumBalance After = default, PremiumParts Moved = default, long Unrecovered = 0);

    /// <summary>One change in one transaction; run again once when another account's change took the same id meanwhile (the unique index), which then answers <c>id_conflict</c>.</summary>
    private async Task<PremiumResult> ChangeAsync(PremiumChange change, string kind, Func<PremiumBalance, GameDb, CancellationToken, Task<Outcome>> apply, CancellationToken cancellation)
    {
        if (PremiumLedgerRules.Check(change, kind) is { } invalid) return PremiumResult.Refused(invalid, PremiumBalance.Zero);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await RunAsync(db => ChangeOnceAsync(db, change, kind, apply, cancellation)).ConfigureAwait(false);
            }
            catch (DbUpdateException e) when (attempt == 0 && e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } p
                                              && p.ConstraintName is GameDb.PremiumRefIndex or GameDb.PremiumPurchaseIndex)
            {
                // Another change of the same reason and id committed first, for another account: the next attempt finds it.
            }
            catch (DbUpdateException e) when (IsRefRace(e))
            {
                throw new StoreUnavailableException("the premium ledger's id was raced twice");   // cannot happen after the first row is found; never a raw exception to callers
            }
        }
    }

    private static async Task<PremiumResult> ChangeOnceAsync(GameDb db, PremiumChange change, string kind, Func<PremiumBalance, GameDb, CancellationToken, Task<Outcome>> apply,
        CancellationToken cancellation)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        var head = await LockAsync(db, change.Account, change.At, cancellation).ConfigureAwait(false);
        var before = new PremiumBalance(head.Paid, head.Earned);
        var first = await db.PremiumLedger.AsNoTracking()
            .Where(l => l.Reason == change.Reason && l.RefId == change.RefId && (change.Reason != PremiumReasons.Purchase || l.AccountId == change.Account))
            .OrderBy(l => l.Id).FirstOrDefaultAsync(cancellation).ConfigureAwait(false);
        if (first is not null) return PremiumLedgerRules.Repeat(Entry(first), change.Account, change.Amount, before);
        var outcome = await apply(before, db, cancellation).ConfigureAwait(false);
        if (outcome.Refusal is { } refusal) return PremiumResult.Refused(refusal, before);   // the transaction is rolled back with whatever a delivery added
        long? audit = null;
        string? staff = null;
        if (change.Audit?.Invoke(before, outcome.After) is { } draft)
        {
            audit = await PostgresAdminStore.WriteAuditAsync(db, draft, cancellation).ConfigureAwait(false);
            staff = draft.Staff.Id;
        }
        (head.Paid, head.Earned, head.UpdatedAt) = (outcome.After.Paid, outcome.After.Earned, change.At);
        var row = new PremiumLedgerRow
        {
            AccountId = change.Account, WorldId = change.World, Kind = kind, Reason = change.Reason, RefId = change.RefId, Amount = change.Amount, PaidPart = outcome.Moved.Paid,
            EarnedPart = outcome.Moved.Earned, Unrecovered = outcome.Unrecovered, BalanceAfter = outcome.After.Total, EntryId = change.EntryId, StaffId = staff, AuditId = audit, At = change.At,
        };
        db.PremiumLedger.Add(row);
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        return new PremiumResult(PremiumOutcomes.Done, null, Entry(row), outcome.After, audit);
    }

    /// <summary>The account's balance row, made if it is not there yet, locked until the transaction ends: every change of the account's premium currency takes it first.</summary>
    private static async Task<PremiumBalanceRow> LockAsync(GameDb db, Guid account, DateTime now, CancellationToken cancellation)
    {
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO premium_balances (account_id, paid, earned, updated_at) VALUES ({account}, 0, 0, {now}) ON CONFLICT (account_id) DO NOTHING", cancellation).ConfigureAwait(false);
        return await db.PremiumBalances.FromSql($"SELECT * FROM premium_balances WHERE account_id = {account} FOR UPDATE").SingleAsync(cancellation).ConfigureAwait(false);
    }

    private static PremiumLedgerEntry Entry(PremiumLedgerRow r) =>
        new(r.Id, r.AccountId, r.WorldId, r.Kind, r.Reason, r.RefId, r.Amount, r.PaidPart, r.EarnedPart, r.Unrecovered, r.BalanceAfter, r.EntryId, r.StaffId, r.AuditId, r.At);

    private async Task<T> RunAsync<T>(Func<GameDb, Task<T>> work)
    {
        try
        {
            await using var db = database.Open();
            return await work(db).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException && !IsRefRace(e) && GameDatabase.CauseOf(e) is { } cause)
        {
            throw new StoreUnavailableException(cause is PostgresException p ? $"database error {p.SqlState}" : $"database not answering ({cause.GetType().Name})");
        }
    }

    private static bool IsRefRace(Exception e) =>
        e is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } p } && p.ConstraintName is GameDb.PremiumRefIndex or GameDb.PremiumPurchaseIndex;
}
