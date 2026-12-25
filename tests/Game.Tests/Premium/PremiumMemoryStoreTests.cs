using Game.Server.Premium;

namespace Game.Tests.Premium;

/// <summary>T-1053: <see cref="PremiumStoreChecks"/> on the memory store (a server without a database, and the API's tests).</summary>
public class PremiumMemoryStoreTests
{
    private readonly MemoryPremiumStore _store = new();
    private readonly MemoryMarks _marks = new();

    [Fact] public Task The_same_order_pays_once() => PremiumStoreChecks.The_same_order_pays_once(_store);

    [Fact] public Task An_order_id_used_for_another_account_or_amount_is_a_conflict() => PremiumStoreChecks.An_order_id_used_for_another_account_or_amount_is_a_conflict(_store);

    [Fact] public Task Purchase_request_ids_are_unique_per_account() => PremiumStoreChecks.Purchase_request_ids_are_unique_per_account(_store, _marks);

    [Fact] public Task A_spend_and_its_delivery_land_together() => PremiumStoreChecks.A_spend_and_its_delivery_land_together(_store, _marks);

    [Fact] public Task A_delivery_that_fails_takes_nothing() => PremiumStoreChecks.A_delivery_that_fails_takes_nothing(_store, _marks);

    [Fact] public Task The_balance_never_goes_below_zero() => PremiumStoreChecks.The_balance_never_goes_below_zero(_store);

    [Fact] public Task Spends_at_once_never_spend_more_than_there_is() => PremiumStoreChecks.Spends_at_once_never_spend_more_than_there_is(_store);

    [Fact] public Task A_refund_revokes_down_to_zero_and_records_the_shortfall() => PremiumStoreChecks.A_refund_revokes_down_to_zero_and_records_the_shortfall(_store);

    [Fact] public Task A_refund_with_currency_left_takes_it_all_back() => PremiumStoreChecks.A_refund_with_currency_left_takes_it_all_back(_store);

    [Fact] public Task Changes_that_cannot_be_are_refused_before_anything_is_written() => PremiumStoreChecks.Changes_that_cannot_be_are_refused_before_anything_is_written(_store);

    [Fact] public Task The_ledger_is_the_record_the_balance_adds_up_to() => PremiumStoreChecks.The_ledger_is_the_record_the_balance_adds_up_to(_store);

    [Fact]
    public async Task Ledger_rows_are_never_changed_by_later_changes()
    {
        var account = Guid.NewGuid();
        await _store.GrantAsync(new PremiumChange(account, Game.Shared.Vocabulary.PremiumReasons.StoreOrder, "o-1", 50, PremiumStoreChecks.Now), default);
        var before = _store.Ledger.ToList();
        await _store.SpendAsync(new PremiumChange(account, Game.Shared.Vocabulary.PremiumReasons.Purchase, "r-1", 20, PremiumStoreChecks.Now), (_, _) => Task.FromResult<string?>(null), default);
        await _store.RefundAsync("o-1", PremiumStoreChecks.Now, default);
        _store.Ledger.Take(before.Count).ShouldBe(before, "rows are only appended");
        _store.Ledger.Count.ShouldBe(3);
    }
}
