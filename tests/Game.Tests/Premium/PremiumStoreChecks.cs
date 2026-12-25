using Game.Server.Premium;
using Game.Shared.Premium;
using Game.Shared.Vocabulary;

namespace Game.Tests.Premium;

/// <summary>
/// What a delivery leaves behind, so a check can see whether it landed: memory keeps a set; PostgreSQL writes a row in the spend's transaction (<see cref="PremiumDatabaseTests"/>).
/// </summary>
public interface IDeliveryMarks
{
    /// <summary>Leaves the mark <paramref name="key"/> in the spend's transaction.</summary>
    Task MarkAsync(PremiumDeliveryScope scope, string key, CancellationToken cancellation);

    /// <summary>True when the mark <paramref name="key"/> was committed.</summary>
    Task<bool> HasAsync(string key);
}

/// <summary>Marks in memory: the memory store holds its gate across the delivery, so a mark is kept only when the delivery answered null (the check removes it otherwise).</summary>
public sealed class MemoryMarks : IDeliveryMarks
{
    private readonly HashSet<string> _marks = new(StringComparer.Ordinal);

    public Task MarkAsync(PremiumDeliveryScope scope, string key, CancellationToken cancellation)
    {
        lock (_marks) _marks.Add(key);
        return Task.CompletedTask;
    }

    public Task<bool> HasAsync(string key)
    {
        lock (_marks) return Task.FromResult(_marks.Contains(key));
    }
}

/// <summary>
/// T-1053: the premium store's contract (ADR-008 R11-R13, R17), checked the same way on the memory store (<see cref="PremiumMemoryStoreTests"/>) and on PostgreSQL
/// (<see cref="PremiumDatabaseTests"/>): an order pays once, a spend and its delivery are one, the balance never goes below zero, a refund revokes down to zero and records the shortfall, and
/// the ledger is a record the balance always adds up to.
/// </summary>
public static class PremiumStoreChecks
{
    public static readonly DateTime Now = new(2026, 12, 26, 9, 0, 0, DateTimeKind.Utc);

    private static PremiumChange Change(Guid account, string reason, string id, long amount) => new(account, reason, id, amount, Now);

    private static string Id() => Guid.NewGuid().ToString("N");

    public static async Task The_same_order_pays_once(IPremiumStore store)
    {
        var account = Guid.NewGuid();
        var order = "GPA." + Id();
        var first = await store.GrantAsync(Change(account, PremiumReasons.StoreOrder, order, 100), default);
        (first.Outcome, first.Balance.Paid, first.Balance.Earned).ShouldBe((PremiumOutcomes.Done, 100L, 0L));
        var again = await store.GrantAsync(Change(account, PremiumReasons.StoreOrder, order, 100), default);
        (again.Outcome, again.Entry!.Id, again.Balance.Total).ShouldBe((PremiumOutcomes.Repeated, first.Entry!.Id, 100L));
        (await store.BalanceAsync(account, default)).Total.ShouldBe(100);
        (await store.LedgerAsync(account, null, 10, default)).Count.ShouldBe(1);
    }

    public static async Task An_order_id_used_for_another_account_or_amount_is_a_conflict(IPremiumStore store)
    {
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        var order = "GPA." + Id();
        (await store.GrantAsync(Change(a, PremiumReasons.StoreOrder, order, 100), default)).Outcome.ShouldBe(PremiumOutcomes.Done);
        var other = await store.GrantAsync(Change(b, PremiumReasons.StoreOrder, order, 100), default);
        (other.Outcome, other.Refusal).ShouldBe((PremiumOutcomes.Refused, PremiumRefusals.IdConflict));
        (await store.GrantAsync(Change(a, PremiumReasons.StoreOrder, order, 999), default)).Refusal.ShouldBe(PremiumRefusals.IdConflict);
        (await store.BalanceAsync(b, default)).ShouldBe(PremiumBalance.Zero);
        (await store.BalanceAsync(a, default)).Total.ShouldBe(100);
        // The same id under another reason is another change: an ad callback id is not a store order id.
        (await store.GrantAsync(Change(a, PremiumReasons.AdReward, order, 5), default)).Outcome.ShouldBe(PremiumOutcomes.Done);
    }

