using Game.Server.Chat;
using Game.Server.Duo;
using Game.Server.World;
using Game.Server.World.Duo;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Accounts;
using Game.Tests.Chat;
using Game.Tests.Party;
using Game.Tests.Server;

namespace Game.Tests.Duo;

/// <summary>A store that says it keeps no unsaved characters, as the database's does, over the memory one.</summary>
public sealed class SavedOnlyDuoStore(MemoryDuoStore inner) : IDuoStore
{
    public bool KeepsUnsavedCharacters => false;

    public Task<DuoStored> LoadAsync(Guid character, string name, CancellationToken cancellation) => inner.LoadAsync(character, name, cancellation);

    public Task<bool> SaveCardAsync(Guid character, DuoCardRecord card, DateTime now, CancellationToken cancellation) => inner.SaveCardAsync(character, card, now, cancellation);

    public Task<(string? Refusal, DuoBondRecord? Bond)> BondAsync(Guid asker, Guid asked, DateTime now, long rebondCooldownMs, CancellationToken cancellation) =>
        inner.BondAsync(asker, asked, now, rebondCooldownMs, cancellation);

    public Task<DuoBondRecord?> BreakAsync(Guid character, DateTime now, CancellationToken cancellation) => inner.BreakAsync(character, now, cancellation);

    public Task<DuoEarnResult?> EarnAsync(long bond, IReadOnlyList<DuoEarning> earnings, DuoBalanceDef rules, CancellationToken cancellation) =>
        inner.EarnAsync(bond, earnings, rules, cancellation);
}

/// <summary>
/// T-1019's duo service on its own, over the memory store: the card and its validation, the discover list's filters and pages, asking, answering and expiry, one
/// bond per character, blocks and the rate limits, affinity from what the tick earned (the daily cap, the game day's reset, a live event's bonus, the check-in),
/// level-ups and the roster the tick reads, what is queued for the tick, Break Bond by either side with the wait before the next, cooldowns told to the owner,
/// a bond and a card read again by a new process, a partner that was erased, and a character that never had any duo data.
/// </summary>
public sealed class DuoServiceTests
{
    private static readonly DuoBalanceDef Rules = DuoTestKit.Rules;

