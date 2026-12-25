using System.Text;
using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
using Game.Client.Core.Skills;
using Game.Client.Core.Ui;
using Game.Shared.Protocol;
using Game.Shared.Random;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using ClientSession = Game.Client.Core.ClientSession;

namespace Game.Tests.Client;

/// <summary>
/// T-815: the skill bar's order is the player's. Drag to swap or move, a quick tap still a press, the order kept per character on the device, learning, a reset and a
/// vanished skill as decided (ADR-002 rows 560–569), and the autopilot's skills in the new slot order.
/// </summary>
public class SkillBarTests
{
    private sealed class Socket : IClientSocket
    {
        public readonly Queue<SocketEvent> Events = new();
        public readonly List<string> Sent = new();

        public void Open(string url)
        {
        }

        public void Send(byte[] utf8) => Sent.Add(Encoding.UTF8.GetString(utf8));

        public void Close()
        {
        }

        public bool TryDequeue(out SocketEvent socketEvent) => Events.TryDequeue(out socketEvent);

        public void Push(ServerMessage message) => Events.Enqueue(new SocketEvent(SocketEventKind.Message, message));
    }

    /// <summary>The device's preferences file, in memory: what was saved, as the real one keeps it (through the JSON document).</summary>
    private sealed class Store : ISkillBarStore
    {
        public UserPreferences Prefs = new();
        public int Saves;

        public IReadOnlyList<string?>? Load(string character) => Prefs.SkillBars.TryGetValue(character, out var slots) ? slots : null;

        public IReadOnlyList<string>? LoadOff(string character) => Prefs.SkillBarsOff.TryGetValue(character, out var off) ? off : null;

        public void Save(string character, IReadOnlyList<string?> slots, IReadOnlyList<string> off)
        {
            Saves++;
            var stored = UserPreferences.Parse(Prefs.ToJson());
            stored.SkillBars[character] = slots.ToArray();
            if (off.Count > 0) stored.SkillBarsOff[character] = off.ToArray();
            else stored.SkillBarsOff.Remove(character);
            Prefs = UserPreferences.Parse(stored.ToJson());
        }
    }

    private static readonly DisplayBundle Bundle = ClientBundleFixture.Bundle();

    private const string Wind = "skill.second_wind";
    private const string Bolt = "skill.ember_bolt";   // not in the warden's tree: only stored, never learned here
    private const string Strike = "skill.twin_strike";

    private static SkillsMessage Warden(params string[] skills) =>
        new("job.warden", 0, skills.Select(s => new SkillLevelRecord(s, 1)).ToList(), [], []);

    private static (ClientSession Session, Socket Socket) Playing(Store? store, string name = "Ada", params string[] skills) =>
        Playing(store, new ClientConfig { AllowCleartext = true, HotbarSlots = 6 }, name, skills);

    /// <summary>T-1082: the shipped bar, three pages of six.</summary>
    private static (ClientSession Session, Socket Socket) PlayingPaged(Store? store, string name, params string[] skills) =>
        Playing(store, new ClientConfig { AllowCleartext = true, HotbarSlots = 18, HotbarPageSlots = 6 }, name, skills);

    private static (ClientSession Session, Socket Socket) Playing(Store? store, ClientConfig config, string name, params string[] skills)
    {
        var socket = new Socket();
        var session = new ClientSession(config, Bundle, socket, new Pcg32Random(1)) { SkillBarStore = store };
        session.Login(name, 0);
        socket.Events.Enqueue(new SocketEvent(SocketEventKind.Opened));
        socket.Push(new WelcomeMessage(1, 1, "map.starter_meadow", 10, null, "token"));
        socket.Push(new SnapshotMessage(1, "map.starter_meadow", 1,
        [
            new EntityRecord(1, EntityKinds.Player, "job.warden", new GridCell(5, 5), Directions.N, null, 0),
            new EntityRecord(7, EntityKinds.Monster, "monster.gel_slime", new GridCell(6, 6), Directions.S, null, 0, 1),
        ], new VitalsRecord(40, 40, 10, 10)));
        if (skills.Length > 0) socket.Push(Warden(skills));
        session.Update(0, 0);
        socket.Sent.Clear();
        return (session, socket);
    }

