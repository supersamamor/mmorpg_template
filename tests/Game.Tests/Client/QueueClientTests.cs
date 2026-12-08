using Game.Client.Core;
using Game.Client.Core.DungeonQueue;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Tests.Client;

/// <summary>T-1021's client side without the engine: the queue book holds only what the server said and forgets it; the words of the queue.</summary>
public sealed class QueueClientTests
{
    private static QueueMessage Message(string state, long waited = 0, QueueBonusRecord? bonus = null, string? role = JobRoles.Tank) =>
        new(state, role, waited, [new QueueDungeonRecord("map.a", "A", [new QueueSlotRecord(JobRoles.Tank, 1), new QueueSlotRecord(QueueSlotRoles.Any, 3)], 10, 0, [JobRoles.Tank], state != QueueStates.Idle, null)],
            new QueueBonusRecord("Hazard Pay", "More pay."), bonus);

    [Fact]
    public void The_book_shows_what_the_server_sent_and_counts_the_wait_from_the_servers_number()
    {
        var book = new QueueBook();
        (book.Known, book.Queued, book.Role).ShouldBe((false, false, null));
        book.Apply(Message(QueueStates.Queued, waited: 12), 100);
        (book.Known, book.Queued, book.State, book.Role).ShouldBe((true, true, QueueStates.Queued, JobRoles.Tank));
        book.Waited(100).ShouldBe(12);
        book.Waited(130.5).ShouldBe(42.5);
        book.Dungeons.Single().Short.ShouldBe([JobRoles.Tank]);
        book.Offer!.Name.ShouldBe("Hazard Pay");
        book.Bonus.ShouldBeNull();

        book.Apply(Message(QueueStates.Idle, bonus: new QueueBonusRecord("Hazard Pay", null), role: null), 200);
        (book.Queued, book.Waited(900), book.Bonus!.Name).ShouldBe((false, 0d, "Hazard Pay"));
        book.Role.ShouldBe(JobRoles.Tank, "a message that does not say the role keeps the one known");

        var version = book.Version;
        book.Clear();
        (book.Known, book.Role, book.Dungeons.Count, book.Offer, book.Bonus, book.Match).ShouldBe((false, null, 0, null, null, null));
        book.Version.ShouldBeGreaterThan(version);
    }

    [Fact]
    public void A_found_group_is_shown_until_answered_refused_requeued_or_past_its_end()
    {
        var book = new QueueBook();
        book.Apply(Message(QueueStates.Matched), 100);
        book.Apply(new QueueMatchMessage("map.a", "A", 30, 5, true), 100);
        book.Match.ShouldBe(new QueueMatchView("map.a", "A", 130, 5, true));
        book.Expire(129.9);
        book.Match.ShouldNotBeNull();
        book.Expire(130);
        book.Match.ShouldBeNull();

        book.Apply(new QueueMatchMessage("map.a", "A", 30, 5, false), 200);
        book.Answered();
        book.Match.ShouldBeNull();

        book.Apply(new QueueMatchMessage("map.a", "A", 30, 5, false), 300);
        book.Apply(new QueueRefusedMessage(MessageTypes.QueueAnswer, QueueReasons.NoMatch));
        book.Match.ShouldBeNull();
        book.Notice.ShouldBe(UiText.QueueRefused(QueueReasons.NoMatch, null, null));

        book.Apply(new QueueMatchMessage("map.a", "A", 30, 5, false), 400);
        book.Apply(Message(QueueStates.Queued), 401);
        book.Match.ShouldBeNull("the group fell through: the state says queued again");
        var notices = book.NoticeVersion;
        book.Apply(new QueueNoticeMessage(QueueNotices.Requeued));
        (book.Notice, book.NoticeVersion).ShouldBe((UiText.QueueNotice(QueueNotices.Requeued, null), notices + 1));
    }

    [Fact]
    public void Every_term_has_words_of_its_own()
    {
        var fallbackNotice = UiText.QueueNotice("no_such_notice", null);
        QueueNotices.All.Ordered.Select(n => UiText.QueueNotice(n, "Hazard Pay")).ShouldAllBe(w => w.Length > 0 && w != fallbackNotice);
        QueueNotices.All.Ordered.Select(n => UiText.QueueNotice(n, null)).Distinct().Count().ShouldBe(QueueNotices.All.Count);
        var fallbackReason = UiText.QueueRefused("no_such_reason", null, null);
        foreach (var reason in QueueReasons.All.Ordered.Where(r => r != QueueReasons.Unavailable))
            UiText.QueueRefused(reason, 4, null).ShouldNotBe(fallbackReason, reason);
        UiText.QueueRefused(QueueReasons.Unavailable, null, null).ShouldBe(fallbackReason, "try again: the same words as for anything unknown");
        UiText.QueueRefused(QueueReasons.Level, null, "Bo").ShouldContain("Bo");
        UiText.QueueRefused(QueueReasons.LockedOut, null, "Bo").ShouldStartWith("Bo has");
        UiText.QueueRefused(QueueReasons.RateLimited, 4, null).ShouldContain("4");
        QueueSlotRoles.All.Ordered.Select(UiText.QueueRole).ShouldBe(["Tank", "Healer", "Damage", "Support", "Any"]);
        foreach (var reason in new[] { QueueReasons.Level, QueueReasons.LockedOut, QueueReasons.PartyTooLarge }) UiText.QueueClosed(reason).ShouldNotBe(UiText.QueueClosed("other"));
        foreach (var reason in InstanceReasons.All) UiText.InstanceRefused(reason).ShouldNotBeEmpty(reason);
    }

    [Fact]
    public void The_panels_lines_say_the_role_the_wait_the_group_and_the_short_roles_in_words()
    {
        UiText.QueueStatus(JobRoles.Healer, QueueStates.Queued, 83.9).ShouldBe("You queue as Healer. Waiting 1:23.");
        UiText.QueueStatus(JobRoles.Tank, QueueStates.Idle, 0).ShouldBe("You queue as Tank. Not queued.");
        UiText.QueueStatus(null, QueueStates.Matched, 5).ShouldBe("Group found.");
        UiText.QueueNeeds([new QueueSlotRecord(JobRoles.Tank, 1), new QueueSlotRecord(JobRoles.Healer, 1), new QueueSlotRecord(QueueSlotRoles.Any, 3)], 10, 0).ShouldBe("1 Tank, 1 Healer, 3 Any. Lv 10+");
        UiText.QueueNeeds([new QueueSlotRecord(QueueSlotRoles.Any, 2)], 10, 30).ShouldBe("2 Any. Lv 10-30");
        UiText.QueueShort([JobRoles.Tank, JobRoles.Healer], "Hazard Pay").ShouldBe("Hazard Pay now: Tank, Healer");
        UiText.QueueShort([], "Hazard Pay").ShouldBeEmpty();
        UiText.QueueShort([JobRoles.Tank], null).ShouldBeEmpty("no bonus in the game: no mark");
        UiText.QueueOffer("Hazard Pay", "More pay.").ShouldBe("Hazard Pay. More pay.");
        UiText.QueueMatch("After-Hours Floor", 30, "Hazard Pay").ShouldBe("Group found: After-Hours Floor. Hazard Pay is yours. Enter? 30 s");
        UiText.QueueMatch("After-Hours Floor", -1, null).ShouldBe("Group found: After-Hours Floor. Enter? 0 s");
    }
}
