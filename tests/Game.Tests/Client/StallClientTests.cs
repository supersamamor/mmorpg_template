using Game.Client.Core;
using Game.Client.Core.Vending;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Tests.Client;

/// <summary>
/// T-1024's client side without the engine: the stall book holds what the server said, the list being put together and nothing else; it sends what was typed and
/// decides nothing; every notice, end and reason has words.
/// </summary>
public sealed class StallClientTests
{
    private static readonly StallRulesRecord Rules = new(10, 12, 1_000_000, 5_000_000, 100, 5, 28_800);

    private static StallMessage Own(bool open, long proceeds = 0, string? notice = null, string? reason = null, long amount = 0, long id = 7) =>
        new(open, open ? id : 0, open ? StallSigns.Gear : null, open ? [new StallItemRecord(17, "item.iron_blade", 1, 900)] : [], proceeds, Rules, notice, reason, amount);

    [Fact]
    public void The_book_holds_what_the_server_said_and_asks_for_the_window_when_something_opens()
    {
        var book = new StallBook();
        (book.Own, book.Shown, book.IsOpen, book.SettingUp, book.Sign).ShouldBe((null, null, false, false, StallSigns.General));

        book.Apply(Own(false));
        var asked = book.Asked;
        (book.IsOpen, book.Own!.Rules).ShouldBe((false, Rules));
        book.Asked.ShouldBe(asked, "the rules alone open nothing");

        book.BeginSetup();
        (book.SettingUp, book.Asked).ShouldBe((true, asked + 1));
        book.Apply(Own(true, notice: StallNotices.Opened, amount: 100));
        (book.IsOpen, book.SettingUp, book.Asked).ShouldBe((true, false, asked + 2));
        book.Apply(Own(true, proceeds: 855, notice: StallNotices.Sold, amount: 855));
        book.Asked.ShouldBe(asked + 2, "a sale does not pop the window up again");
        book.Own!.Proceeds.ShouldBe(855);
        book.BeginSetup();
        book.SettingUp.ShouldBeFalse("a stall is open: there is nothing to set up");
        book.Ask();
        book.Asked.ShouldBe(asked + 4);
        book.Apply(Own(false, notice: StallNotices.Closed, reason: StallEnds.Closed, amount: 855));
        book.IsOpen.ShouldBeFalse();

        var shown = new StallShownMessage(42, "Ada", 7, StallSigns.Supplies, [new StallItemRecord(21, "item.healing_draught", 2, 40)]);
        book.Apply(shown);
        (book.Shown, book.Asked).ShouldBe((shown, asked + 5));
        book.Apply(shown with { Items = [new StallItemRecord(21, "item.healing_draught", 1, 40)] });
        book.Asked.ShouldBe(asked + 5, "the same stall shown again (after a purchase) asks for nothing new");
        book.Apply(shown with { Stall = 8 });
        book.Asked.ShouldBe(asked + 6, "another stall does");
        book.Dismiss();
        (book.Shown, book.SettingUp).ShouldBe((null, false));

        book.Clear();
        (book.Own, book.Shown, book.IsOpen, book.SettingUp, book.Sign, book.DraftCount).ShouldBe((null, null, false, false, StallSigns.General, 0));
    }

    [Fact]
    public void The_list_being_put_together_sends_what_was_typed_for_entries_still_carried_and_nothing_else()
    {
        var book = new StallBook();
        var bag = new[]
        {
            new InventoryEntryRecord(1, "item.bone_dirk", 1, "weapon"),
            new InventoryEntryRecord(2, "item.healing_draught", 3),
            new InventoryEntryRecord(3, "item.iron_blade", 1),
        };
        book.Offers(bag).ShouldBeEmpty();
        book.SetQuantity(2, 5, carried: 3);
        book.QuantityOf(2).ShouldBe(3, "never more than is carried");
        book.Offers(bag).ShouldBeEmpty("no price yet");
        book.SetPrice(2, 40);
        book.SetQuantity(3, 1, 1);
        book.SetPrice(3, -5);
        book.PriceOf(3).ShouldBe(0);
        book.SetQuantity(1, 1, 1);
        book.SetPrice(1, 10);
        book.SetQuantity(99, 1, 1);
        book.SetPrice(99, 10);
        book.Offers(bag).ShouldBe([new StallOfferRecord(2, 3, 40)], "the worn entry, the one without a price and the one no longer in the bag are left out");
        book.DraftCount.ShouldBe(4);
        book.SetPrice(3, 999_999_999_999);
        book.Offers(bag).ShouldBe([new StallOfferRecord(2, 3, 40), new StallOfferRecord(3, 1, 999_999_999_999)], "the price is sent as typed: the server checks it");
        book.SetQuantity(2, -4, 3);
        book.Offers(bag).ShouldBe([new StallOfferRecord(3, 1, 999_999_999_999)]);
        // Fewer units in the bag than drafted: what is there is offered.
        book.SetQuantity(2, 3, 3);
        book.Offers([new InventoryEntryRecord(2, "item.healing_draught", 2)]).ShouldBe([new StallOfferRecord(2, 2, 40)]);

        var seen = new List<string>();
        for (var i = 0; i < StallSigns.All.Count; i++)
        {
            seen.Add(book.Sign);
            book.NextSign();
        }
        seen.ShouldBe(StallSigns.All.Ordered, "the sign goes round the closed list");
        book.Sign.ShouldBe(StallSigns.General);
        // An open stall ends the draft.
        book.Apply(Own(true));
        book.DraftCount.ShouldBe(0);
    }