    private static void Hear(ClientSession session, Socket socket, ServerMessage message, double now = 1)
    {
        socket.Push(message);
        session.Update(now, now);
    }

    private static string?[] Bar(ClientSession session) => Enumerable.Range(0, session.Hotbar.SlotCount).Select(session.Skills.SkillAt).ToArray();

    // ---- the layout ----

    [Fact]
    public void A_new_device_fills_the_bar_in_tree_order()
    {
        var bar = new SkillBarLayout(4);
        bar.Restore(null);
        bar.Arrange(["a", "b", "c"]).ShouldBeTrue();
        bar.Slots.ShouldBe(["a", "b", "c", null]);
        bar.Arrange(["a", "b", "c"]).ShouldBeFalse();   // nothing changed: nothing to store
    }

    [Fact]
    public void A_drag_swaps_two_filled_slots_and_moves_onto_an_empty_one()
    {
        var bar = new SkillBarLayout(4);
        bar.Arrange(["a", "b", "c"]);
        bar.Move(0, 2).ShouldBeTrue();
        bar.Slots.ShouldBe(["c", "b", "a", null]);
        bar.Move(1, 3).ShouldBeTrue();
        bar.Slots.ShouldBe(["c", null, "a", "b"]);
        bar.Move(1, 0).ShouldBeFalse();   // from an empty slot
        bar.Move(2, 2).ShouldBeFalse();   // onto itself
        bar.Move(-1, 2).ShouldBeFalse();
        bar.Move(0, 4).ShouldBeFalse();
        bar.Slots.ShouldBe(["c", null, "a", "b"]);
    }

    [Fact]
    public void A_newly_learned_skill_takes_the_first_empty_slot_and_waits_when_none_is()
    {
        var bar = new SkillBarLayout(3);
        bar.Restore([null, "b", null]);
        bar.Arrange(["a", "b"]);
        bar.Slots.ShouldBe(["a", "b", null]);
        bar.Arrange(["a", "b", "c", "d"]);
        bar.Slots.ShouldBe(["a", "b", "c"]);   // d waits off the bar
        bar.Arrange(["b", "c", "d"]);          // a forgotten: d takes its slot
        bar.Slots.ShouldBe(["d", "b", "c"]);
    }

    [Fact]
    public void A_forgotten_or_vanished_skill_leaves_its_slot_empty_and_the_others_stay()
    {
        var bar = new SkillBarLayout(4);
        bar.Restore(["c", "gone", "a", "b"]);   // "gone" is not learned (a reset) or not in content any more
        bar.Arrange(["a", "b", "c"]);
        bar.Slots.ShouldBe(["c", null, "a", "b"]);
    }

    [Fact]
    public void A_damaged_stored_order_is_cut_to_the_bar_and_repeats_are_empty()
    {
        var bar = new SkillBarLayout(3);
        bar.Restore(["a", "a", "", "b", "c"]);
        bar.Slots.ShouldBe(["a", null, null]);
        bar.Arrange(["a", "b", "c"]);
        bar.Slots.ShouldBe(["a", "b", "c"]);
    }

    [Fact]
    public void Arranging_and_moving_allocate_nothing()
    {
        var bar = new SkillBarLayout(6);
        IReadOnlyList<string> active = ["a", "b", "c", "d"];
        bar.Arrange(active);
        AllocationProbe.MinAllocatedBytes(() =>
        {
            bar.Move(0, 3);
            bar.Arrange(active);
            _ = bar.IndexOf("c");
        }).ShouldBe(0);
    }

    // ---- the drag gesture ----

    [Fact]
    public void A_quick_tap_is_still_a_press_and_never_starts_a_drag()
    {
        var drag = new HotbarDrag(0.5, 10);
        drag.Down(0, true, 100, 100, 10);
        drag.Tick(10.2).ShouldBeFalse();
        drag.Up(0).ShouldBe(HotbarDragEnd.None);
        drag.SwallowPress().ShouldBeFalse();   // the button's own press runs: the skill is used as before
        drag.Dragging.ShouldBeFalse();
    }

