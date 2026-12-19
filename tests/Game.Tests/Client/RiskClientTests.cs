using Game.Client.Core;
using Game.Client.Core.Risk;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Tests.Client;

/// <summary>T-1023's client side without the engine: the risk book holds only what the server said and forgets it; the words of the mode and the pouch.</summary>
public sealed class RiskClientTests
{
    private static readonly RiskModeRecord Overtime = new("risk_mode.overtime", "Overtime", "More drops.", "You may lose it.", "Unbanked OT loot");

    private static RiskMessage Message(string? on, long cooldownMs = 0, string? notice = null, string? reason = null, params RiskPouchRecord[] pouch) =>
        new([Overtime], on, cooldownMs, 20, pouch, notice, reason);

    [Fact]
    public void The_book_shows_what_the_server_sent_counts_the_wait_from_the_servers_number_and_forgets_it_all()
    {
        var book = new RiskBook();
        (book.Modes.Count, book.On, book.Shown, book.Pouch.Count, book.CooldownLeft(5)).ShouldBe((0, null, null, 0, 0d));

        book.Apply(Message(null), 100);
        (book.On, book.Shown, book.PouchSlots).ShouldBe((null, Overtime, 20));

        var version = book.Version;
        book.Apply(Message(Overtime.Id, 30_000, RiskNotices.On), 100);
        book.Version.ShouldBeGreaterThan(version);
        (book.On, book.Notice).ShouldBe((Overtime, RiskNotices.On));
        book.CooldownLeft(100).ShouldBe(30);
        book.CooldownLeft(112.5).ShouldBe(17.5);
        book.CooldownLeft(500).ShouldBe(0);

        book.Apply(Message(Overtime.Id, 0, RiskNotices.Pouched, null, new RiskPouchRecord("item.gel_glob", 3)), 140);
        book.Pouch.ShouldBe([new RiskPouchRecord("item.gel_glob", 3)]);

        book.Apply(Message("risk_mode.unknown_to_the_list"), 150);
        book.On.ShouldBeNull("a mode the list does not name is not shown as on");

        book.Clear();
        (book.Modes.Count, book.On, book.Pouch.Count, book.PouchSlots, book.Notice, book.CooldownLeft(0)).ShouldBe((0, null, 0, 0, null, 0d));
    }

    [Fact]
    public void Every_notice_and_every_reason_has_words_and_the_pouch_says_what_happens_to_it()
    {
        foreach (var notice in RiskNotices.All.Ordered)
        {
            var words = UiText.RiskNotice(notice, null, Overtime);
            if (notice == RiskNotices.Pouched) words.ShouldBeEmpty("a pick-up needs no line: the pouch's count moves");
            else words.ShouldNotBeNullOrWhiteSpace(notice);
        }
        UiText.RiskNotice(RiskNotices.Lost, null, Overtime).ShouldBe("You died. Unbanked OT loot is lost.");
        UiText.RiskNotice(RiskNotices.BankRefused, ItemReasons.TooHeavy, Overtime).ShouldNotBe(UiText.RiskNotice(RiskNotices.BankRefused, ItemReasons.InventoryFull, Overtime));
        UiText.RiskNotice(RiskNotices.On, null, null).ShouldNotBeNullOrWhiteSpace("a notice before the modes are known still has words");

        var fallback = UiText.RiskRefused("something_new");
        foreach (var reason in RiskReasons.All.Ordered.Where(r => r != RiskReasons.UnknownMode)) UiText.RiskRefused(reason).ShouldNotBe(fallback, reason);
        UiText.ItemRefused(ItemReasons.PouchFull).ShouldNotBeNullOrWhiteSpace();

        UiText.RiskPouchRule.ShouldContain("die");
        UiText.RiskPouchRule.ShouldContain("safe zone");
        UiText.RiskPouchTitle("Unbanked OT loot", 2, 20).ShouldBe("Unbanked OT loot (2/20)");
        UiText.RiskPouchLine("Coffee Grounds", 8).ShouldBe("Coffee Grounds x8");
        UiText.RiskAsk("Overtime").ShouldBe("Switch Overtime on?");
        UiText.RiskWait(0).ShouldBe("Wait 1 s");
    }
}