    [Fact]
    public void Every_sign_notice_end_and_reason_has_words()
    {
        StallSigns.All.Ordered.Select(UiText.StallSign).Distinct().Count().ShouldBe(StallSigns.All.Count);
        foreach (var sign in StallSigns.All.Ordered) UiText.StallSign(sign).Length.ShouldBeInRange(1, 12, "it is drawn over a stall");
        UiText.StallSign(null).ShouldBe(UiText.StallSign(StallSigns.General));
        UiText.StallSign("Buy gold at example dot com").ShouldBe(UiText.StallSign(StallSigns.General), "a sign the client does not know is drawn as the default, never as it came");

        foreach (var notice in StallNotices.All.Ordered) UiText.StallNotice(notice, StallEnds.Closed, 38, "pesos").ShouldNotBeNullOrWhiteSpace(notice);
        UiText.StallNotice(StallNotices.Sold, null, 38, "pesos").ShouldBe("Sold! 38 pesos held at your stall.");
        UiText.StallNotice(StallNotices.Collected, null, 38, "pesos").ShouldBe("Collected 38 pesos from your stall.");
        UiText.StallNotice(StallNotices.Closed, StallEnds.Expired, 95, "pesos").ShouldBe("Your stall closed: its shift without you was over. Collected 95 pesos.");
        UiText.StallNotice(StallNotices.Closed, StallEnds.Closed, 0, "pesos").ShouldBe("Your stall is closed.");
        UiText.StallNotice("something_new", null, 0, "pesos").ShouldBeEmpty();
        var ends = StallEnds.All.Ordered.Select(UiText.StallEnded).ToList();
        ends.Distinct().Count().ShouldBe(ends.Count);

        var fallback = UiText.StallRefused("something_new");
        foreach (var reason in StallReasons.All.Ordered) UiText.StallRefused(reason).ShouldNotBe(fallback, reason);
        UiText.ItemRefused(ItemReasons.StallOpen).ShouldNotBeNullOrWhiteSpace();

        UiText.StallRules(Rules, "pesos").ShouldBe("Fee 100 pesos · tax 5% of each sale · up to 12 items, 1000000 each at most · stays open 8 h after you log out");
        UiText.StallTitle("Ada", StallSigns.Gear).ShouldBe("Ada's stall (Gear)");
        UiText.StallLine("Iron Blade +4 [1]", 900).ShouldBe("Iron Blade +4 [1] · 900 each");
        UiText.StallHeld(855, "pesos").ShouldBe("Held for you: 855 pesos");
        UiText.StallListed(3, 12).ShouldBe("3 / 12 listed");
        UiText.StallSignButton(StallSigns.Cards).ShouldBe("Sign: Cards");
    }

    [Fact]
    public void A_refused_stall_intent_is_said_on_the_flash_line()
    {
        var ui = new UiState(new ClientConfig(), ClientBundleFixture.Bundle());
        foreach (var intent in new[] { MessageTypes.StallOpen, MessageTypes.StallClose, MessageTypes.StallView, MessageTypes.StallBuy })
        {
            ui.OnRejected(new RejectedMessage(intent, StallReasons.TooFar, null, 42), 1);
            ui.Flash.ShouldBe(UiText.StallRefused(StallReasons.TooFar), intent);
            ui.OnRejected(new RejectedMessage(intent, StallReasons.CannotAfford, null, 42, 17), 2);
            ui.Flash.ShouldBe(UiText.StallRefused(StallReasons.CannotAfford));
        }
    }
}