    [Fact]
    public void A_long_press_then_drag_drops_on_another_slot_and_the_lift_is_never_a_press()
    {
        var drag = new HotbarDrag(0.5, 10);
        drag.Down(1, true, 100, 100, 10);
        drag.MoveTo(104, 97);   // a resting finger wobbles within the slop
        drag.Tick(10.49).ShouldBeFalse();
        drag.Tick(10.5).ShouldBeTrue();
        drag.Dragging.ShouldBeTrue();
        drag.Source.ShouldBe(1);
        drag.MoveTo(300, 100);
        (drag.X, drag.Y).ShouldBe((300, 100));
        drag.Up(3).ShouldBe(HotbarDragEnd.Dropped);
        drag.SwallowPress().ShouldBeTrue();
        drag.SwallowPress().ShouldBeFalse();   // once
    }

    [Fact]
    public void A_drop_outside_the_bar_or_on_its_own_slot_cancels()
    {
        var drag = new HotbarDrag(0.5, 10);
        drag.Down(2, true, 0, 0, 0);
        drag.Tick(1);
        drag.Up(-1).ShouldBe(HotbarDragEnd.Cancelled);
        drag.Down(2, true, 0, 0, 2);
        drag.Tick(3);
        drag.Up(2).ShouldBe(HotbarDragEnd.Cancelled);
        drag.SwallowPress().ShouldBeTrue();   // a cancelled drag's lift is not a press either
    }

    [Fact]
    public void Sliding_off_before_the_hold_or_holding_an_empty_slot_starts_nothing()
    {
        var drag = new HotbarDrag(0.5, 10);
        drag.Down(0, true, 100, 100, 0);
        drag.MoveTo(115, 100);
        drag.Tick(1).ShouldBeFalse();
        drag.Up(1).ShouldBe(HotbarDragEnd.None);
        drag.Down(4, false, 0, 0, 0);   // an empty slot
        drag.Tick(5).ShouldBeFalse();
        drag.Up(4).ShouldBe(HotbarDragEnd.None);
    }

    [Fact]
    public void A_new_touch_forgets_a_swallowed_press_that_never_came()
    {
        // A drag lifted off the bar: the button never pressed, so the swallow must not eat the next tap.
        var drag = new HotbarDrag(0.5, 10);
        drag.Down(0, true, 0, 0, 0);
        drag.Tick(1);
        drag.Up(-1);
        drag.Down(0, true, 0, 0, 5);
        drag.Up(0).ShouldBe(HotbarDragEnd.None);
        drag.SwallowPress().ShouldBeFalse();
    }

    [Fact]
    public void Dragging_allocates_nothing()
    {
        var drag = new HotbarDrag(0.5, 10);
        AllocationProbe.MinAllocatedBytes(() =>
        {
            drag.Down(0, true, 0, 0, 0);
            drag.Tick(1);
            for (var i = 0; i < 60; i++) drag.MoveTo(i, i);
            drag.Up(2);
            drag.SwallowPress();
        }).ShouldBe(0);
    }

    // ---- the model and the session ----

    [Fact]
    public void The_hotbar_model_moves_through_the_arranger_and_a_press_follows_the_skill()
    {
        var (session, socket) = Playing(null, "Ada", Wind, Strike);
        var before = Bar(session);
        var version = session.Hotbar.Version;
        session.Hotbar.CanDrag(0).ShouldBeTrue();
        session.Hotbar.CanDrag(4).ShouldBeFalse();   // empty
        session.Hotbar.Move(0, 1).ShouldBeTrue();
        session.Hotbar.Version.ShouldNotBe(version);   // the bar redraws
        Bar(session)[0].ShouldBe(before[1]);
        Bar(session)[1].ShouldBe(before[0]);
        session.Hotbar.Move(1, 5).ShouldBeTrue();      // onto an empty slot
        Bar(session)[5].ShouldBe(before[0]);
        Bar(session)[1].ShouldBeNull();
        session.Hotbar.Move(3, 4).ShouldBeFalse();     // empty to empty

        // A press of slot 5 now uses the skill that was on slot 0: Second Wind, cast on the caster at once.
        session.Hotbar.Press(5).ShouldBe(HotbarPress.Activated);
        session.Update(1, 1);
        socket.Sent.ShouldContain(s => s.Contains("use_skill") && s.Contains(Wind));
    }

