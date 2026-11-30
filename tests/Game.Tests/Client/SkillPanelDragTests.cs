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
/// T-816: a skill dragged from the Skills panel onto the bar, and one taken off it (ADR-002 rows 580–589). The bar's own drag is T-815's (<see cref="SkillBarTests"/>).
/// </summary>
public class SkillPanelDragTests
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

    /// <summary>The device's preferences file, in memory, through the JSON document as the real one keeps it.</summary>
    private sealed class Store : ISkillBarStore
    {
        public UserPreferences Prefs = new();

        public IReadOnlyList<string?>? Load(string character) => Prefs.SkillBars.TryGetValue(character, out var slots) ? slots : null;

        public IReadOnlyList<string>? LoadOff(string character) => Prefs.SkillBarsOff.TryGetValue(character, out var off) ? off : null;

        public void Save(string character, IReadOnlyList<string?> slots, IReadOnlyList<string> off)
        {
            var stored = UserPreferences.Parse(Prefs.ToJson());
            stored.SkillBars[character] = slots.ToArray();
            if (off.Count > 0) stored.SkillBarsOff[character] = off.ToArray();
            else stored.SkillBarsOff.Remove(character);
            Prefs = UserPreferences.Parse(stored.ToJson());
        }
    }

    private static readonly DisplayBundle Bundle = ClientBundleFixture.Bundle();

    private const string Wind = "skill.second_wind";
    private const string Strike = "skill.twin_strike";
    private const string Guard = "skill.iron_guard";
    private const string Shockwave = "skill.shockwave";   // in the warden's tree, never learned here
    private const string Tough = "skill.tough_body";      // passive

    private static SkillsMessage Warden(params string[] skills) =>
        new("job.warden", 0, skills.Select(s => new SkillLevelRecord(s, 1)).ToList(), [], []);

    private static (ClientSession Session, Socket Socket) Playing(Store? store, string name, int slots, params string[] skills)
    {
        var socket = new Socket();
        var session = new ClientSession(new ClientConfig { AllowCleartext = true, HotbarSlots = slots }, Bundle, socket, new Pcg32Random(1)) { SkillBarStore = store };
        session.Login(name, 0);
        socket.Events.Enqueue(new SocketEvent(SocketEventKind.Opened));
        socket.Push(new WelcomeMessage(1, 1, "map.starter_meadow", 10, null, "token"));
        socket.Push(new SnapshotMessage(1, "map.starter_meadow", 1,
            [new EntityRecord(1, EntityKinds.Player, "job.warden", new GridCell(5, 5), Directions.N, null, 0)], new VitalsRecord(40, 40, 10, 10)));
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
    public void A_skill_off_the_bar_dropped_on_an_empty_slot_takes_it()
    {
        var bar = new SkillBarLayout(4);
        IReadOnlyList<string> active = ["a", "b", "c"];
        bar.Arrange(active);
        bar.TakeOff(1, active).ShouldBeTrue();
        bar.Slots.ShouldBe(["a", null, "c", null]);
        bar.Place("b", 3, active).ShouldBeTrue();
        bar.Slots.ShouldBe(["a", null, "c", "b"]);
        bar.Off.ShouldBeEmpty();
    }

    [Fact]
    public void A_skill_off_the_bar_dropped_on_a_filled_slot_pushes_that_skill_off()
    {
        var bar = new SkillBarLayout(2);
        IReadOnlyList<string> active = ["a", "b", "c"];
        bar.Arrange(active);
        bar.Slots.ShouldBe(["a", "b"]);   // c waits off a full bar (row 562)
        bar.Place("c", 0, active).ShouldBeTrue();
        bar.Slots.ShouldBe(["c", "b"]);
        bar.Off.ShouldBe(["a"]);          // pushed off: kept learned, never put back by itself
        bar.Arrange(active).ShouldBeFalse();
        bar.Slots.ShouldBe(["c", "b"]);
    }

    [Fact]
    public void A_skill_on_the_bar_dropped_on_another_slot_swaps_with_it_as_a_bar_drag_does()
    {
        var bar = new SkillBarLayout(4);
        IReadOnlyList<string> active = ["a", "b", "c"];
        bar.Arrange(active);
        bar.Place("a", 2, active).ShouldBeTrue();
        bar.Slots.ShouldBe(["c", "b", "a", null]);   // the skill that was there goes to the dropped skill's old place
        bar.Place("a", 2, active).ShouldBeFalse();   // onto its own slot: nothing changes
        bar.Place("b", 3, active).ShouldBeTrue();
        bar.Slots.ShouldBe(["c", null, "a", "b"]);
        bar.Off.ShouldBeEmpty();
    }

    [Fact]
    public void A_skill_is_never_on_the_bar_twice()
    {
        var bar = new SkillBarLayout(5);
        IReadOnlyList<string> active = ["a", "b", "c", "d"];
        bar.Arrange(active);
        var random = new Pcg32Random(816);
        for (var i = 0; i < 2000; i++)
        {
            var skill = active[random.Next(active.Count)];
            var slot = random.Next(bar.Count);
            switch (random.Next(3))
            {
                case 0: bar.Place(skill, slot, active); break;
                case 1: bar.TakeOff(slot, active); break;
                default: bar.Move(slot, random.Next(bar.Count)); break;
            }
            bar.Slots.Where(s => s is not null).ShouldBeUnique();
            foreach (var off in bar.Off) bar.IndexOf(off).ShouldBe(-1);   // never on a slot and kept off at once
            bar.Off.ShouldBeUnique();
        }
    }

    [Fact]
    public void A_skill_taken_off_stays_off_until_it_is_put_back_and_one_waiting_does_not_jump_in()
    {
        var bar = new SkillBarLayout(2);
        IReadOnlyList<string> active = ["a", "b", "c"];
        bar.Arrange(active);
        bar.TakeOff(0, active).ShouldBeTrue();
        bar.Slots.ShouldBe([null, "b"]);           // c, waiting for a free slot, does not take the one the player just emptied
        bar.Off.ShouldBe(["a", "c"], ignoreOrder: true);
        bar.Arrange(["a", "b", "c", "d"]).ShouldBeTrue();
        bar.Slots.ShouldBe(["d", "b"]);            // a newly learned skill still lands on the bar by itself
        bar.Place("a", 0, ["a", "b", "c", "d"]).ShouldBeTrue();
        bar.Slots.ShouldBe(["a", "b"]);
        bar.Off.ShouldBe(["c", "d"], ignoreOrder: true);
        bar.TakeOff(0, active).ShouldBeTrue();
        bar.TakeOff(0, active).ShouldBeFalse();    // an empty slot
        bar.TakeOff(7, active).ShouldBeFalse();
    }

    [Fact]
    public void Forgetting_a_skill_kept_off_forgets_that_too_so_relearning_puts_it_on_the_bar()
    {
        var bar = new SkillBarLayout(3);
        bar.Arrange(["a", "b"]);
        bar.TakeOff(0, ["a", "b"]);
        bar.Off.ShouldBe(["a"]);
        bar.Arrange(["b"]).ShouldBeTrue();   // a reset forgot a
        bar.Off.ShouldBeEmpty();
        bar.Arrange(["a", "b"]);
        bar.Slots.ShouldBe(["a", "b", null]);
    }

    [Fact]
    public void Unknown_skills_and_slots_out_of_range_are_refused()
    {
        var bar = new SkillBarLayout(3);
        IReadOnlyList<string> active = ["a"];
        bar.Arrange(active);
        bar.Place("z", 1, active).ShouldBeFalse();   // not a learned active skill
        bar.Place("a", -1, active).ShouldBeFalse();
        bar.Place("a", 3, active).ShouldBeFalse();
        bar.Slots.ShouldBe(["a", null, null]);
    }

    [Fact]
    public void A_restored_off_list_drops_repeats_and_skills_that_are_on_a_slot()
    {
        var bar = new SkillBarLayout(3);
        bar.Restore(["a", null, null], ["a", "b", "b", ""]);
        bar.Off.ShouldBe(["b"]);
        bar.Arrange(["a", "b", "c"]);
        bar.Slots.ShouldBe(["a", "c", null]);
    }

    [Fact]
    public void Placing_and_taking_off_allocate_nothing()
    {
        var bar = new SkillBarLayout(6);
        IReadOnlyList<string> active = ["a", "b", "c", "d"];
        bar.Arrange(active);
        bar.TakeOff(0, active);
        bar.Place("a", 5, active);   // warm the off list's storage
        AllocationProbe.MinAllocatedBytes(() =>
        {
            bar.TakeOff(5, active);
            bar.Place("a", 4, active);
            bar.Place("b", 4, active);
            bar.Place("a", 1, active);
            bar.Arrange(active);
        }).ShouldBe(0);
    }

    // ---- the session ----

    [Fact]
    public void Passive_and_unlearned_skills_cannot_be_lifted_and_are_refused()
    {
        var (session, _) = Playing(null, "Ada", 6, Wind, Strike, Tough);
        session.Skills.CanPlace(Tough).ShouldBeFalse();       // passive: on the bar it would do nothing
        session.Skills.CanPlace(Shockwave).ShouldBeFalse();   // in the tree, not learned
        session.Skills.CanPlace(Strike).ShouldBeTrue();
        var before = Bar(session);
        session.PlaceSkillOnBar(Tough, 5).ShouldBeFalse();
        session.PlaceSkillOnBar(Shockwave, 5).ShouldBeFalse();
        session.PlaceSkillOnBar("skill.not_in_content", 5).ShouldBeFalse();
        Bar(session).ShouldBe(before);
    }

    [Fact]
    public void Before_the_servers_list_nothing_can_be_placed_or_taken_off()
    {
        var (session, _) = Playing(null, "Ada", 6);
        session.Skills.CanPlace(Strike).ShouldBeFalse();
        session.PlaceSkillOnBar(Strike, 0).ShouldBeFalse();
        session.TakeSkillOffBar(0).ShouldBeFalse();
    }

    [Fact]
    public void From_the_panel_to_an_empty_and_to_a_filled_slot_through_the_session()
    {
        var (session, _) = Playing(null, "Ada", 3, Wind, Strike, Guard);
        Bar(session).ShouldBe([Wind, Strike, Guard]);
        session.TakeSkillOffBar(2).ShouldBeTrue();
        Bar(session).ShouldBe([Wind, Strike, null]);
        session.PlaceSkillOnBar(Guard, 2).ShouldBeTrue();   // an empty slot
        Bar(session).ShouldBe([Wind, Strike, Guard]);
        session.TakeSkillOffBar(0).ShouldBeTrue();
        session.PlaceSkillOnBar(Wind, 1).ShouldBeTrue();    // a filled slot: Twin Strike goes off the bar
        Bar(session).ShouldBe([null, Wind, Guard]);
        session.Skills.Bar.Off.ShouldBe([Strike]);
        session.Skills.CanPlace(Strike).ShouldBeTrue();     // still learned, can be put back
        session.PlaceSkillOnBar(Strike, 0).ShouldBeTrue();
        Bar(session).ShouldBe([Strike, Wind, Guard]);
    }

    [Fact]
    public void A_skill_taken_off_through_the_bars_own_drag_stays_learned_and_can_be_put_back()
    {
        var (session, socket) = Playing(null, "Ada", 6, Wind, Strike);
        var slot = session.Skills.SlotOf(Strike);
        session.Hotbar.TakeOff(slot).ShouldBeTrue();   // the remove target, through the hotbar's arranger
        session.Skills.SlotOf(Strike).ShouldBe(-1);
        session.Skills.Level(Strike).ShouldBe(1);
        socket.Sent.ShouldBeEmpty();                   // the server never hears of the bar
        Hear(session, socket, Warden(Wind, Strike, Guard));   // a new skill learned: it lands, Twin Strike stays off
        session.Skills.SlotOf(Strike).ShouldBe(-1);
        session.Skills.SlotOf(Guard).ShouldBeGreaterThanOrEqualTo(0);
        session.PlaceSkillOnBar(Strike, 5).ShouldBeTrue();
        session.Skills.SlotOf(Strike).ShouldBe(5);
        session.Hotbar.TakeOff(4).ShouldBeFalse();     // an empty slot
    }

    [Fact]
    public void The_bar_and_the_skills_kept_off_are_stored_per_character_and_come_back()
    {
        var store = new Store();
        var (ada, _) = Playing(store, "Ada", 3, Wind, Strike, Guard);
        ada.TakeSkillOffBar(0).ShouldBeTrue();
        ada.PlaceSkillOnBar(Wind, 2).ShouldBeTrue();   // Iron Guard pushed off
        var made = Bar(ada);
        made.ShouldBe([null, Strike, Wind]);
        store.Prefs.SkillBars["dev:Ada"].ShouldBe(made);
        store.Prefs.SkillBarsOff["dev:Ada"].ShouldBe([Guard]);

        // Another character on the same device: its own bar, nothing kept off.
        var (bea, _) = Playing(store, "Bea", 3, Wind, Strike, Guard);
        Bar(bea).ShouldBe([Wind, Strike, Guard]);
        store.Prefs.SkillBarsOff.ContainsKey("dev:Bea").ShouldBeFalse();

        // Ada on a new session: the empty slot stays empty (Iron Guard does not fill it by itself).
        var (again, _) = Playing(store, "Ada", 3, Wind, Strike, Guard);
        Bar(again).ShouldBe(made);
        again.Skills.Bar.Off.ShouldBe([Guard]);
        again.PlaceSkillOnBar(Guard, 0).ShouldBeTrue();
        store.Prefs.SkillBarsOff.ContainsKey("dev:Ada").ShouldBeFalse();
    }

    [Fact]
    public void The_autopilot_and_auto_battle_use_only_the_skills_on_the_bar()
    {
        var (session, socket) = Playing(null, "Ada", 6, Wind, Strike, Guard);
        session.TakeSkillOffBar(session.Skills.SlotOf(Wind)).ShouldBeTrue();
        session.PlaceSkillOnBar(Guard, 5).ShouldBeTrue();
        var onBar = Bar(session).Where(s => s is not null).ToArray();
        onBar.ShouldBe([Strike, Guard]);

        session.Autopilot.BuildBattleStart(session.Skills, session.Hotbar.SlotCount).Skills.Select(s => s.Skill).ToArray().ShouldBe(onBar);
        session.StartAutoBattle();
        session.Update(1, 1);
        var sent = socket.Sent.Last(s => s.Contains("start_autopilot"));
        sent.ShouldNotContain(Wind);   // taken off: the autopilot does not use it
        sent.IndexOf(Strike, StringComparison.Ordinal).ShouldBeLessThan(sent.IndexOf(Guard, StringComparison.Ordinal));
    }

    // ---- the preferences file ----

    [Fact]
    public void The_preferences_file_keeps_the_skills_kept_off_and_an_older_file_reads_without_them()
    {
        var prefs = new UserPreferences();
        prefs.SkillBars["dev:Ada"] = [Strike, null];
        prefs.SkillBarsOff["dev:Ada"] = [Wind, Guard];
        var back = UserPreferences.Parse(prefs.ToJson());
        back.SkillBars["dev:Ada"].ShouldBe([Strike, null]);
        back.SkillBarsOff["dev:Ada"].ShouldBe([Wind, Guard]);

        UserPreferences.Parse("{\"skill_bars\": {\"dev:Ada\": [\"skill.a\"]}}"u8).SkillBarsOff.ShouldBeEmpty();
        var odd = UserPreferences.Parse("{\"skill_bars_off\": {\"dev:Ada\": [\"skill.a\", 3, null, \"\"], \"dev:Bea\": 1}, \"ui_scale\": 1.25}"u8);
        odd.SkillBarsOff["dev:Ada"].ShouldBe(["skill.a"]);
        odd.SkillBarsOff.ContainsKey("dev:Bea").ShouldBeFalse();
        odd.UiScale.ShouldBe(1.25);
    }
}
