using Game.Client.Core;
using Game.Client.Core.Duo;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Tests.Client;

/// <summary>
/// T-1019's client side without the engine: the duo book holds only what the server said, the card being edited moves through the server's choices and never past
/// its limits, an ask is shown until answered or over, cooldowns count down from the server's number, and the words: plain, and none of them romantic.
/// </summary>
public sealed class DuoClientTests
{
    private static readonly DuoOptionRecord[] Playstyles = [new("playstyle.chill", "Chill lang"), new("playstyle.grind", "Grind mode")];
    private static readonly DuoOptionRecord[] Voices = [new("voice.yes", "Yes")];
    private static readonly DuoOptionRecord[] Tags = [new("dept.it", "IT"), new("dept.hr", "HR"), new("dept.qa", "QA")];

    private static DuoProfileMessage Profile(DuoCardRecord? card = null) => new(Playstyles, [], Voices, Tags, 2, card ?? new DuoCardRecord(null, null, null, [], false));

    private static DuoMessage Bond(long teleportMs = 0, long rebondMs = 0, bool bonded = true) =>
        new(bonded ? new DuoPartnerRecord("Bo", 43, true, "map.plaza", false) : null, 120, bonded ? 2 : 0, "Lunch Buddies", 100, 300, 14, 60, true,
            [new DuoUnlockRecord(DuoUnlocks.ExpStatus, "Tandem", 2, true, 0), new DuoUnlockRecord(DuoUnlocks.Teleport, "Sabay Uwi", 3, false, teleportMs)], rebondMs);

    [Fact]
    public void The_card_being_edited_moves_through_the_servers_choices_and_back_to_not_said()
    {
        var duo = new DuoBook();
        duo.HasProfile.ShouldBeFalse();
        duo.NextPlaystyle();
        duo.DraftPlaystyle.ShouldBeNull("no options yet: nothing to pick");

        duo.Apply(Profile());
        (duo.HasProfile, duo.DraftChanged, duo.MaxTags).ShouldBe((true, false, 2));
        duo.NextPlaystyle();
        duo.DraftPlaystyle.ShouldBe("playstyle.chill");
        duo.NextPlaystyle();
        duo.DraftPlaystyle.ShouldBe("playstyle.grind");
        duo.NextPlaystyle();
        duo.DraftPlaystyle.ShouldBeNull("after the last choice: not said");
        duo.NextShift();
        duo.DraftShift.ShouldBeNull("a field the content gives no choices for stays not said");
        duo.NextVoice();
        duo.ToggleLooking();
        (duo.DraftVoice, duo.DraftLooking, duo.DraftChanged).ShouldBe(("voice.yes", true, true));
        duo.Card.Looking.ShouldBeFalse("the card is the server's until it answers");
    }

    [Fact]
    public void Tags_toggle_and_a_full_card_takes_no_more()
    {
        var duo = new DuoBook();
        duo.Apply(Profile());
        duo.ToggleTag("dept.it");
        duo.ToggleTag("dept.qa");
        duo.ToggleTag("dept.hr");   // max_tags is 2
        duo.Draft.Tags.ShouldBe(["dept.it", "dept.qa"]);
        (duo.HasDraftTag("dept.hr"), duo.HasDraftTag("dept.qa")).ShouldBe((false, true));
        duo.ToggleTag("dept.it");
        duo.ToggleTag("dept.hr");
        duo.Draft.Tags.ShouldBe(["dept.qa", "dept.hr"]);
    }

    [Fact]
    public void The_servers_answer_replaces_the_card_and_the_draft_starts_from_it()
    {
        var duo = new DuoBook();
        duo.Apply(Profile());
        duo.NextPlaystyle();
        duo.ToggleTag("dept.qa");
        var stored = new DuoCardRecord("playstyle.chill", null, null, ["dept.qa"], false);
        duo.Apply(Profile(stored));
        (duo.Card, duo.DraftChanged, duo.DraftPlaystyle).ShouldBe((stored, false, "playstyle.chill"));
        duo.ToggleTag("dept.qa");
        duo.DraftChanged.ShouldBeTrue();
        duo.ResetDraft();
        (duo.DraftChanged, duo.HasDraftTag("dept.qa")).ShouldBe((false, true));
        DuoBook.NameOf(duo.Playstyles, "playstyle.chill").ShouldBe("Chill lang");
        DuoBook.NameOf(duo.Playstyles, "playstyle.retired").ShouldBeNull();
        DuoBook.NameOf(duo.Playstyles, null).ShouldBeNull();
    }