    [Fact]
    public void A_cooldown_moves_with_its_skill_not_the_slot()
    {
        var (session, socket) = Playing(null, "Ada", Wind, Strike);
        var windSlot = session.Skills.SlotOf(Wind);
        Hear(session, socket, new CooldownMessage(Wind, 4000));
        ((IHotbarContent)session.Skills).Slot(windSlot).Usable.ShouldBeFalse();
        session.Hotbar.Move(windSlot, 4).ShouldBeTrue();
        ((IHotbarContent)session.Skills).Slot(4).Usable.ShouldBeFalse();
        ((IHotbarContent)session.Skills).Slot(4).Cooldown.ShouldBeGreaterThan(0);
        ((IHotbarContent)session.Skills).Slot(windSlot).IsEmpty.ShouldBeTrue();
        session.Hotbar.Press(4).ShouldBe(HotbarPress.Unusable);
    }

    [Fact]
    public void A_drag_while_a_skill_waits_for_its_target_cancels_the_wait()
    {
        var (session, _) = Playing(null, "Ada", Wind, Strike);
        var strike = session.Skills.SlotOf(Strike);
        session.Hotbar.Press(strike);
        session.Ui.PendingSkill.ShouldBe(Strike);   // an enemy skill with no target waits for a tap
        session.Hotbar.BeginDrag(strike);
        session.Ui.PendingSkill.ShouldBeNull();
    }

    [Fact]
    public void The_order_is_kept_on_the_device_per_character_and_restored_at_the_next_login()
    {
        var store = new Store();
        var (ada, _) = Playing(store, "Ada", Wind, Strike);
        var before = Bar(ada);
        ada.MoveSkillOnBar(0, 3).ShouldBeTrue();
        var moved = Bar(ada);
        store.Prefs.SkillBars["dev:Ada"].ShouldBe(moved);

        // Another character on the same device has its own bar, in tree order.
        var (bea, _) = Playing(store, "Bea", Wind, Strike);
        Bar(bea).ShouldBe(before);
        store.Prefs.SkillBars.Keys.ShouldBe(["dev:Ada", "dev:Bea"], ignoreOrder: true);

        // Ada again, on a new session: the order she made, from the file.
        var (again, _) = Playing(store, "Ada", Wind, Strike);
        Bar(again).ShouldBe(moved);
    }

    [Fact]
    public void Before_the_servers_list_the_stored_order_is_neither_shown_nor_thinned()
    {
        var store = new Store();
        store.Prefs.SkillBars["dev:Ada"] = [Strike, null, Wind, null, null, null];
        var (session, socket) = Playing(store, "Ada");
        Bar(session).ShouldAllBe(s => s == null);   // nothing known yet
        store.Saves.ShouldBe(0);
        Hear(session, socket, Warden(Wind, Strike));
        Bar(session).ShouldBe([Strike, null, Wind, null, null, null]);
        store.Saves.ShouldBe(0);   // restored as stored: nothing to write
    }

    [Fact]
    public void Learning_and_a_reset_change_the_stored_order_as_decided()
    {
        var store = new Store();
        var (session, socket) = Playing(store, "Ada", Strike);
        session.MoveSkillOnBar(session.Skills.SlotOf(Strike), 2).ShouldBeTrue();
        Hear(session, socket, Warden(Strike, Wind));   // learned: the first empty slot
        Bar(session).ShouldBe([Wind, null, Strike, null, null, null]);
        store.Prefs.SkillBars["dev:Ada"].ShouldBe([Wind, null, Strike, null, null, null]);

        Hear(session, socket, Warden(Wind));   // a skill reset (T-503) forgot Twin Strike: its slot empties, the rest stay
        Bar(session).ShouldBe([Wind, null, null, null, null, null]);
        store.Prefs.SkillBars["dev:Ada"].ShouldBe([Wind, null, null, null, null, null]);

        Hear(session, socket, Warden(Wind, Strike));   // learned again: the first empty slot, not the old one
        session.Skills.SlotOf(Strike).ShouldBe(1);
    }