    public static async Task Purchase_request_ids_are_unique_per_account(IPremiumStore store, IDeliveryMarks marks)
    {
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        foreach (var account in new[] { a, b }) await store.GrantAsync(Change(account, PremiumReasons.AdReward, Id(), 50), default);
        var request = "req-1";
        var key = Id();
        var spentA = await store.SpendAsync(Change(a, PremiumReasons.Purchase, request, 10) with { World = WorldIds.Main, EntryId = "premium.cloak" },
            (s, ct) => Deliver(marks, s, key + "a", ct), default);
        spentA.Outcome.ShouldBe(PremiumOutcomes.Done);
        (await store.SpendAsync(Change(b, PremiumReasons.Purchase, request, 10), (s, ct) => Deliver(marks, s, key + "b", ct), default)).Outcome.ShouldBe(PremiumOutcomes.Done);
        var twice = await store.SpendAsync(Change(a, PremiumReasons.Purchase, request, 10), (s, ct) => Deliver(marks, s, key + "a2", ct), default);
        (twice.Outcome, twice.Entry!.Id).ShouldBe((PremiumOutcomes.Repeated, spentA.Entry!.Id));
        (await marks.HasAsync(key + "a2")).ShouldBeFalse("a repeated purchase delivers nothing");
        (await store.BalanceAsync(a, default)).Total.ShouldBe(40);
        (spentA.Entry.World, spentA.Entry.EntryId, spentA.Entry.Kind).ShouldBe(((string?)WorldIds.Main, (string?)"premium.cloak", PremiumLedgerKinds.Spend));
    }

    public static async Task A_spend_and_its_delivery_land_together(IPremiumStore store, IDeliveryMarks marks)
    {
        var account = Guid.NewGuid();
        await store.GrantAsync(Change(account, PremiumReasons.AdReward, Id(), 40), default);
        var key = Id();
        var spent = await store.SpendAsync(Change(account, PremiumReasons.Purchase, Id(), 25), (s, ct) => Deliver(marks, s, key, ct), default);
        (spent.Outcome, spent.Balance.Total, spent.Entry!.Earned).ShouldBe((PremiumOutcomes.Done, 15L, 25L));
        (await marks.HasAsync(key)).ShouldBeTrue();
    }

    public static async Task A_delivery_that_fails_takes_nothing(IPremiumStore store, IDeliveryMarks marks)
    {
        var account = Guid.NewGuid();
        await store.GrantAsync(Change(account, PremiumReasons.StoreOrder, Id(), 40), default);
        var refusedKey = Id();
        var refused = await store.SpendAsync(Change(account, PremiumReasons.Purchase, Id(), 25), async (s, ct) =>
        {
            await marks.MarkAsync(s, refusedKey, ct);
            return PremiumRefusals.NotDelivered;
        }, default);
        (refused.Outcome, refused.Refusal, refused.Balance.Total).ShouldBe((PremiumOutcomes.Refused, PremiumRefusals.NotDelivered, 40L));
        var thrownKey = Id();
        await Should.ThrowAsync<InvalidOperationException>(() => store.SpendAsync(Change(account, PremiumReasons.Purchase, Id(), 25), async (s, ct) =>
        {
            await marks.MarkAsync(s, thrownKey, ct);
            throw new InvalidOperationException("the delivery broke");
        }, default));
        (await store.BalanceAsync(account, default)).Total.ShouldBe(40);
        (await store.LedgerAsync(account, null, 10, default)).Select(e => e.Kind).ShouldBe([PremiumLedgerKinds.Grant]);
        if (marks is not MemoryMarks)
        {
            (await marks.HasAsync(refusedKey)).ShouldBeFalse("a refused delivery is rolled back with the spend");
            (await marks.HasAsync(thrownKey)).ShouldBeFalse("a broken delivery is rolled back with the spend");
        }
    }