    [Fact]
    public void The_bond_and_its_cooldowns_are_the_servers_and_count_down_from_their_arrival()
    {
        var duo = new DuoBook();
        duo.Bonded.ShouldBeFalse();
        duo.CooldownLeft(DuoUnlocks.Teleport, 5).ShouldBe(0);

        duo.Apply(Bond(teleportMs: 90_000), wallNow: 1000);
        (duo.Bonded, duo.State!.Partner!.Name, duo.State.Affinity).ShouldBe((true, "Bo", 120L));
        duo.CooldownLeft(DuoUnlocks.Teleport, 1000).ShouldBe(90);
        duo.CooldownLeft(DuoUnlocks.Teleport, 1030).ShouldBe(60);
        duo.CooldownLeft(DuoUnlocks.Teleport, 2000).ShouldBe(0);
        duo.CooldownLeft(DuoUnlocks.Revive, 1000).ShouldBe(0, "not listed: nothing to wait for");

        duo.Apply(Bond(rebondMs: 3_600_000, bonded: false), wallNow: 2000);
        (duo.Bonded, duo.RebondLeft(2000), duo.RebondLeft(2600), duo.RebondLeft(9000)).ShouldBe((false, 3600d, 3000d, 0d));
    }

    [Fact]
    public void An_ask_is_shown_until_answered_refused_bonded_or_past_its_end()
    {
        var duo = new DuoBook();
        duo.Apply(new DuoAskedMessage(42, "Ada", 30), 100);
        duo.Ask.ShouldBe(new DuoAskView(42, "Ada", 130));
        duo.Expire(129.9);
        duo.Ask.ShouldNotBeNull();
        duo.Expire(130);
        duo.Ask.ShouldBeNull();

        duo.Apply(new DuoAskedMessage(42, "Ada", 30), 200);
        duo.Apply(new DuoNoticeMessage(DuoNotices.Expired, "Ada"));
        duo.Ask.ShouldBeNull();
        duo.Notice.ShouldBe(UiText.DuoNotice(DuoNotices.Expired, "Ada"));

        duo.Apply(new DuoAskedMessage(42, "Ada", 30), 300);
        duo.Apply(new DuoRefusedMessage(MessageTypes.DuoAnswer, DuoReasons.NoAsk));
        duo.Ask.ShouldBeNull();

        duo.Apply(new DuoAskedMessage(42, "Ada", 30), 400);
        duo.Apply(new DuoNoticeMessage(DuoNotices.Bonded, "Ada"));
        duo.Ask.ShouldBeNull();

        duo.Apply(new DuoAskedMessage(42, "Ada", 30), 500);
        duo.Apply(Profile());
        duo.Apply(Bond(), 500);
        duo.Apply(new DuoListMessage(0, false, [new DuoListEntryRecord(43, "Bo", new DuoCardRecord(null, null, null, [], true))]));
        var version = duo.Version;
        duo.Clear();
        (duo.Ask, duo.Bonded, duo.HasProfile, duo.List, duo.State, duo.Playstyles.Count).ShouldBe((null, false, false, null, null, 0));
        duo.Version.ShouldBeGreaterThan(version);
    }