    [Fact]
    public void A_skill_that_left_content_empties_its_stored_slot()
    {
        var store = new Store();
        store.Prefs.SkillBars["dev:Ada"] = ["skill.no_longer_in_content", Strike, Wind];
        var (session, _) = Playing(store, "Ada", Wind, Strike, "skill.no_longer_in_content");
        Bar(session).ShouldBe([null, Strike, Wind, null, null, null]);
    }

    [Fact]
    public void An_account_character_is_keyed_by_its_id_and_a_dev_login_by_its_name()
    {
        ClientSession.SkillBarKey(string.Empty, "c-42").ShouldBe("character:c-42");
        ClientSession.SkillBarKey("Ada", null).ShouldBe("dev:Ada");
    }

    [Fact]
    public void The_autopilot_and_auto_battle_send_the_skills_in_the_new_slot_order()
    {
        var (session, socket) = Playing(null, "Ada", Wind, Strike);
        var tree = session.Skills.ActiveSkills.ToArray();
        session.MoveSkillOnBar(0, 1).ShouldBeTrue();   // swap
        session.MoveSkillOnBar(1, 4).ShouldBeTrue();   // and move onto an empty slot
        var expected = Bar(session).Where(s => s is not null).ToArray();
        expected.ShouldNotBe(tree);   // the order really changed

        session.StartAutoBattle();
        session.Update(1, 1);
        var sent = socket.Sent.Last(s => s.Contains("start_autopilot"));
        var at = expected.Select(s => sent.IndexOf("\"" + s + "\"", StringComparison.Ordinal)).ToArray();
        at.ShouldAllBe(i => i >= 0);
        at.ShouldBe(at.OrderBy(i => i).ToArray());   // in slot order

        var start = session.Autopilot.BuildBattleStart(session.Skills, session.Hotbar.SlotCount);
        start.Skills.Select(s => s.Skill).ToArray().ShouldBe(expected);
    }

    // ---- T-1082: pages of the bar ----

    [Fact]
    public void A_skill_on_page_two_is_cast_from_the_slot_the_arc_shows_for_it()
    {
        var (session, socket) = PlayingPaged(null, "Ada", Wind, Strike);
        var hotbar = session.Hotbar;
        hotbar.PageCount.ShouldBe(3);
        session.PlaceSkillOnBar(Wind, 7).ShouldBeTrue();   // page 2, its second slot
        session.Skills.SlotOf(Wind).ShouldBe(7);
        hotbar.PageOf(7).ShouldBe(1);

        // On page 1 the arc's second slot is bar slot 2, which does not hold it.
        hotbar.Slot(hotbar.BarIndex(1)).DisplayKey.ShouldNotBe(Wind);
        hotbar.NextPage().ShouldBeTrue();
        hotbar.Slot(hotbar.BarIndex(1)).DisplayKey.ShouldBe(Wind);

        socket.Sent.Clear();
        hotbar.Press(hotbar.BarIndex(1)).ShouldBe(HotbarPress.Activated);
        session.Update(1, 1);
        socket.Sent.ShouldContain(s => s.Contains("use_skill") && s.Contains(Wind));
    }

    [Fact]
    public void A_drag_on_page_two_moves_within_that_page_and_the_panel_places_onto_it()
    {
        var (session, _) = PlayingPaged(null, "Ada", Wind, Strike);
        var hotbar = session.Hotbar;
        hotbar.ShowPage(1).ShouldBeTrue();
        // The panel's drop on the arc's (or the panel's) third slot of page 2: bar slot 9.
        session.PlaceSkillOnBar(Strike, hotbar.BarIndex(2)).ShouldBeTrue();
        session.Skills.SkillAt(8).ShouldBe(Strike);
        // The arc's drag from its third slot to its sixth: bar slots 9 to 12.
        hotbar.Move(hotbar.BarIndex(2), hotbar.BarIndex(5)).ShouldBeTrue();
        session.Skills.SkillAt(11).ShouldBe(Strike);
        session.Skills.SkillAt(8).ShouldBeNull();
        hotbar.TakeOff(hotbar.BarIndex(5)).ShouldBeTrue();
        session.Skills.SlotOf(Strike).ShouldBe(-1);
        session.Skills.Bar.IsOff(Strike).ShouldBeTrue();
    }

