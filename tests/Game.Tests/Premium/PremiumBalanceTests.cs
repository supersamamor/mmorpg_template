using Game.Shared.Premium;
using Game.Shared.Vocabulary;

namespace Game.Tests.Premium;

/// <summary>T-1053: the premium balance's own rules (ADR-008 R11, R13, R17), which both stores follow: grants by part, spends earned first, revokes paid first down to zero, never negative.</summary>
public class PremiumBalanceTests
{
    [Fact]
    public void A_grant_adds_to_the_paid_or_the_earned_part()
    {
        PremiumBalance.Zero.TryGrant(100, paid: true, out var paid).ShouldBeTrue();
        (paid.Paid, paid.Earned, paid.Total).ShouldBe((100L, 0L, 100L));
        paid.TryGrant(30, paid: false, out var both).ShouldBeTrue();
        (both.Paid, both.Earned, both.Total).ShouldBe((100L, 30L, 130L));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(PremiumBalance.MaxChange + 1)]
    public void An_amount_out_of_range_changes_nothing(long amount)
    {
        var balance = new PremiumBalance(10, 10);
        balance.TryGrant(amount, true, out var granted).ShouldBeFalse();
        granted.ShouldBe(balance);
        balance.TrySpend(amount, out _, out var spent).ShouldBeFalse();
        spent.ShouldBe(balance);
        Should.Throw<ArgumentOutOfRangeException>(() => balance.Revoke(amount));
    }

    [Fact]
    public void A_grant_past_the_most_an_account_holds_is_refused()
    {
        var full = new PremiumBalance(PremiumBalance.MaxBalance - 5, 0);
        full.TryGrant(5, false, out var exactly).ShouldBeTrue();
        exactly.Total.ShouldBe(PremiumBalance.MaxBalance);
        exactly.TryGrant(1, false, out var over).ShouldBeFalse();
        over.ShouldBe(exactly);
    }

    [Fact]
    public void A_spend_takes_earned_currency_first_then_paid()
    {
        var balance = new PremiumBalance(paid: 100, earned: 30);
        balance.TrySpend(20, out var small, out var after).ShouldBeTrue();
        (small.Paid, small.Earned, after.Paid, after.Earned).ShouldBe((0L, 20L, 100L, 10L));
        after.TrySpend(50, out var big, out var last).ShouldBeTrue();
        (big.Paid, big.Earned, last.Paid, last.Earned).ShouldBe((40L, 10L, 60L, 0L));
    }

    [Fact]
    public void A_spend_never_takes_the_balance_below_zero()
    {
        var balance = new PremiumBalance(5, 5);
        balance.TrySpend(11, out var taken, out var after).ShouldBeFalse();
        (taken.Total, after).ShouldBe((0L, balance));
        balance.TrySpend(10, out _, out var empty).ShouldBeTrue();
        empty.ShouldBe(PremiumBalance.Zero);
    }

    [Fact]
    public void A_revoke_takes_paid_first_then_earned_down_to_zero_and_says_what_it_could_not_take()
    {
        var revoked = new PremiumBalance(paid: 20, earned: 15).Revoke(50);
        (revoked.Taken.Paid, revoked.Taken.Earned, revoked.Unrecovered, revoked.After).ShouldBe((20L, 15L, 15L, PremiumBalance.Zero));
        var partial = new PremiumBalance(paid: 20, earned: 15).Revoke(25);
        (partial.Taken.Paid, partial.Taken.Earned, partial.Unrecovered, partial.After.Paid, partial.After.Earned).ShouldBe((20L, 5L, 0L, 0L, 10L));
    }

    [Fact]
    public void A_negative_part_cannot_be_made() =>
        Should.Throw<ArgumentOutOfRangeException>(() => new PremiumBalance(-1, 0));

    [Fact]
    public void Each_reason_has_its_kind_and_only_a_store_order_is_paid()
    {
        PremiumReasons.All.Ordered.Select(PremiumReasons.KindOf).ShouldBe(["grant", "grant", "grant", "grant", "revoke", "revoke", "spend"]);
        PremiumReasons.KindOf("currency").ShouldBeNull();
        PremiumReasons.All.Ordered.Where(PremiumReasons.IsPaid).ShouldBe([PremiumReasons.StoreOrder]);
    }
}