    private readonly FakePartyDirectory _directory = new();
    private readonly FakeTime _time = new() { Now = new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero) };
    private readonly ListLog _log = new();
    private readonly DuoRoster _roster = new();
    private readonly MemoryDuoStore _store = new();
    private readonly ManualClock _clock = new() { NowMilliseconds = 1_000_000 };
    private readonly List<IIntent> _queued = new();
    private long _day = 500;

    private DuoService New(DuoOptions? options = null, IDuoStore? store = null, DuoRoster? roster = null) =>
        new(DuoTestKit.Content, options ?? new DuoOptions { IntentsPerMinute = 6000, IntentBurst = 1000, LooksPerMinute = 6000, LookBurst = 1000 }, store ?? _store, roster ?? _roster, _directory,
            intent =>
            {
                _queued.Add(intent);
                return true;
            }, _clock, () => _day, _time, _log);

    private static ListSink Sink(ChatPeer peer) => (ListSink)peer.Sink;

    private static T Last<T>(ChatPeer peer) where T : ServerMessage => Sink(peer).Messages.OfType<T>().Last();

    private static int Count<T>(ChatPeer peer) where T : ServerMessage => Sink(peer).Messages.OfType<T>().Count();

    private static DuoRefusedMessage Refusal(ChatPeer peer) => Last<DuoRefusedMessage>(peer);

    private static IEnumerable<string> Notices(ChatPeer peer) => Sink(peer).Messages.OfType<DuoNoticeMessage>().Select(n => n.Notice);

    private static Task Send(DuoService duo, ChatPeer from, ClientMessage message) => duo.HandleAsync(from, message, CancellationToken.None);

    private static Task Pulse(DuoService duo) => duo.PulseAsync(CancellationToken.None);

    private async Task<ChatPeer> Enter(DuoService duo, long entity, string name, string map = "map.meadow")
    {
        var peer = _directory.Add(entity, name, map);
        await duo.WelcomeAsync(peer.Character, CancellationToken.None);
        return peer;
    }

    /// <summary>Ada asks, Bo accepts: a bond of level 1.</summary>
    private async Task<(DuoService Duo, ChatPeer Ada, ChatPeer Bo)> Two(DuoService? service = null)
    {
        var duo = service ?? New();
        var ada = await Enter(duo, 1, "Ada");
        var bo = await Enter(duo, 2, "Bo");
        await Send(duo, ada, new DuoAskMessage("Bo", null));
        await Send(duo, bo, new DuoAnswerMessage(true));
        Last<DuoMessage>(ada).Partner.ShouldNotBeNull();
        return (duo, ada, bo);
    }

    private long BondOf(ChatPeer peer) => _roster.Of(peer.Character)!.Bond;

    // ---- the welcome and the card ----

    [Fact]
    public async Task A_character_without_any_duo_data_is_told_the_options_an_empty_card_and_no_bond()
    {
        var duo = New();
        var ada = await Enter(duo, 1, "Ada");

        var profile = Last<DuoProfileMessage>(ada);
        profile.Playstyles.ShouldBe([new DuoOptionRecord("playstyle.chill", "Chill"), new DuoOptionRecord("playstyle.grind", "Grind")]);
        (profile.Shifts.Count, profile.Voices.Count, profile.Tags.Count, profile.MaxTags).ShouldBe((2, 2, 3, 2));
        (profile.Card.Playstyle, profile.Card.Looking, profile.Card.Tags.Count).ShouldBe((null, false, 0));

        var state = Last<DuoMessage>(ada);
        (state.Partner, state.Level, state.Affinity, state.Cap, state.RebondMs).ShouldBe((null, 0, 0L, 15, 0L));
        state.Unlocks.ShouldBe(
        [
            new DuoUnlockRecord(DuoUnlocks.ExpStatus, "Tandem", 2, false, 0), new DuoUnlockRecord(DuoUnlocks.Teleport, "Ride", 3, false, 0),
            new DuoUnlockRecord(DuoUnlocks.Revive, "Duo Revive", 4, false, 0),
        ]);
        _roster.Of(ada.Character).ShouldBeNull();
        _roster.Any.ShouldBeFalse();
    }

    [Fact]
    public async Task A_card_of_listed_options_is_stored_and_sent_back_and_an_unknown_option_is_refused()
    {
        var duo = New();
        var ada = await Enter(duo, 1, "Ada");

        await Send(duo, ada, new DuoCardMessage(DuoTestKit.Card("playstyle.grind", "shift.night", "voice.yes", true, "dept.c", "dept.a")));
        var card = Last<DuoProfileMessage>(ada).Card;
        (card.Playstyle, card.Shift, card.Voice, card.Looking).ShouldBe(("playstyle.grind", "shift.night", "voice.yes", true));
        card.Tags.ShouldBe(["dept.a", "dept.c"], "kept in the content's order");
        Notices(ada).Last().ShouldBe(DuoNotices.CardSaved);

        foreach (var bad in new[]
                 {
                     DuoTestKit.Card("playstyle.hacker"), DuoTestKit.Card(shift: "DM me: 0917 555 0100"), DuoTestKit.Card(voice: "shift.day"), DuoTestKit.Card(tags: ["dept.a", "dept.b", "dept.c"]),
                     DuoTestKit.Card(tags: ["dept.a", "dept.a"]), DuoTestKit.Card(tags: ["dept.nope"]),
                 })
        {
            await Send(duo, ada, new DuoCardMessage(bad));
            (Refusal(ada).Intent, Refusal(ada).Reason).ShouldBe((MessageTypes.DuoCard, DuoReasons.InvalidCard));
        }
        Count<DuoProfileMessage>(ada).ShouldBe(2, "the welcome's and the stored card's: a refused card changes nothing");
        (await _store.LoadAsync(ada.CharacterId!.Value, "Ada", CancellationToken.None)).Card.ShouldBe(card);
    }

    // ---- the discover list ----

    [Fact]
    public async Task The_discover_list_shows_who_is_looking_plays_has_no_bond_and_is_not_blocked_either_way()
    {
        var duo = New();
        var me = await Enter(duo, 1, "Me");
        var looking = await Enter(duo, 2, "Looking");
        var quiet = await Enter(duo, 3, "Quiet");
        var blockedByMe = await Enter(duo, 4, "BlockedByMe");
        var blocksMe = await Enter(duo, 5, "BlocksMe");
        var away = await Enter(duo, 6, "Away");
        var bondedA = await Enter(duo, 7, "BondedA");
        var bondedB = await Enter(duo, 8, "BondedB");
        foreach (var peer in new[] { me, looking, blockedByMe, blocksMe, away, bondedA, bondedB })
            await Send(duo, peer, new DuoCardMessage(DuoTestKit.Card("playstyle.chill", looking: true, tags: ["dept.b"])));
        await Send(duo, quiet, new DuoCardMessage(DuoTestKit.Card("playstyle.grind")));   // a card, but not looking
        _directory.BlockList.Add((me.Character, blockedByMe.Character));
        _directory.BlockList.Add((blocksMe.Character, me.Character));
        _directory.Drop(away);   // in its grace period: not playing
        await Send(duo, bondedA, new DuoAskMessage("BondedB", null));
        await Send(duo, bondedB, new DuoAnswerMessage(true));

        await Send(duo, me, new DuoDiscoverMessage(0));
        var list = Last<DuoListMessage>(me);
        (list.Page, list.More).ShouldBe((0, false));
        list.Entries.ShouldHaveSingleItem();
        var entry = list.Entries[0];
        (entry.Id, entry.Name, entry.Card.Playstyle).ShouldBe((2L, "Looking", "playstyle.chill"));
        entry.Card.Tags.ShouldBe(["dept.b"]);

        await Send(duo, blockedByMe, new DuoDiscoverMessage(0));
        Last<DuoListMessage>(blockedByMe).Entries.Select(e => e.Name).ShouldBe(["BlocksMe", "Looking"], "by name; neither side of a block sees the other");
    }

    [Fact]
    public async Task The_discover_list_comes_in_pages_and_has_a_rate_bucket_of_its_own()
    {
        var duo = New(new DuoOptions { IntentsPerMinute = 6000, IntentBurst = 1000, LooksPerMinute = 60, LookBurst = 3 });
        var me = await Enter(duo, 1, "Me");
        foreach (var (id, name) in new[] { (2L, "delta"), (3L, "Alpha"), (4L, "charlie"), (5L, "Bravo"), (6L, "echo") })
            await Send(duo, await Enter(duo, id, name), new DuoCardMessage(DuoTestKit.Card(looking: true)));

        await Send(duo, me, new DuoDiscoverMessage(0));
        var first = Last<DuoListMessage>(me);
        (first.Page, first.More).ShouldBe((0, true));
        first.Entries.Select(e => e.Name).ShouldBe(["Alpha", "Bravo"], "discover_page_size is 2; names sort without regard to case");
        await Send(duo, me, new DuoDiscoverMessage(2));
        Last<DuoListMessage>(me).Entries.Select(e => e.Name).ShouldBe(["echo"]);
        Last<DuoListMessage>(me).More.ShouldBeFalse();
        await Send(duo, me, new DuoDiscoverMessage(99));
        (Last<DuoListMessage>(me).Page, Last<DuoListMessage>(me).Entries.Count).ShouldBe((2, 1), "a page past the end is the last one");

        await Send(duo, me, new DuoDiscoverMessage(0));   // the fourth look at once: the bucket holds three
        (Refusal(me).Intent, Refusal(me).Reason, Refusal(me).RetryAfterSeconds).ShouldBe((MessageTypes.DuoDiscover, DuoReasons.RateLimited, 1L));
        await Send(duo, me, new DuoCardMessage(DuoTestKit.Card(looking: true)));
        Notices(me).Last().ShouldBe(DuoNotices.CardSaved, "the other duo messages have their own bucket");
        _time.Now += TimeSpan.FromSeconds(1);
        await Send(duo, me, new DuoDiscoverMessage(0));
        Count<DuoListMessage>(me).ShouldBe(4);
    }

    // ---- asking and answering ----

    [Fact]
    public async Task An_ask_by_name_is_seen_by_the_asked_and_accepting_bonds_the_two()
    {
        var duo = New();
        var ada = await Enter(duo, 1, "Ada");
        var bo = await Enter(duo, 2, "Bo");

        await Send(duo, ada, new DuoAskMessage("  bO ", null));   // names compare as names do
        var asked = Last<DuoAskedMessage>(bo);
        (asked.From, asked.Name, asked.ExpiresInSeconds).ShouldBe((1L, "Ada", 30L));
        Last<DuoNoticeMessage>(ada).ShouldBe(new DuoNoticeMessage(DuoNotices.AskSent, "Bo"));
        duo.BondCount.ShouldBe(0);   // nothing before the answer

        await Send(duo, bo, new DuoAnswerMessage(true));
        duo.BondCount.ShouldBe(1);
        Last<DuoNoticeMessage>(ada).ShouldBe(new DuoNoticeMessage(DuoNotices.Bonded, "Bo"));
        Last<DuoNoticeMessage>(bo).ShouldBe(new DuoNoticeMessage(DuoNotices.Bonded, "Ada"));
        var mine = Last<DuoMessage>(ada);
        mine.Partner.ShouldBe(new DuoPartnerRecord("Bo", 2, true, "map.meadow", false));
        (mine.Affinity, mine.Level, mine.LevelName, mine.LevelAt, mine.NextAt, mine.Today, mine.Cap, mine.CheckedIn).ShouldBe((0L, 1, "One", 0L, 10L, 0, 15, false));
        mine.Unlocks.ShouldAllBe(u => !u.Unlocked);
        Last<DuoMessage>(bo).Partner!.Name.ShouldBe("Ada");

        var view = _roster.Of(ada.Character)!;
        (view.Partner, view.Level, view.Self).ShouldBe((bo.Character, 1, ada.CharacterId!.Value));
        _roster.Of(bo.Character)!.Partner.ShouldBe(ada.Character);
        _roster.Of(bo.Character)!.Bond.ShouldBe(view.Bond);
        _store.BondCount.ShouldBe(1);
    }

    [Fact]
    public async Task An_ask_by_a_list_entrys_id_reaches_a_player_on_another_map()
    {
        var duo = New();
        var ada = await Enter(duo, 1, "Ada");
        var far = await Enter(duo, 2, "Far", "map.cave");
        await Send(duo, ada, new DuoAskMessage(null, far.Character.Value));
        Last<DuoAskedMessage>(far).Name.ShouldBe("Ada");
    }

    [Fact]
    public async Task A_decline_tells_the_asker_and_an_unanswered_ask_expires_for_both()
    {
        var duo = New();
        var ada = await Enter(duo, 1, "Ada");
        var bo = await Enter(duo, 2, "Bo");

        await Send(duo, ada, new DuoAskMessage("Bo", null));
        await Send(duo, bo, new DuoAnswerMessage(false));
        Last<DuoNoticeMessage>(ada).ShouldBe(new DuoNoticeMessage(DuoNotices.Declined, "Bo"));
        duo.BondCount.ShouldBe(0);
        await Send(duo, bo, new DuoAnswerMessage(true));
        Refusal(bo).Reason.ShouldBe(DuoReasons.NoAsk, "it was answered");

        await Send(duo, ada, new DuoAskMessage("Bo", null));
        _time.Now += TimeSpan.FromMilliseconds(Rules.AskTimeoutMs - 1);
        await Pulse(duo);
        Notices(bo).ShouldNotContain(DuoNotices.Expired);
        _time.Now += TimeSpan.FromMilliseconds(1);
        await Pulse(duo);
        Last<DuoNoticeMessage>(ada).ShouldBe(new DuoNoticeMessage(DuoNotices.Expired, "Bo"));
        Last<DuoNoticeMessage>(bo).ShouldBe(new DuoNoticeMessage(DuoNotices.Expired, "Ada"));
        await Send(duo, bo, new DuoAnswerMessage(true));
        Refusal(bo).Reason.ShouldBe(DuoReasons.NoAsk);
        duo.BondCount.ShouldBe(0);
    }

    [Fact]
    public async Task An_ask_is_refused_for_oneself_nobody_a_block_either_way_and_a_waiting_ask()
    {
        var duo = New();
        var ada = await Enter(duo, 1, "Ada");
        var bo = await Enter(duo, 2, "Bo");
        var cy = await Enter(duo, 3, "Cy");
        var di = await Enter(duo, 4, "Di");

        await Send(duo, ada, new DuoAskMessage("Ada", null));
        Refusal(ada).Reason.ShouldBe(DuoReasons.InvalidTarget);
        await Send(duo, ada, new DuoAskMessage("Nobody", null));
        (Refusal(ada).Reason, Refusal(ada).Name).ShouldBe((DuoReasons.NotOnline, "Nobody"));

        _directory.BlockList.Add((bo.Character, ada.Character));   // Bo blocks Ada
        await Send(duo, ada, new DuoAskMessage("Bo", null));
        Refusal(ada).Reason.ShouldBe(DuoReasons.NotOnline, "a block reads as not online");
        await Send(duo, bo, new DuoAskMessage("Ada", null));
        Refusal(bo).Reason.ShouldBe(DuoReasons.NotOnline, "and the one who blocks cannot ask the blocked either");
        Sink(ada).Messages.OfType<DuoAskedMessage>().ShouldBeEmpty();
        Sink(bo).Messages.OfType<DuoAskedMessage>().ShouldBeEmpty();

        await Send(duo, ada, new DuoAskMessage("Cy", null));
        await Send(duo, di, new DuoAskMessage("Cy", null));
        Refusal(di).Reason.ShouldBe(DuoReasons.AskPending, "Cy has an ask to answer first");
        await Send(duo, ada, new DuoAskMessage("Di", null));
        Refusal(ada).Reason.ShouldBe(DuoReasons.AskPending, "Ada's own ask still waits");
    }

    [Fact]
    public async Task A_block_made_after_the_ask_stops_the_accept()
    {
        var duo = New();
        var ada = await Enter(duo, 1, "Ada");
        var bo = await Enter(duo, 2, "Bo");
        await Send(duo, ada, new DuoAskMessage("Bo", null));
        _directory.BlockList.Add((bo.Character, ada.Character));
        await Send(duo, bo, new DuoAnswerMessage(true));
        Refusal(bo).Reason.ShouldBe(DuoReasons.NoAsk);
        duo.BondCount.ShouldBe(0);
    }

    [Fact]
    public async Task A_character_has_one_bond()
    {
        var (duo, ada, bo) = await Two();
        var cy = await Enter(duo, 3, "Cy");

        await Send(duo, cy, new DuoAskMessage("Ada", null));
        (Refusal(cy).Reason, Refusal(cy).Name).ShouldBe((DuoReasons.AlreadyBonded, "Ada"));
        await Send(duo, ada, new DuoAskMessage("Cy", null));
        Refusal(ada).Reason.ShouldBe(DuoReasons.AlreadyBonded);
        Sink(cy).Messages.OfType<DuoAskedMessage>().ShouldBeEmpty();

        // The store decides too: an ask made before either bonded cannot be accepted afterwards.
        var di = await Enter(duo, 4, "Di");
        var ed = await Enter(duo, 5, "Ed");
        await Send(duo, di, new DuoAskMessage("Cy", null));
        (await _store.BondAsync(di.CharacterId!.Value, ed.CharacterId!.Value, _time.Now.UtcDateTime, 0, CancellationToken.None)).Refusal.ShouldBeNull();   // another process bonded Di
        await Send(duo, cy, new DuoAnswerMessage(true));
        Refusal(cy).Reason.ShouldBe(DuoReasons.AlreadyBonded);
        _roster.Of(cy.Character).ShouldBeNull();
        _store.BondCount.ShouldBe(2);
    }

    [Fact]
    public async Task Duo_messages_are_rate_limited_per_account()
    {
        var duo = New(new DuoOptions { IntentsPerMinute = 60, IntentBurst = 2, LooksPerMinute = 6000, LookBurst = 1000 });
        var ada = await Enter(duo, 1, "Ada");
        await Enter(duo, 2, "Bo");

        await Send(duo, ada, new DuoAskMessage("Nobody", null));
        await Send(duo, ada, new DuoAskMessage("Nobody", null));
        await Send(duo, ada, new DuoAskMessage("Bo", null));
        (Refusal(ada).Reason, Refusal(ada).RetryAfterSeconds).ShouldBe((DuoReasons.RateLimited, 1L));
        _time.Now += TimeSpan.FromSeconds(1);
        await Send(duo, ada, new DuoAskMessage("Bo", null));
        Notices(ada).Last().ShouldBe(DuoNotices.AskSent);
    }

    [Fact]
    public async Task A_dev_login_has_a_duo_on_a_server_without_a_database_and_none_on_one_with()
    {
        var memory = New();
        var dev = new ChatPeer(new EntityId(1), "Dev", null, null, "map.meadow", new ListSink());
        var mate = new ChatPeer(new EntityId(2), "Mate", null, null, "map.meadow", new ListSink());
        _directory.Playing.AddRange([dev, mate]);
        await memory.WelcomeAsync(dev.Character, CancellationToken.None);
        await memory.WelcomeAsync(mate.Character, CancellationToken.None);
        await Send(memory, dev, new DuoAskMessage("Mate", null));
        await Send(memory, mate, new DuoAnswerMessage(true));
        Last<DuoMessage>(dev).Partner!.Name.ShouldBe("Mate");

        var database = New(store: new SavedOnlyDuoStore(new MemoryDuoStore()), roster: new DuoRoster());
        var other = new ChatPeer(new EntityId(3), "Other", null, null, "map.meadow", new ListSink());
        _directory.Playing.Add(other);
        await database.WelcomeAsync(other.Character, CancellationToken.None);
        Sink(other).Messages.ShouldBeEmpty("it has no stored character: nothing to tell");
        await Send(database, other, new DuoCardMessage(DuoTestKit.Card(looking: true)));
        Refusal(other).Reason.ShouldBe(DuoReasons.Unavailable);
        var saved = _directory.Add(4, "Saved");
        await database.WelcomeAsync(saved.Character, CancellationToken.None);
        await Send(database, saved, new DuoAskMessage("Other", null));
        Refusal(saved).Reason.ShouldBe(DuoReasons.NotOnline, "a character the store cannot keep cannot be asked");
    }

    // ---- affinity ----

    [Fact]
    public async Task What_the_tick_earned_is_counted_at_the_pulse_up_to_the_daily_cap_and_anew_the_next_game_day()
    {
        var (duo, ada, bo) = await Two();
        var bond = BondOf(ada);

        _roster.Earn(new DuoEarned(bond, _day, 2, 0, false, ada.Character));
        _roster.Earn(new DuoEarned(bond, _day, 2, 0, false, bo.Character));
        await Pulse(duo);
        foreach (var peer in new[] { ada, bo })
            (Last<DuoMessage>(peer).Affinity, Last<DuoMessage>(peer).Today, Last<DuoMessage>(peer).Level).ShouldBe((4L, 4, 1));

        for (var i = 0; i < 10; i++) _roster.Earn(new DuoEarned(bond, _day, 2, 0, false, ada.Character));
        await Pulse(duo);
        (Last<DuoMessage>(ada).Affinity, Last<DuoMessage>(ada).Today, Last<DuoMessage>(ada).Level, Last<DuoMessage>(ada).LevelName).ShouldBe((15L, 15, 2, "Two"), "the cap is 15 points a day");
        Notices(ada).ShouldContain(DuoNotices.LevelUp);
        Last<DuoNoticeMessage>(bo).ShouldBe(new DuoNoticeMessage(DuoNotices.LevelUp, "Two"));
        _roster.Of(ada.Character)!.Level.ShouldBe(2, "the tick reads the level for what it unlocks");
        Last<DuoMessage>(ada).Unlocks.Single(u => u.Kind == DuoUnlocks.ExpStatus).Unlocked.ShouldBeTrue();

        var sent = Count<DuoMessage>(ada);
        _roster.Earn(new DuoEarned(bond, _day, 2, 0, false, ada.Character));
        await Pulse(duo);
        Count<DuoMessage>(ada).ShouldBe(sent, "nothing counted, nothing changed, nothing sent");

        _day++;   // the daily reset
        await Pulse(duo);
        (Last<DuoMessage>(ada).Affinity, Last<DuoMessage>(ada).Today).ShouldBe((15L, 0), "today starts at nothing; the affinity stays");
        _roster.Earn(new DuoEarned(bond, _day, 2, 0, false, ada.Character));
        await Pulse(duo);
        (Last<DuoMessage>(ada).Affinity, Last<DuoMessage>(ada).Today).ShouldBe((17L, 2));
    }

    [Fact]
    public async Task A_live_events_affinity_bonus_is_on_top_of_the_capped_points()
    {
        var (duo, ada, _) = await Two();
        var bond = BondOf(ada);
        for (var i = 0; i < 9; i++) _roster.Earn(new DuoEarned(bond, _day, 2, 50, false, ada.Character));   // +50%: Side-Hustle Surge
        await Pulse(duo);
        (Last<DuoMessage>(ada).Today, Last<DuoMessage>(ada).Affinity).ShouldBe((15, 22L), "seven kills of 2 + 1, then the last point of room (1 + floor(0.5)): the cap counts points, the bonus is on top");
    }

    [Fact]
    public async Task The_check_in_gives_its_affinity_once_a_game_day_and_tells_both()
    {
        var (duo, ada, bo) = await Two();
        var bond = BondOf(ada);

        _roster.Earn(new DuoEarned(bond, _day, 0, 0, true, ada.Character));
        await Pulse(duo);
        (Last<DuoMessage>(ada).Affinity, Last<DuoMessage>(ada).CheckedIn, Last<DuoMessage>(bo).CheckedIn, Last<DuoMessage>(ada).Level).ShouldBe((10L, true, true, 2));
        Notices(ada).ShouldContain(DuoNotices.CheckedIn);
        Sink(bo).Messages.OfType<DuoNoticeMessage>().ShouldContain(new DuoNoticeMessage(DuoNotices.CheckedIn, "Ada"));

        var told = Notices(ada).Count(n => n == DuoNotices.CheckedIn);
        _roster.Earn(new DuoEarned(bond, _day, 0, 0, true, bo.Character));
        await Pulse(duo);
        Last<DuoMessage>(ada).Affinity.ShouldBe(10, "the second check-in of the day gives nothing");
        Notices(ada).Count(n => n == DuoNotices.CheckedIn).ShouldBe(told, "only the one who pressed is told again");
        Notices(bo).Last().ShouldBe(DuoNotices.CheckedIn);

        _day++;
        await Pulse(duo);
        Last<DuoMessage>(ada).CheckedIn.ShouldBeFalse();
        _roster.Earn(new DuoEarned(bond, _day, 0, 0, true, bo.Character));
        await Pulse(duo);
        (Last<DuoMessage>(ada).Affinity, Last<DuoMessage>(ada).CheckedIn).ShouldBe((20L, true));
    }

    // ---- what goes to the tick ----

    [Fact]
    public async Task The_check_in_the_teleport_and_the_revive_are_queued_for_the_tick_when_there_is_a_partner_who_plays()
    {
        var duo = New();
        var ada = await Enter(duo, 1, "Ada");
        foreach (var message in new ClientMessage[] { new DuoCheckInMessage(), new DuoTeleportMessage(), new DuoReviveMessage() })
        {
            await Send(duo, ada, message);
            (Refusal(ada).Intent, Refusal(ada).Reason).ShouldBe((message.Type, DuoReasons.NotBonded));
        }
        _queued.ShouldBeEmpty();

        var bo = await Enter(duo, 2, "Bo");
        await Send(duo, ada, new DuoAskMessage("Bo", null));
        await Send(duo, bo, new DuoAnswerMessage(true));
        await Send(duo, ada, new DuoCheckInMessage());
        await Send(duo, ada, new DuoTeleportMessage());
        await Send(duo, bo, new DuoReviveMessage());
        _queued.ShouldBe([new DuoCheckIn(ada.Character), new DuoTeleport(ada.Character), new DuoRevive(bo.Character)]);

        _directory.Drop(bo);   // its connection dropped
        await Send(duo, ada, new DuoTeleportMessage());
        Refusal(ada).Reason.ShouldBe(DuoReasons.PartnerAway);
        _queued.Count.ShouldBe(3);
    }

    [Fact]
    public async Task A_cooldown_the_tick_started_is_told_to_its_owner_and_its_end_too()
    {
        var (duo, ada, bo) = await Two();
        var sentToBo = Count<DuoMessage>(bo);
        _roster.StartCooldown(ada.Character, ada.CharacterId!.Value, DuoUnlocks.Teleport, _clock.NowMilliseconds + 5_000);
        await Pulse(duo);
        Last<DuoMessage>(ada).Unlocks.Single(u => u.Kind == DuoUnlocks.Teleport).CooldownMs.ShouldBe(5_000);
        Count<DuoMessage>(bo).ShouldBe(sentToBo, "a cooldown is its owner's");

        var sent = Count<DuoMessage>(ada);
        _clock.Advance(2_000);
        await Pulse(duo);
        Count<DuoMessage>(ada).ShouldBe(sent, "it only counts down: the client does that");
        _clock.Advance(3_000);
        await Pulse(duo);
        Last<DuoMessage>(ada).Unlocks.Single(u => u.Kind == DuoUnlocks.Teleport).CooldownMs.ShouldBe(0);
        Count<DuoMessage>(ada).ShouldBe(sent + 1);
    }

    // ---- the partner's state ----

    [Fact]
    public async Task The_partners_map_death_and_absence_are_told_when_they_change()
    {
        var (duo, ada, bo) = await Two();
        _roster.Report(bo.Character, new DuoStatus("map.cave", new GridCell(3, 4), true));
        await Pulse(duo);
        Last<DuoMessage>(ada).Partner.ShouldBe(new DuoPartnerRecord("Bo", 2, true, "map.cave", true));

        _directory.Drop(bo);
        await Pulse(duo);
        Last<DuoMessage>(ada).Partner.ShouldBe(new DuoPartnerRecord("Bo", null, false, null, false));
        _roster.Of(ada.Character)!.Partner.ShouldBe(bo.Character, "in its grace period the character is still in the world");

        _directory.Gone(bo);
        await Pulse(duo);
        _roster.Of(ada.Character)!.Partner.ShouldBeNull();
        _roster.Of(bo.Character).ShouldBeNull();
        duo.BondCount.ShouldBe(1, "Ada still plays: her bond is held");

        var back = _directory.Add(9, "Bo");   // the same character under a new entity
        back = back with { CharacterId = bo.CharacterId, AccountId = bo.AccountId };
        _directory.Playing[^1] = back;
        await duo.WelcomeAsync(back.Character, CancellationToken.None);
        Last<DuoMessage>(ada).Partner.ShouldBe(new DuoPartnerRecord("Bo", 9, true, "map.meadow", false));
        Last<DuoMessage>(back).Partner!.Name.ShouldBe("Ada");
        _roster.Of(ada.Character)!.Partner.ShouldBe(back.Character);
    }

    // ---- Break Bond ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Either_side_breaks_the_bond_at_once_and_both_wait_before_the_next(bool askerBreaks)
    {
        var (duo, ada, bo) = await Two();
        _roster.Earn(new DuoEarned(BondOf(ada), _day, 2, 0, false, ada.Character));
        await Pulse(duo);
        var (breaker, other) = askerBreaks ? (ada, bo) : (bo, ada);

        await Send(duo, breaker, new DuoBreakMessage());
        Last<DuoNoticeMessage>(breaker).ShouldBe(new DuoNoticeMessage(DuoNotices.Broken, other.Name));
        Last<DuoNoticeMessage>(other).ShouldBe(new DuoNoticeMessage(DuoNotices.Broken, breaker.Name));
        foreach (var peer in new[] { ada, bo })
        {
            (Last<DuoMessage>(peer).Partner, Last<DuoMessage>(peer).Level, Last<DuoMessage>(peer).Affinity, Last<DuoMessage>(peer).RebondMs).ShouldBe((null, 0, 0L, 60_000L));
            _roster.Of(peer.Character).ShouldBeNull();
        }
        (duo.BondCount, _store.BondCount).ShouldBe((0, 0));
        await Send(duo, breaker, new DuoBreakMessage());
        Refusal(breaker).Reason.ShouldBe(DuoReasons.NotBonded);

        // Both wait; an ask of either is refused, with the time left for one's own wait.
        var cy = await Enter(duo, 3, "Cy");
        _time.Now += TimeSpan.FromSeconds(20);
        await Send(duo, breaker, new DuoAskMessage("Cy", null));
        (Refusal(breaker).Reason, Refusal(breaker).RetryAfterSeconds).ShouldBe((DuoReasons.Cooldown, 40L));
        await Send(duo, cy, new DuoAskMessage(other.Name, null));
        (Refusal(cy).Reason, Refusal(cy).RetryAfterSeconds).ShouldBe((DuoReasons.Cooldown, (long?)null));
        Sink(cy).Messages.OfType<DuoAskedMessage>().ShouldBeEmpty();

        _time.Now += TimeSpan.FromSeconds(40);
        await Send(duo, ada, new DuoAskMessage("Bo", null));
        await Send(duo, bo, new DuoAnswerMessage(true));
        Last<DuoMessage>(ada).Partner!.Name.ShouldBe("Bo");
        (Last<DuoMessage>(ada).Affinity, Last<DuoMessage>(ada).Level).ShouldBe((0L, 1), "a new bond starts from nothing");
    }

    [Fact]
    public async Task What_a_broken_bond_had_earned_and_not_yet_counted_is_dropped()
    {
        var (duo, ada, bo) = await Two();
        _roster.Earn(new DuoEarned(BondOf(ada), _day, 2, 0, false, ada.Character));
        await Send(duo, bo, new DuoBreakMessage());
        await Pulse(duo);
        Last<DuoMessage>(ada).Affinity.ShouldBe(0);
        _log.Lines.ShouldNotContain(l => l.Contains("failed"));
    }

    // ---- the store ----

    [Fact]
    public async Task A_new_process_reads_the_card_the_bond_and_the_wait_again()
    {
        var (duo, ada, bo) = await Two();
        await Send(duo, ada, new DuoCardMessage(DuoTestKit.Card("playstyle.grind", looking: true, tags: ["dept.b"])));
        _roster.Earn(new DuoEarned(BondOf(ada), _day, 0, 0, true, ada.Character));
        _roster.Earn(new DuoEarned(BondOf(ada), _day, 2, 0, false, ada.Character));
        await Pulse(duo);
        Last<DuoMessage>(ada).Affinity.ShouldBe(12);
        await duo.DisposeAsync();

        // The server restarts: new entities, a new roster, the same store.
        var roster = new DuoRoster();
        var next = New(roster: roster);
        _directory.Playing.Clear();
        var ada2 = _directory.Add(11, "Ada") with { CharacterId = ada.CharacterId, AccountId = ada.AccountId };
        _directory.Playing[^1] = ada2;
        await next.WelcomeAsync(ada2.Character, CancellationToken.None);
        var card = Last<DuoProfileMessage>(ada2).Card;
        (card.Playstyle, card.Looking).ShouldBe(("playstyle.grind", true));
        card.Tags.ShouldBe(["dept.b"]);
        var state = Last<DuoMessage>(ada2);
        state.Partner.ShouldBe(new DuoPartnerRecord("Bo", null, false, null, false), "Bo has not signed in yet");
        (state.Affinity, state.Level, state.Today, state.CheckedIn).ShouldBe((12L, 2, 12, true));
        (roster.Of(ada2.Character)!.Level, roster.Of(ada2.Character)!.Partner).ShouldBe((2, (EntityId?)null));

        var bo2 = _directory.Add(12, "Bo") with { CharacterId = bo.CharacterId, AccountId = bo.AccountId };
        _directory.Playing[^1] = bo2;
        await next.WelcomeAsync(bo2.Character, CancellationToken.None);
        Last<DuoMessage>(ada2).Partner!.Id.ShouldBe(12);
        roster.Of(ada2.Character)!.Partner.ShouldBe(bo2.Character);

        await Send(next, bo2, new DuoBreakMessage());
        await next.DisposeAsync();
        var third = New(roster: new DuoRoster());
        await third.WelcomeAsync(ada2.Character, CancellationToken.None);
        (Last<DuoMessage>(ada2).Partner, Last<DuoMessage>(ada2).RebondMs).ShouldBe((null, 60_000L), "the wait is stored with the break");
    }

    [Fact]
    public async Task A_card_with_an_option_the_content_lost_is_read_without_it()
    {
        var ada = _directory.Add(1, "Ada");
        await _store.LoadAsync(ada.CharacterId!.Value, "Ada", CancellationToken.None);
        await _store.SaveCardAsync(ada.CharacterId.Value, DuoTestKit.Card("playstyle.retired", "shift.day", looking: true, tags: ["dept.gone", "dept.a"]), _time.Now.UtcDateTime, CancellationToken.None);
        var duo = New();
        await duo.WelcomeAsync(ada.Character, CancellationToken.None);
        var card = Last<DuoProfileMessage>(ada).Card;
        (card.Playstyle, card.Shift, card.Looking).ShouldBe((null, "shift.day", true));
        card.Tags.ShouldBe(["dept.a"]);
    }

    [Fact]
    public async Task When_the_partners_character_is_erased_the_one_who_stays_is_free_at_once()
    {
        var (duo, ada, bo) = await Two();
        var bond = BondOf(ada);
        _store.Erase(bo.CharacterId!.Value);   // what erasing an account, or deleting the character, does in the database
        _directory.Gone(bo);
        await Pulse(duo);
        (await _store.LoadAsync(ada.CharacterId!.Value, "Ada", CancellationToken.None)).Bond.ShouldBeNull();
        _store.BondCount.ShouldBe(0);

        _roster.Earn(new DuoEarned(bond, _day, 2, 0, false, ada.Character));   // the service finds the bond gone the next time it counts
        await Pulse(duo);
        Last<DuoNoticeMessage>(ada).Notice.ShouldBe(DuoNotices.Broken);
        (Last<DuoMessage>(ada).Partner, Last<DuoMessage>(ada).RebondMs).ShouldBe((null, 0L), "it broke nothing, so it does not wait");
        _roster.Of(ada.Character).ShouldBeNull();

        // And when the stay-behind presses Break Bond on a bond that is gone already, it is simply gone.
        var (_, cy, di) = await Pair(duo, 5, "Cy", 6, "Di");
        _store.Erase(di.CharacterId!.Value);
        await Send(duo, cy, new DuoBreakMessage());
        Last<DuoMessage>(cy).Partner.ShouldBeNull();
        Last<DuoMessage>(cy).RebondMs.ShouldBe(0);
    }

    private async Task<(DuoService, ChatPeer, ChatPeer)> Pair(DuoService duo, long a, string aName, long b, string bName)
    {
        var first = await Enter(duo, a, aName);
        var second = await Enter(duo, b, bName);
        await Send(duo, first, new DuoAskMessage(bName, null));
        await Send(duo, second, new DuoAnswerMessage(true));
        Last<DuoMessage>(first).Partner.ShouldNotBeNull();
        return (duo, first, second);
    }

    [Fact]
    public async Task Nothing_is_logged_about_who_a_player_is()
    {
        var (duo, ada, _) = await Two();
        await Send(duo, ada, new DuoBreakMessage());
        _log.Lines.Where(l => l.Contains("[duo]")).ShouldAllBe(l => !l.Contains("Ada") && !l.Contains("Bo"));
        _log.Lines.Count(l => l.Contains("[duo] bond")).ShouldBe(2);
    }
}