    [Fact]
    public void The_words_say_what_the_server_said()
    {
        UiText.DuoNotice(DuoNotices.Bonded, "Bo").ShouldBe("You and Bo are a duo now.");
        UiText.DuoNotice(DuoNotices.Broken, "Bo").ShouldBe("Your bond with Bo is over.");
        UiText.DuoNotice(DuoNotices.LevelUp, "Carpool Crew").ShouldBe("Your bond is now Carpool Crew.");
        UiText.DuoRefused(MessageTypes.DuoAsk, DuoReasons.Cooldown, 90, "Bo").ShouldContain("team up again in");
        UiText.DuoRefused(MessageTypes.DuoTeleport, DuoReasons.UnreachedMap, null, null).ShouldBe("You have not been to that map yet.");
        UiText.DuoRefused(MessageTypes.DuoCheckIn, DuoReasons.Dead, null, null).ShouldNotBe(UiText.DuoRefused(MessageTypes.DuoTeleport, DuoReasons.Dead, null, null));
        UiText.DuoPartner("Bo", "Lunch Buddies", 2).ShouldBe("Bo: Lunch Buddies (level 2)");
        UiText.DuoWhere(true, false, "Makati Plaza", false).ShouldBe("Makati Plaza");
        UiText.DuoWhere(true, true, "Makati Plaza", true).ShouldBe("Fallen, on this map");
        UiText.DuoWhere(false, false, null, false).ShouldBe("Not playing now");
        UiText.DuoAffinity(120, 300).ShouldBe("Affinity 120 / 300");
        UiText.DuoAffinity(700, null).ShouldBe("Affinity 700 (top level)");
        UiText.DuoToday(14, 60, true).ShouldBe("Today 14 / 60. Checked in.");
        UiText.DuoField(UiText.DuoPlaystyle, null).ShouldBe("Playstyle: not said");
        UiText.DuoTag("IT", true).ShouldBe("[x] IT", "a text mark, never colour alone");
        UiText.DuoLooking(false).ShouldBe("Looking for Duo: Off");
        UiText.DuoCardLine("Chill lang", null, "Sometimes", ["IT", "HR"]).ShouldBe("Chill lang · Voice: Sometimes · IT, HR");
        UiText.DuoCardLine(null, null, null, []).ShouldBe("Card not filled in");
        UiText.DuoRebond(0).ShouldBe(string.Empty);
        UiText.DuoRebond(3000).ShouldBe("You can team up again in 50m.");
        UiText.QuestObjective(QuestObjectiveTypes.DuoCheckIn, string.Empty, 0, 1).ShouldBe("Check in with your duo");
    }

    [Fact]
    public void Every_reason_and_notice_has_words_of_its_own_and_none_is_romantic()
    {
        var words = new List<string>();
        foreach (var reason in DuoReasons.All.Ordered)
            if (reason != DuoReasons.Unavailable) UiText.DuoRefused(MessageTypes.DuoAsk, reason, null, "Bo").ShouldNotBe(UiText.DuoRefused(MessageTypes.DuoAsk, "newer", null, "Bo"), reason);
        foreach (var reason in DuoReasons.All.Ordered) words.Add(UiText.DuoRefused(MessageTypes.DuoAsk, reason, 5, "Bo"));
        foreach (var notice in DuoNotices.All.Ordered)
        {
            UiText.DuoNotice(notice, "Bo").ShouldNotBe(UiText.DuoNotice("newer", "Bo"), notice);
            words.Add(UiText.DuoNotice(notice, "Bo"));
        }
        words.AddRange([UiText.Duo, UiText.DuoNone, UiText.DuoAsk, UiText.DuoAccept, UiText.DuoBreak, UiText.DuoBreakConfirm("Bo"), UiText.DuoAsked("Bo", 5), UiText.DuoListEmpty,
            UiText.DuoUnlockAbout(DuoUnlocks.ExpStatus), UiText.DuoUnlockAbout(DuoUnlocks.Teleport), UiText.DuoUnlockAbout(DuoUnlocks.Revive)]);
        var duoContent = World.TestGrids.SampleContent.Balance.Duo;
        words.AddRange(duoContent.Levels.Select(l => l.Name));
        words.AddRange(duoContent.Playstyles.Concat(duoContent.Shifts).Concat(duoContent.Voices).Concat(duoContent.Tags).Select(o => o.Name));
        words.Add(duoContent.Teleport!.Name);
        foreach (var text in words)
            foreach (var word in new[] { "love", "romance", "romantic", "date", "dating", "couple", "sweetheart", "crush", "marry", "wedding", "partner in life", "heart" })
                text.ToLowerInvariant().Split(' ', '.', ',', '?', ':').ShouldNotContain(word, text);
    }
}