    public static async Task The_balance_never_goes_below_zero(IPremiumStore store)
    {
        var account = Guid.NewGuid();
        await store.GrantAsync(Change(account, PremiumReasons.AdReward, Id(), 30), default);
        var over = await store.SpendAsync(Change(account, PremiumReasons.Purchase, Id(), 31), Delivered, default);
        (over.Outcome, over.Refusal, over.Balance.Total).ShouldBe((PremiumOutcomes.Refused, PremiumRefusals.NotEnough, 30L));
        var revoke = await store.RevokeAsync(Change(account, PremiumReasons.StaffRevoke, Id(), 31), default);
        (revoke.Refusal, revoke.Balance.Total).ShouldBe((PremiumRefusals.NotEnough, 30L));
        (await store.LedgerAsync(account, null, 10, default)).Count.ShouldBe(1);
    }

    public static async Task Spends_at_once_never_spend_more_than_there_is(IPremiumStore store)
    {
        var account = Guid.NewGuid();
        await store.GrantAsync(Change(account, PremiumReasons.StoreOrder, Id(), 100), default);
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => store.SpendAsync(Change(account, PremiumReasons.Purchase, Id(), 10), Delivered, default))));
        results.Count(r => r.Outcome == PremiumOutcomes.Done).ShouldBe(10);
        results.Where(r => r.Outcome != PremiumOutcomes.Done).ShouldAllBe(r => r.Refusal == PremiumRefusals.NotEnough);
        (await store.BalanceAsync(account, default)).ShouldBe(PremiumBalance.Zero);
        (await store.LedgerAsync(account, null, 100, default)).Select(e => e.BalanceAfter).ShouldAllBe(b => b >= 0);
    }

    public static async Task A_refund_revokes_down_to_zero_and_records_the_shortfall(IPremiumStore store)
    {
        var account = Guid.NewGuid();
        var order = "GPA." + Id();
        await store.GrantAsync(Change(account, PremiumReasons.StoreOrder, order, 100), default);
        await store.GrantAsync(Change(account, PremiumReasons.AdReward, Id(), 30), default);
        (await store.SpendAsync(Change(account, PremiumReasons.Purchase, Id(), 110), Delivered, default)).Balance.ShouldBe(new PremiumBalance(20, 0));   // earned 30 first, then paid 80
        var refund = await store.RefundAsync(order, Now, default);
        refund.Outcome.ShouldBe(PremiumOutcomes.Done);
        var row = refund.Entry!;
        (row.Kind, row.Reason, row.RefId, row.Amount, row.Paid, row.Earned, row.Unrecovered, row.BalanceAfter, row.Account)
            .ShouldBe((PremiumLedgerKinds.Revoke, PremiumReasons.Refund, order, 100L, 20L, 0L, 80L, 0L, account));
        var second = await store.RefundAsync(order, Now, default);
        (second.Outcome, second.Entry!.Id).ShouldBe((PremiumOutcomes.Repeated, row.Id));
        (await store.BalanceAsync(account, default)).ShouldBe(PremiumBalance.Zero);
        (await store.LedgerAsync(account, null, 10, default)).Count.ShouldBe(4);
        (await store.RefundAsync("GPA.never", Now, default)).Refusal.ShouldBe(PremiumRefusals.UnknownOrder);
    }

    public static async Task A_refund_with_currency_left_takes_it_all_back(IPremiumStore store)
    {
        var account = Guid.NewGuid();
        var order = "GPA." + Id();
        await store.GrantAsync(Change(account, PremiumReasons.StoreOrder, order, 60), default);
        await store.GrantAsync(Change(account, PremiumReasons.PassReward, Id(), 10), default);
        var refund = await store.RefundAsync(order, Now, default);
        (refund.Entry!.Paid, refund.Entry.Earned, refund.Entry.Unrecovered, refund.Balance).ShouldBe((60L, 0L, 0L, new PremiumBalance(0, 10)));
    }

    public static async Task Changes_that_cannot_be_are_refused_before_anything_is_written(IPremiumStore store)
    {
        var account = Guid.NewGuid();
        foreach (var amount in new[] { 0L, -5L, PremiumBalance.MaxChange + 1 })
            (await store.GrantAsync(Change(account, PremiumReasons.AdReward, Id(), amount), default)).Refusal.ShouldBe(PremiumRefusals.InvalidAmount);
        foreach (var id in new[] { "", "   ", new string('x', PremiumChange.MaxRefIdLength + 1), "a\nb" })
            (await store.GrantAsync(Change(account, PremiumReasons.AdReward, id, 5), default)).Refusal.ShouldBe(PremiumRefusals.InvalidId);
        (await store.GrantAsync(Change(account, PremiumReasons.Purchase, Id(), 5), default)).Refusal.ShouldBe(PremiumRefusals.InvalidId, "a grant is not a purchase");
        (await store.SpendAsync(Change(account, PremiumReasons.StoreOrder, Id(), 5), Delivered, default)).Refusal.ShouldBe(PremiumRefusals.InvalidId, "a spend is a purchase");
        (await store.RevokeAsync(Change(account, PremiumReasons.Refund, Id(), 5), default)).Refusal.ShouldBe(PremiumRefusals.InvalidId, "refunds go by their order");
        await store.GrantAsync(Change(account, PremiumReasons.AdReward, Id(), PremiumBalance.MaxChange), default);
        for (var i = 0; i < 9; i++) await store.GrantAsync(Change(account, PremiumReasons.AdReward, Id(), PremiumBalance.MaxChange), default);
        (await store.GrantAsync(Change(account, PremiumReasons.AdReward, Id(), 1), default)).Refusal.ShouldBe(PremiumRefusals.BalanceFull);
        (await store.BalanceAsync(account, default)).Total.ShouldBe(PremiumBalance.MaxBalance);
    }

    public static async Task The_ledger_is_the_record_the_balance_adds_up_to(IPremiumStore store)
    {
        var account = Guid.NewGuid();
        await store.GrantAsync(Change(account, PremiumReasons.StoreOrder, "o-" + Id(), 70), default);
        await store.GrantAsync(Change(account, PremiumReasons.StaffGrant, "s-" + Id(), 5), default);
        await store.SpendAsync(Change(account, PremiumReasons.Purchase, Id(), 30), Delivered, default);
        await store.RevokeAsync(Change(account, PremiumReasons.StaffRevoke, Id(), 12), default);
        await store.GrantAsync(Change(Guid.NewGuid(), PremiumReasons.AdReward, Id(), 9), default);   // another account's row is not this one's
        var rows = await store.LedgerAsync(account, null, 10, default);
        rows.Select(r => r.Kind).ShouldBe([PremiumLedgerKinds.Revoke, PremiumLedgerKinds.Spend, PremiumLedgerKinds.Grant, PremiumLedgerKinds.Grant], "newest first");
        var oldestFirst = rows.Reverse().ToList();
        var running = 0L;
        foreach (var row in oldestFirst)
        {
            (row.Paid + row.Earned + row.Unrecovered).ShouldBe(row.Amount);
            running += row.Kind == PremiumLedgerKinds.Grant ? row.Paid + row.Earned : -(row.Paid + row.Earned);
            row.BalanceAfter.ShouldBe(running);
        }
        var balance = await store.BalanceAsync(account, default);
        (balance.Total, balance.Paid, balance.Earned).ShouldBe((33L, 33L, 0L));   // spend: earned 5 then paid 25; revoke: paid 12
        var page = await store.LedgerAsync(account, rows[1].Id, 2, default);
        page.Select(r => r.Id).ShouldBe([rows[2].Id, rows[3].Id]);
    }

    private static Task<string?> Delivered(PremiumDeliveryScope scope, CancellationToken cancellation) => Task.FromResult<string?>(null);

    private static async Task<string?> Deliver(IDeliveryMarks marks, PremiumDeliveryScope scope, string key, CancellationToken cancellation)
    {
        await marks.MarkAsync(scope, key, cancellation);
        return null;
    }
}