    [Fact]
    public void Every_page_is_saved_per_character_and_restored_at_the_next_login_on_the_first_page()
    {
        var store = new Store();
        var (ada, _) = PlayingPaged(store, "Ada", Wind, Strike);
        ada.PlaceSkillOnBar(Wind, 6).ShouldBeTrue();     // page 2
        ada.PlaceSkillOnBar(Strike, 17).ShouldBeTrue();  // page 3, last slot
        ada.Hotbar.ShowPage(2);
        var stored = store.Prefs.SkillBars["dev:Ada"];
        stored.Length.ShouldBe(18);
        stored[6].ShouldBe(Wind);
        stored[17].ShouldBe(Strike);

        var (again, _) = PlayingPaged(store, "Ada", Wind, Strike);
        again.Hotbar.Page.ShouldBe(0, "a login starts on the first page");
        again.Skills.SkillAt(6).ShouldBe(Wind);
        again.Skills.SkillAt(17).ShouldBe(Strike);
        Enumerable.Range(0, 6).Select(again.Skills.SkillAt).ShouldAllBe(s => s == null);

        // A bar stored by the six-slot bar comes back on page 1, the new pages empty.
        var old = new Store();
        old.Prefs.SkillBars["dev:Bea"] = [Strike, null, Wind, null, null, null];
        var (bea, _) = PlayingPaged(old, "Bea", Wind, Strike);
        Bar(bea).ShouldBe([Strike, null, Wind, .. Enumerable.Repeat<string?>(null, 15)]);
    }

    [Fact]
    public void The_autopilot_takes_the_first_page_as_the_six_slot_bar_did()
    {
        var (session, socket) = PlayingPaged(null, "Ada", Wind, Strike);
        session.PlaceSkillOnBar(Strike, 9).ShouldBeTrue();   // page 2: not the autopilot's
        session.Hotbar.ShowPage(1);
        session.StartAutoBattle();
        session.Update(1, 1);
        var sent = socket.Sent.Last(s => s.Contains("start_autopilot"));
        sent.ShouldContain("\"" + Wind + "\"");
        sent.ShouldNotContain("\"" + Strike + "\"");
    }

    // ---- the preferences file ----

    [Fact]
    public void The_preferences_file_keeps_each_characters_bar_beside_the_other_choices()
    {
        var prefs = new UserPreferences { UiScale = 1.25, Minimap = false };
        prefs.SkillBars["dev:Ada"] = [Strike, null, Wind];
        prefs.SkillBars["character:c-1"] = [Bolt];
        var back = UserPreferences.Parse(prefs.ToJson());
        back.UiScale.ShouldBe(1.25);
        back.Minimap.ShouldBeFalse();
        back.SkillBars["dev:Ada"].ShouldBe([Strike, null, Wind]);
        back.SkillBars["character:c-1"].ShouldBe([Bolt]);
    }

    [Fact]
    public void A_file_without_bars_or_with_a_damaged_one_still_reads()
    {
        UserPreferences.Parse("{\"ui_scale\": 1.5}"u8).SkillBars.ShouldBeEmpty();
        var odd = UserPreferences.Parse("{\"skill_bars\": {\"dev:Ada\": [\"skill.a\", 3, {\"x\": 1}, null, \"\"], \"dev:Bea\": 7}, \"ui_scale\": 1.25}"u8);
        odd.SkillBars["dev:Ada"].ShouldBe(["skill.a", null, null, null, null]);
        odd.SkillBars.ContainsKey("dev:Bea").ShouldBeFalse();
        odd.UiScale.ShouldBe(1.25);   // what follows the bars is still read
        var long_ = UserPreferences.Parse(Encoding.UTF8.GetBytes("{\"skill_bars\": {\"dev:Ada\": [" + string.Join(",", Enumerable.Repeat("\"s\"", 100)) + "]}}"));
        long_.SkillBars["dev:Ada"].Length.ShouldBe(SkillBarLayout.MaxStored);
    }
}
