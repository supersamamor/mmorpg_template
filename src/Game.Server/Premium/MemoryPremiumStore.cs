using Game.Shared.Premium;
using Game.Shared.Vocabulary;

namespace Game.Server.Premium;

/// <summary>
/// The premium store in memory (T-1053): a server without a database, and the tests. One change at a time (a gate held across the delivery), so a spend and its delivery are one step:
/// a delivery that refuses or throws leaves the balance and the ledger as they were. The ledger is a list that is only appended to.
/// </summary>
public sealed class MemoryPremiumStore : IPremiumStore
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<Guid, PremiumBalance> _balances = new();
    private readonly List<PremiumLedgerEntry> _ledger = new();
    private readonly List<Admin.AuditDraft> _audits = new();

    /// <summary>Every ledger row, oldest first (tests).</summary>
    public IReadOnlyList<PremiumLedgerEntry> Ledger
    {
        get
        {
            _gate.Wait();
            try { return _ledger.ToList(); }
            finally { _gate.Release(); }
        }
    }

    /// <inheritdoc />
    public async Task<PremiumBalance> BalanceAsync(Guid account, CancellationToken cancellation)
    {
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try { return BalanceOf(account); }
        finally { _gate.Release(); }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PremiumLedgerEntry>> LedgerAsync(Guid account, long? beforeId, int limit, CancellationToken cancellation)
    {
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try { return _ledger.Where(e => e.Account == account && (beforeId is null || e.Id < beforeId)).OrderByDescending(e => e.Id).Take(limit).ToList(); }
        finally { _gate.Release(); }
    }

    /// <inheritdoc />
    public Task<PremiumResult> GrantAsync(PremiumChange change, CancellationToken cancellation) => RunAsync(change, PremiumLedgerKinds.Grant, (before, _) =>
    {
        if (!before.TryGrant(change.Amount, PremiumReasons.IsPaid(change.Reason), out var after)) return Task.FromResult<Outcome>(new(PremiumRefusals.BalanceFull));
        var paid = PremiumReasons.IsPaid(change.Reason);
        return Task.FromResult(new Outcome(null, after, new PremiumParts(paid ? change.Amount : 0, paid ? 0 : change.Amount), 0));
    }, cancellation);

    /// <inheritdoc />
    public Task<PremiumResult> SpendAsync(PremiumChange change, PremiumDelivery delivery, CancellationToken cancellation) => RunAsync(change, PremiumLedgerKinds.Spend, async (before, ct) =>
    {
        if (!before.TrySpend(change.Amount, out var taken, out var after)) return new Outcome(PremiumRefusals.NotEnough);
        var refused = await delivery(new PremiumDeliveryScope(change.Account, change.World, change.EntryId, null), ct).ConfigureAwait(false);
        return refused is null ? new Outcome(null, after, taken, 0) : new Outcome(refused);
    }, cancellation);

    /// <inheritdoc />
    public Task<PremiumResult> RevokeAsync(PremiumChange change, CancellationToken cancellation) => RunAsync(change, PremiumLedgerKinds.Revoke, (before, _) =>
    {
        if (change.Reason != PremiumReasons.StaffRevoke) return Task.FromResult<Outcome>(new(PremiumRefusals.InvalidId));
        if (change.Amount > before.Total) return Task.FromResult<Outcome>(new(PremiumRefusals.NotEnough));
        var revoked = before.Revoke(change.Amount);
        return Task.FromResult(new Outcome(null, revoked.After, revoked.Taken, revoked.Unrecovered));
    }, cancellation);

    /// <inheritdoc />
    public async Task<PremiumResult> RefundAsync(string orderId, DateTime at, CancellationToken cancellation)
    {
        if (!PremiumLedgerRules.ValidId(orderId)) return PremiumResult.Refused(PremiumRefusals.InvalidId, PremiumBalance.Zero);
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            var order = Prior(PremiumReasons.StoreOrder, orderId, Guid.Empty);
            if (order is null) return PremiumResult.Refused(PremiumRefusals.UnknownOrder, PremiumBalance.Zero);
            var before = BalanceOf(order.Account);
            if (Prior(PremiumReasons.Refund, orderId, order.Account) is { } first) return PremiumLedgerRules.Repeat(first, order.Account, order.Amount, before);
            var revoked = before.Revoke(order.Amount);
            var change = new PremiumChange(order.Account, PremiumReasons.Refund, orderId, order.Amount, at);
            return Commit(change, PremiumLedgerKinds.Revoke, revoked.After, revoked.Taken, revoked.Unrecovered, null);
        }
        finally { _gate.Release(); }
    }

    private sealed record Outcome(string? Refusal, PremiumBalance After = default, PremiumParts Moved = default, long Unrecovered = 0);

    private async Task<PremiumResult> RunAsync(PremiumChange change, string kind, Func<PremiumBalance, CancellationToken, Task<Outcome>> apply, CancellationToken cancellation)
    {
        if (PremiumLedgerRules.Check(change, kind) is { } invalid) return PremiumResult.Refused(invalid, PremiumBalance.Zero);
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            var before = BalanceOf(change.Account);
            if (Prior(change.Reason, change.RefId, change.Account) is { } first) return PremiumLedgerRules.Repeat(first, change.Account, change.Amount, before);
            var outcome = await apply(before, cancellation).ConfigureAwait(false);
            if (outcome.Refusal is { } refusal) return PremiumResult.Refused(refusal, before);
            var draft = change.Audit?.Invoke(before, outcome.After);
            long? audit = draft is null ? null : NextAudit(draft);
            return Commit(change, kind, outcome.After, outcome.Moved, outcome.Unrecovered, audit, draft);
        }
        finally { _gate.Release(); }
    }

    /// <summary>The audit rows staff changes wrote, oldest first (tests): kept beside the ledger, as the database writes them in the change's transaction. A row's id is its place, from 1.</summary>
    public IReadOnlyList<Admin.AuditDraft> Audits
    {
        get
        {
            _gate.Wait();
            try { return _audits.ToList(); }
            finally { _gate.Release(); }
        }
    }

    private long NextAudit(Admin.AuditDraft draft)
    {
        _audits.Add(draft);
        return _audits.Count;
    }

    private PremiumResult Commit(PremiumChange change, string kind, PremiumBalance after, PremiumParts moved, long unrecovered, long? audit, Admin.AuditDraft? draft = null)
    {
        var entry = new PremiumLedgerEntry(_ledger.Count + 1, change.Account, change.World, kind, change.Reason, change.RefId, change.Amount, moved.Paid, moved.Earned, unrecovered,
            after.Total, change.EntryId, draft?.Staff.Id, audit, change.At);
        _ledger.Add(entry);
        _balances[change.Account] = after;
        return new PremiumResult(PremiumOutcomes.Done, null, entry, after, audit);
    }

    private PremiumBalance BalanceOf(Guid account) => _balances.TryGetValue(account, out var balance) ? balance : PremiumBalance.Zero;

    /// <summary>The first row of <paramref name="reason"/> and <paramref name="refId"/>: per account for a purchase, across accounts otherwise.</summary>
    private PremiumLedgerEntry? Prior(string reason, string refId, Guid account) =>
        _ledger.FirstOrDefault(e => e.Reason == reason && e.RefId == refId && (reason != PremiumReasons.Purchase || e.Account == account));
}
