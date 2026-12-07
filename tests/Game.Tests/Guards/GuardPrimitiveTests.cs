using Game.Server.Events;
using Game.Server.World;
using Game.Server.World.Autopilot;
using Game.Server.World.Calendar;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Quests;
using Game.Shared.Calendar;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.Wardrobe;
using Game.Shared.World;
using Game.Tests.Calendar;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.Guards;

/// <summary>
/// One small map running the calendar system, movement and the dialogue system under a wall time the test sets (T-1017). <c>npc.gate</c> is always there, with a
/// checkpoint lane two rows south of it that opens <c>dialogue.gate</c>; <c>npc.watch</c> keeps <c>schedule.night</c> (22:00 to 06:00, Manila) and has a checkpoint
/// of its own in a corner. <c>dialogue.gate</c> has a node that waits 500 ms before its choices and one that waits 300 ms before its continue.
/// </summary>
public sealed class GuardRig
{
    public const string Night = "schedule.night";
    public const string Gate = "npc.gate";
    public const string Watch = "npc.watch";
    public const string GateCheck = "dialogue.gate";
    public const string GateTalk = "dialogue.gate_talk";
    public static readonly GridCell GateCell = new(10, 6);
    public static readonly GridCell WatchCell = new(3, 2);
    public static readonly GridRect Lane = new(8, 8, 8, 1);       // x 8..15 on row 8: (10, 8) is two cells from the gate, (15, 8) five
    public static readonly GridRect WatchLane = new(2, 4, 3, 1);  // x 2..4 on row 4, two cells from the watch
    public static readonly long Noon = Cal.Mnl(2026, 12, 7, 12);
    public static readonly long Evening = Cal.Mnl(2026, 12, 7, 22);
    public static readonly long Morning = Cal.Mnl(2026, 12, 8, 6);

    public readonly WorldTime Time = new();
    public readonly GameWorld World;
    public readonly ListLog Log = new();
    public readonly List<(long Tick, IGameEvent Event)> Events = new();

    /// <param name="startUtcMs">The wall time before the first tick; null leaves the calendar unknown.</param>
    /// <param name="zones">The map's zones; the two checkpoints when not given.</param>
    public GuardRig(long? startUtcMs, GridZone[]? zones = null)
    {
        var calendar = GameCalendar.Create(Cal.Settings(), Cal.Manila, [Cal.Schedule(Night, Cal.Window("22:00", "06:00"))]);
        if (startUtcMs is { } start) Time.Advance(start);
        var npcs = new NpcDef[]
        {
            new() { Id = Gate, Name = "Gate", DialogueId = GateTalk },
            new() { Id = Watch, Name = "Watch", DialogueId = GateTalk, ScheduleId = Night },
        };
        var content = new DialogueContent(npcs, [Check(), Talk()], new DialogueBalanceDef { TalkRange = 2 });
        var pipeline = new SystemPipeline()
            .Add(() => new CalendarSystem(calendar, Time))
            .Add(() => new MovementSystem(TestGrids.Roomy))
            .Add(() => new DialogueSystem(content, new InMemorySavePointStore()));
        var cells = Enumerable.Repeat(CellFlagBits.Walkable, 20 * 12).ToArray();
        var grid = MapGrid.Create(new MapGridFile
        {
            MapId = TestCombat.MapId, Width = 20, Height = 12, Cells = Convert.ToBase64String(cells),
            Npcs = [new GridNpc { NpcId = Gate, Cell = GateCell, Facing = Directions.S }, new GridNpc { NpcId = Watch, Cell = WatchCell, Facing = Directions.S }],
            Zones = zones ??
            [
                new GridZone { Kind = ZoneKinds.Checkpoint, Area = Lane, DialogueId = GateCheck, NpcId = Gate },
                new GridZone { Kind = ZoneKinds.Checkpoint, Area = WatchLane, DialogueId = GateCheck, NpcId = Watch },
            ],
        });
        World = new GameWorld([grid], pipeline, 1, new ManualClock(), Log);
        Instance.Events.SubscribeAll(e => Events.Add((Instance.TickNumber, e)));
    }

    public MapInstance Instance => World.GetInstance(TestCombat.MapId);

    public DialogueSystem Dialogue => Instance.Systems.OfType<DialogueSystem>().Single();

    private static DialogueDef Check() => new()
    {
        Id = GateCheck, Name = "Gate check", Start = "ask",
        Nodes = new Dictionary<string, DialogueNodeDef>
        {
            ["ask"] = new()
            {
                Text = "Papers.", SpeakerNpcId = Gate,
                Choices = [new() { Text = "sign", Next = "wait" }, new() { Text = "hold on", Next = "hold" }, new() { Text = "no", Next = null }],
            },
            ["wait"] = new()
            {
                Text = "Sign here.", MinMs = 500,
                Choices =
                [
                    new() { Text = "done", Next = "end" },
                    new() { Text = "by night", Next = "end", Conditions = [new ScheduleActiveCondition { ScheduleId = Night }] },
                ],
            },
            ["hold"] = new() { Text = "One moment.", MinMs = 300, Next = "end" },
            ["end"] = new() { Text = "Pass." },
        },
    };

    private static DialogueDef Talk() => new()
    {
        Id = GateTalk, Name = "Gate talk", Start = "hello",
        Nodes = new Dictionary<string, DialogueNodeDef> { ["hello"] = new() { Text = "Hello." } },
    };

    public EntityId Join(GridCell cell)
    {
        var id = World.Spawn(EntityKind.Player, TestCombat.MapId, cell, Directions.S, e => e.Stats = TestCombat.PlayerSheet());
        Ticks(2);
        return id;
    }

    public Entity Get(EntityId id) => Instance.TryGetEntity(id, out var e) ? e : throw new InvalidOperationException($"{id} is gone");

    public List<Entity> Npcs(string npcId) => Instance.Entities.Where(e => e.Kind == EntityKind.Npc && e.DefinitionId == npcId).ToList();

    public void Send(IIntent intent) => World.TryEnqueue(intent).ShouldBe(EnqueueResult.Accepted);

    public void Ticks(int n = 1)
    {
        for (var i = 0; i < n; i++) Instance.Tick();
    }

    public void TickUntil(Func<bool> done, string what, int max = 200)
    {
        for (var i = 0; i < max && !done(); i++) Ticks();
        done().ShouldBeTrue(what);
    }

    public List<T> Of<T>() where T : IGameEvent => Events.Select(e => e.Event).OfType<T>().ToList();

    /// <summary>The checkpoint nodes shown to the player so far, as node keys.</summary>
    public List<string> Checked(EntityId player) => Of<DialogueShown>().Where(e => e.Player == player && e.DialogueId == GateCheck).Select(e => e.NodeKey).ToList();

    /// <summary>Walks the player to the cell and waits until it stands there.</summary>
    public void Walk(EntityId player, GridCell cell)
    {
        Send(new MoveTo(player, cell));
        TickUntil(() => Get(player).Cell.Equals(cell), $"the walk to {cell}");
        Ticks(2);   // the step's event is delivered at the end of its tick; the dialogue system acts on the next
    }
}

/// <summary>
/// T-1017, the primitives behind the guards, each on its own: NPCs that keep a schedule, checkpoint zones, a node's wait, a status that shows an outfit, and the
/// <c>slay</c> rule of a map's safe zones. The guards of the real content are in <see cref="GuardContentTests"/>.
/// </summary>
public class GuardPrimitiveTests
{
    // ---- NPCs that keep a schedule ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void An_npc_with_a_schedule_stands_there_at_boot_only_while_its_schedule_is_active()
    {
        var night = new GuardRig(GuardRig.Evening + Cal.Hour);
        night.Ticks(2);
        var watch = night.Npcs(GuardRig.Watch).ShouldHaveSingleItem("the server started at night: he is there, though no schedule 'started'");
        (watch.Cell, watch.Facing).ShouldBe((GuardRig.WatchCell, Directions.S));
        night.Of<ScheduleStarted>().ShouldBeEmpty("the first look at the calendar raises no edge");
        night.Dialogue.NpcCount.ShouldBe(2);

        var day = new GuardRig(GuardRig.Noon);
        day.Ticks(2);
        day.Npcs(GuardRig.Watch).ShouldBeEmpty();
        day.Npcs(GuardRig.Gate).Count.ShouldBe(1, "an NPC without a schedule is always there");
        day.Dialogue.NpcCount.ShouldBe(1);
    }

    [Fact]
    public void It_appears_when_the_schedule_starts_and_leaves_when_it_ends_with_whatever_was_open()
    {
        var rig = new GuardRig(GuardRig.Noon);
        var player = rig.Join(new GridCell(3, 3));
        rig.Npcs(GuardRig.Watch).ShouldBeEmpty();

        rig.Time.Advance(GuardRig.Evening);
        rig.Ticks(3);
        var watch = rig.Npcs(GuardRig.Watch).ShouldHaveSingleItem();
        rig.Dialogue.NpcCount.ShouldBe(2);

        rig.Send(new TalkTo(player, watch.Id));
        rig.Ticks(2);
        rig.Dialogue.SessionCount.ShouldBe(1);

        rig.Time.Advance(GuardRig.Morning);
        rig.Ticks(4);
        rig.Npcs(GuardRig.Watch).ShouldBeEmpty("06:00 is not part of the night");
        rig.Of<DialogueEnded>().Last(e => e.Player == player).Reason.ShouldBe(DialogueEndReasons.NpcGone);
        rig.Dialogue.SessionCount.ShouldBe(0);
        rig.Dialogue.NpcCount.ShouldBe(1);

        rig.Time.Advance(GuardRig.Morning + 16 * Cal.Hour);   // 22:00 again
        rig.Ticks(3);
        rig.Npcs(GuardRig.Watch).Count.ShouldBe(1, "one, not two: the next night");
    }

    [Fact]
    public void While_the_calendar_is_unknown_it_is_not_there_and_it_comes_when_the_first_wall_time_is_a_night()
    {
        var rig = new GuardRig(null);
        rig.Ticks(5);
        rig.Npcs(GuardRig.Watch).ShouldBeEmpty("no wall time yet: nothing is active");

        rig.Time.Advance(GuardRig.Evening + Cal.Hour);   // the first look: no ScheduleStarted is raised for it
        rig.Ticks(2);
        rig.Npcs(GuardRig.Watch).Count.ShouldBe(1);
        rig.Of<ScheduleStarted>().ShouldBeEmpty();
    }

    // ---- checkpoints -------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Walking_into_a_checkpoint_opens_its_dialogue_once_per_entry()
    {
        var rig = new GuardRig(GuardRig.Noon);
        var player = rig.Join(new GridCell(10, 10));

        rig.Walk(player, new GridCell(10, 8));
        var shown = rig.Of<DialogueShown>().ShouldHaveSingleItem();
        (shown.Player, shown.DialogueId, shown.NodeKey, shown.Speaker).ShouldBe((player, GuardRig.GateCheck, "ask", GuardRig.Gate));
        shown.Npc.ShouldBe(rig.Npcs(GuardRig.Gate).Single().Id, "it is held with the NPC the zone names");
        rig.Of<NpcTalked>().ShouldBeEmpty("a checkpoint is no talk: no quest counts it");
        rig.Get(player).Cell.ShouldBe(new GridCell(10, 8), "and the player walked where it wanted");

        rig.Ticks(30);
        rig.Checked(player).Count.ShouldBe(1, "not again while it stands there");
        rig.Walk(player, new GridCell(12, 8));
        rig.Checked(player).Count.ShouldBe(1, "nor while it walks inside the zone");

        rig.Send(new DialogueClose(player));
        rig.Ticks(2);
        rig.Dialogue.SessionCount.ShouldBe(0);
        rig.Walk(player, new GridCell(11, 8));
        rig.Checked(player).Count.ShouldBe(1, "closed and still inside: nothing opens");

        rig.Walk(player, new GridCell(11, 9));
        rig.Walk(player, new GridCell(11, 8));
        rig.Checked(player).ShouldBe(["ask", "ask"], "out and in again is a new entry");
    }

    [Fact]
    public void A_checkpoint_dialogue_lasts_in_the_zone_or_near_the_npc_and_ends_when_the_player_walks_on()
    {
        var rig = new GuardRig(GuardRig.Noon);
        var far = rig.Join(new GridCell(15, 10));
        rig.Walk(far, new GridCell(15, 8));   // five cells from the gate: beyond the talk range, inside the zone
        rig.Ticks(20);
        rig.Dialogue.SessionCount.ShouldBe(1, "it lasts while the player stands in the zone it walked into");
        rig.Walk(far, new GridCell(15, 10));
        rig.Of<DialogueEnded>().Last(e => e.Player == far).Reason.ShouldBe(DialogueEndReasons.MovedAway);

        var through = rig.Join(new GridCell(10, 10));
        rig.Send(new MoveTo(through, new GridCell(10, 2)));   // straight through the lane and past the gate
        rig.TickUntil(() => rig.Get(through).Cell.Equals(new GridCell(10, 2)), "the walk through the checkpoint");
        rig.Ticks(2);
        rig.Checked(through).ShouldBe(["ask"]);
        rig.Of<DialogueEnded>().Last(e => e.Player == through).Reason.ShouldBe(DialogueEndReasons.MovedAway, "nobody is stopped: walking on ends it");
        rig.Dialogue.SessionCount.ShouldBe(0);
    }

    [Fact]
    public void A_checkpoint_leaves_a_talk_a_walk_to_a_talk_and_the_autopilot_alone()
    {
        var rig = new GuardRig(GuardRig.Noon);
        var talking = rig.Join(new GridCell(10, 7));
        var gate = rig.Npcs(GuardRig.Gate).Single().Id;
        rig.Send(new TalkTo(talking, gate));
        rig.Ticks(2);
        rig.Walk(talking, new GridCell(10, 8));   // into the lane, still within talking range
        rig.Checked(talking).ShouldBeEmpty("it is in a dialogue already");
        rig.Of<DialogueShown>().Count(e => e.Player == talking && e.DialogueId == GuardRig.GateTalk).ShouldBe(1);

        var walking = rig.Join(new GridCell(10, 11));
        rig.Send(new TalkTo(walking, gate));       // the walk to the gate crosses the lane
        rig.TickUntil(() => rig.Of<DialogueShown>().Any(e => e.Player == walking), "the talk the player asked for");
        rig.Ticks(3);
        rig.Checked(walking).ShouldBeEmpty("it is on its way to a talk");
        rig.Of<DialogueShown>().Last(e => e.Player == walking).DialogueId.ShouldBe(GuardRig.GateTalk);

        var auto = rig.Join(new GridCell(13, 10));
        rig.Get(auto).Autopilot = new AutopilotRun(rig.Get(auto), [], [], new AutopilotUsage()) { Status = new AutopilotStatus(AutopilotModes.Running, null, null, null) };
        rig.Walk(auto, new GridCell(13, 8));
        rig.Checked(auto).ShouldBeEmpty("the autopilot is on");
        rig.Get(auto).Autopilot!.Status = new AutopilotStatus(AutopilotModes.Off, null, null, null);
        rig.Walk(auto, new GridCell(13, 9));
        rig.Walk(auto, new GridCell(13, 8));
        rig.Checked(auto).ShouldBe(["ask"], "a run that ended is no reason");
    }

    [Fact]
    public void A_checkpoint_opens_nothing_while_its_npc_is_not_on_the_map()
    {
        var rig = new GuardRig(GuardRig.Noon);
        var player = rig.Join(new GridCell(3, 6));
        rig.Walk(player, new GridCell(3, 4));
        rig.Of<DialogueShown>().ShouldBeEmpty("the watch is off duty by day");

        rig.Time.Advance(GuardRig.Evening);
        rig.Ticks(3);
        rig.Checked(player).ShouldBeEmpty("his arrival is no entry: the player stood there already");
        rig.Walk(player, new GridCell(3, 6));
        rig.Walk(player, new GridCell(3, 4));
        var shown = rig.Of<DialogueShown>().ShouldHaveSingleItem();
        shown.Npc.ShouldBe(rig.Npcs(GuardRig.Watch).Single().Id);
    }

    [Fact]
    public void A_checkpoint_whose_dialogue_or_npc_the_content_does_not_have_is_an_error_at_the_maps_first_tick_and_is_not_there()
    {
        // The validator reports it first (GuardContentTests); a server that runs such a grid anyway says so once, like for a placement of an unknown NPC, and goes on.
        var rig = new GuardRig(GuardRig.Noon, [new GridZone { Kind = ZoneKinds.Checkpoint, Area = GuardRig.Lane, DialogueId = "dialogue.none", NpcId = GuardRig.Gate }]);
        var player = rig.Join(new GridCell(10, 10));
        rig.Log.Lines.Where(l => l.StartsWith("ERROR", StringComparison.Ordinal)).ShouldHaveSingleItem().ShouldContain("checkpoint with unknown dialogue 'dialogue.none'");
        rig.Walk(player, new GridCell(10, 8));
        rig.Of<DialogueShown>().ShouldBeEmpty();
        rig.Npcs(GuardRig.Gate).Count.ShouldBe(1, "the map's NPCs are placed all the same");

        var other = new GuardRig(GuardRig.Noon, [new GridZone { Kind = ZoneKinds.Checkpoint, Area = GuardRig.Lane, DialogueId = GuardRig.GateCheck, NpcId = "npc.none" }]);
        other.Ticks(3);
        other.Log.Lines.Where(l => l.StartsWith("ERROR", StringComparison.Ordinal)).ShouldHaveSingleItem().ShouldContain("checkpoint with unknown npc 'npc.none'");
    }

    // ---- a node's wait -----------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_node_with_min_ms_takes_no_choice_before_it_has_been_shown_that_long()
    {
        var rig = new GuardRig(GuardRig.Noon);
        var player = rig.Join(new GridCell(10, 10));
        rig.Walk(player, new GridCell(10, 8));
        rig.Of<DialogueShown>().Last().WaitMs.ShouldBe(0, "a node without min_ms has no wait");

        rig.Send(new DialogueChoose(player, 0));   // sign: to the node that waits 500 ms
        rig.Ticks(2);
        var waiting = rig.Of<DialogueShown>().Last();
        (waiting.NodeKey, waiting.WaitMs).ShouldBe(("wait", 500));
        var shownAt = rig.Events.Last(e => e.Event is DialogueShown).Tick;

        rig.Send(new DialogueChoose(player, 0));
        rig.Ticks(2);
        var refused = rig.Of<DialogueRefused>().ShouldHaveSingleItem();
        (refused.Intent, refused.Reason).ShouldBe((MessageTypes.DialogueChoice, DialogueReasons.TooSoon));
        rig.Checked(player).Last().ShouldBe("wait", "nothing changed");

        while (rig.Instance.TickNumber < shownAt + 4) rig.Ticks();   // the tick that runs next is 400 ms after the node was shown
        rig.Send(new DialogueChoose(player, 0));
        rig.Ticks(1);
        rig.Of<DialogueRefused>().Count.ShouldBe(2, "400 ms is still too soon");

        rig.Send(new DialogueChoose(player, 0));   // handled in the tick 500 ms after
        rig.Ticks(2);
        rig.Of<DialogueRefused>().Count.ShouldBe(2);
        rig.Checked(player).Last().ShouldBe("end");
    }

    [Fact]
    public void The_wait_also_holds_a_continue_and_showing_the_node_again_does_not_start_it_over()
    {
        var rig = new GuardRig(GuardRig.Evening - 300);   // 300 ms before the night starts
        var player = rig.Join(new GridCell(10, 10));
        rig.Walk(player, new GridCell(10, 8));

        rig.Send(new DialogueChoose(player, 1));   // hold on: a node with a continue that waits 300 ms
        rig.Ticks(2);
        (rig.Of<DialogueShown>().Last().NodeKey, rig.Of<DialogueShown>().Last().WaitMs, rig.Of<DialogueShown>().Last().More).ShouldBe(("hold", 300, true));
        rig.Send(new DialogueChoose(player, 0));
        rig.Ticks(2);
        rig.Of<DialogueRefused>().ShouldHaveSingleItem().Reason.ShouldBe(DialogueReasons.TooSoon);
        rig.Ticks(3);
        rig.Send(new DialogueChoose(player, 0));
        rig.Ticks(2);
        rig.Checked(player).Last().ShouldBe("end");

        // Again, to the node whose choices change when the night starts: the node is sent again with what is left of its wait.
        rig.Send(new DialogueChoose(player, 0));   // the end node's continue ends the dialogue
        rig.Ticks(2);
        rig.Walk(player, new GridCell(10, 9));
        rig.Walk(player, new GridCell(10, 8));
        rig.Send(new DialogueChoose(player, 0));
        rig.Ticks(2);
        var first = rig.Of<DialogueShown>().Last();
        (first.NodeKey, first.WaitMs, first.Choices.Count).ShouldBe(("wait", 500, 1));
        var shownAt = rig.Events.Last(e => e.Event is DialogueShown).Tick;

        rig.Time.Advance(GuardRig.Evening);
        rig.TickUntil(() => rig.Of<DialogueShown>().Last().Choices.Count == 2, "the node shown again with the night's choice");
        var again = rig.Events.Last(e => e.Event is DialogueShown);
        var left = 500 - (int)(again.Tick - shownAt) * TickRate.IntervalMs;
        left.ShouldBeInRange(100, 400);
        ((DialogueShown)again.Event).WaitMs.ShouldBe(left, "what is left, not the whole wait again");
    }

    // ---- a status that shows an outfit: the wardrobe's rule -----------------------------------------------------------------------------------

    private const string Cloak = "outfit.rain_cloak";
    private const string Garland = "outfit.harvest_garland";

    private static WardrobeRules Rules(params StatusDef[] statuses) => new(TestGrids.SampleContent.Outfits.All, statuses);

    [Fact]
    public void A_status_outfit_takes_the_slots_it_covers_over_the_choice_without_being_owned_and_even_while_hidden()
    {
        var rules = Rules(new StatusDef { Id = "status.party", ShownOutfit = Garland }, new StatusDef { Id = "status.plain" });
        var state = new WardrobeState();
        WardrobeRules.Grant(state, Cloak);
        foreach (var slot in new[] { OutfitSlots.Head, OutfitSlots.Body, OutfitSlots.Back }) rules.Choose(state, slot, Cloak, Genders.Male).ShouldBeNull();

        rules.Shown(state, Genders.Male, []).ShouldBe(rules.Shown(state, Genders.Male), "no status: the wardrobe's own rule");
        rules.Shown(state, Genders.Male, ["status.plain", "status.unknown"]).ShouldBe(rules.Shown(state, Genders.Male), "a status without an outfit shows nothing");

        // The garland has a head and a body piece: those two slots are its, the back keeps the cloak.
        rules.Shown(state, Genders.Male, ["status.party"]).ShouldBe(
            [new ShownOutfit(OutfitSlots.Head, Garland), new ShownOutfit(OutfitSlots.Body, Garland), new ShownOutfit(OutfitSlots.Back, Cloak)]);
        state.Owned.ShouldBe([Cloak], "the wardrobe does not come to own it");
        state.Chosen[OutfitSlots.Body].ShouldBe(Cloak, "and its choices are untouched");

        state.Hidden = true;
        rules.Shown(state, Genders.Male, ["status.party"]).ShouldBe([new ShownOutfit(OutfitSlots.Head, Garland), new ShownOutfit(OutfitSlots.Body, Garland)],
            "hiding hides the character's own choices; the status's outfit is not one of them");
        rules.Shown(new WardrobeState(), Genders.Female, ["status.party"]).Count.ShouldBe(2, "a character with an empty wardrobe shows it too");
    }

    [Fact]
    public void Of_two_status_outfits_the_later_one_shows_and_a_piece_for_the_other_gender_does_not()
    {
        var rules = Rules(new StatusDef { Id = "status.party", ShownOutfit = Garland }, new StatusDef { Id = "status.rain", ShownOutfit = Cloak },
            new StatusDef { Id = "status.lost", ShownOutfit = "outfit.long_gone" });
        var state = new WardrobeState();

        rules.Shown(state, Genders.Female, ["status.party", "status.rain"]).ShouldBe(
            [new ShownOutfit(OutfitSlots.Head, Cloak), new ShownOutfit(OutfitSlots.Body, Cloak), new ShownOutfit(OutfitSlots.Back, Cloak)]);
        rules.Shown(state, Genders.Female, ["status.rain", "status.party"]).ShouldBe(
            [new ShownOutfit(OutfitSlots.Head, Garland), new ShownOutfit(OutfitSlots.Body, Garland), new ShownOutfit(OutfitSlots.Back, Cloak)]);
        // The cloak's coats are cut per gender: a character with no gender gets the hood and the cape only.
        rules.Shown(state, null, ["status.rain"]).ShouldBe([new ShownOutfit(OutfitSlots.Head, Cloak), new ShownOutfit(OutfitSlots.Back, Cloak)]);

        rules.OutfitOfStatus("status.rain").ShouldBe(Cloak);
        rules.OutfitOfStatus("status.lost").ShouldBeNull("an outfit the content does not have shows nothing");
        rules.AnyStatusOutfit.ShouldBeTrue();
        new WardrobeRules(TestGrids.SampleContent.Outfits.All).AnyStatusOutfit.ShouldBeFalse("rules without statuses know none");
    }

    // ---- safe_zone_monsters: slay ------------------------------------------------------------------------------------------------------------

    private const string GuardNpc = "npc.guard";
    private static readonly GridRect Safe = new(0, 0, 4, 4);
    private static readonly MonsterDef Pest = TestCombat.Monster("monster.pest", maxHp: 500, baseExp: 40, jobExp: 20, drops: ["drop.sure"]);
    private static readonly DropTableDef Sure = TestCombat.Drops("drop.sure", new DropEntryDef { ItemId = "item.gel_glob", Chance = 1 });

    private static CombatRig Slaying(bool slay = true, string? guard = GuardNpc, bool aoi = false) =>
        new(TestCombat.Open(12, 8, safe: [Safe]), [Pest], drops: [Sure], aoi: aoi,
            slayMaps: slay ? new Dictionary<string, string?> { [TestCombat.MapId] = guard } : null);

    [Fact]
    public void With_slay_a_monster_in_a_safe_zone_dies_credited_to_no_one()
    {
        var rig = Slaying();
        var player = rig.AddPlayer(new GridCell(6, 5));
        var pest = rig.AddMonster(Pest, new GridCell(7, 5));
        var other = rig.AddMonster(Pest, new GridCell(9, 5));
        rig.Ticks(2);
        rig.Send(new AttackTarget(player, pest));
        rig.TickUntil(() => rig.Of<DamageDealt>().Any(d => d.Target == pest && d.Amount > 0), what: "a hit on the pest");
        rig.Combat.DamageLog(pest).ShouldNotBeEmpty("the player has a damage share: a kill now would pay it");
        var hp = rig.Hp(pest);
        hp.ShouldBeGreaterThan(0);

        rig.Get(pest).Cell = new GridCell(2, 2);   // it is in the safe zone now, however it got there
        rig.Ticks(2);

        rig.Get(pest).Dead.ShouldBeTrue();
        rig.Hp(pest).ShouldBe(0);
        var died = rig.Of<EntityDied>().ShouldHaveSingleItem();
        (died.Entity, died.Killer, died.DefinitionId).ShouldBe((pest, (EntityId?)null, Pest.Id));
        var slain = rig.Of<MonsterSlain>().ShouldHaveSingleItem();
        (slain.Monster, slain.MonsterId, slain.Cell, slain.Guard, slain.Hp).ShouldBe((pest, Pest.Id, new GridCell(2, 2), (EntityId?)null, hp), "no guard stands on this map");
        rig.Of<MonsterKilled>().ShouldBeEmpty("no kill credit: quests count MonsterKilled");
        rig.Of<ExpGained>().ShouldBeEmpty();
        rig.Of<ItemDropped>().ShouldBeEmpty("a drop table that always drops dropped nothing");
        rig.Combat.GroundItemCount.ShouldBe(0);
        if (rig.Progressions.TryGet(player, out var progress)) (progress.BaseExp, progress.JobExp).ShouldBe((0L, 0L));
        rig.Combat.DamageLog(pest).ShouldBeEmpty();

        rig.Get(other).Dead.ShouldBeFalse("a monster outside the safe zones is left alone");
        rig.Hp(other).ShouldBe(500);
    }

    [Fact]
    public void Without_the_rule_a_monster_in_a_safe_zone_lives_and_a_players_summon_always_does()
    {
        var plain = Slaying(slay: false);
        var pest = plain.AddMonster(Pest, new GridCell(2, 2));
        plain.Ticks(5);
        plain.Get(pest).Dead.ShouldBeFalse("ignore is the default");
        plain.Of<MonsterSlain>().ShouldBeEmpty();

        var rig = Slaying();
        var summon = rig.World.Spawn(EntityKind.Monster, TestCombat.MapId, new GridCell(1, 1), Directions.S, e =>
        {
            e.DefinitionId = Pest.Id;
            e.Stats = rig.Catalog.CreateStats(Pest);
            e.SummonedByPlayer = true;
        });
        var wild = rig.AddMonster(Pest, new GridCell(3, 3));
        var edge = rig.AddMonster(Pest, new GridCell(4, 3));   // the first cell east of the zone
        rig.Ticks(3);
        rig.Get(summon).Dead.ShouldBeFalse("a monster on the players' side is never slain");
        rig.Get(wild).Dead.ShouldBeTrue();
        rig.Get(edge).Dead.ShouldBeFalse();
        rig.Of<MonsterSlain>().Select(e => e.Monster).ShouldBe([wild]);
        rig.Ticks(5);
        rig.Of<MonsterSlain>().Count.ShouldBe(1, "once: a dead monster is not slain again");
    }

    [Fact]
    public void The_nearest_guard_of_the_map_is_named_and_observers_are_shown_one_hit_from_it()
    {
        var rig = Slaying(aoi: true);
        var near = rig.World.Spawn(EntityKind.Npc, TestCombat.MapId, new GridCell(1, 3), Directions.S, e => e.DefinitionId = GuardNpc);
        rig.World.Spawn(EntityKind.Npc, TestCombat.MapId, new GridCell(10, 6), Directions.S, e => e.DefinitionId = GuardNpc);
        rig.World.Spawn(EntityKind.Npc, TestCombat.MapId, new GridCell(2, 3), Directions.S, e => e.DefinitionId = "npc.bystander");   // nearer, and not the guard
        var sink = new RecordingSink();
        var watcher = rig.World.Spawn(EntityKind.Player, TestCombat.MapId, new GridCell(3, 1), Directions.S, e =>
        {
            e.Stats = TestCombat.PlayerSheet();
            e.View = sink;
        });
        var pest = rig.AddMonster(Pest, new GridCell(6, 6));
        rig.Ticks(3);

        rig.Get(pest).Cell = new GridCell(2, 2);
        rig.Ticks(2);

        rig.Of<MonsterSlain>().ShouldHaveSingleItem().Guard.ShouldBe(near);
        var hit = sink.Deltas.SelectMany(d => d.Hits ?? []).ShouldHaveSingleItem();
        (hit.Attacker, hit.Target, hit.Amount, hit.Result).ShouldBe((near, pest, 500, HitResults.Hit));
        rig.Of<DamageDealt>().ShouldBeEmpty("it is shown as a hit; no damage was dealt on the bus, so no trigger, threat or EXP share sees one");
        rig.Get(watcher).Dead.ShouldBeFalse();

        var alone = Slaying(guard: null, aoi: true);
        var quiet = new RecordingSink();
        alone.World.Spawn(EntityKind.Npc, TestCombat.MapId, new GridCell(1, 3), Directions.S, e => e.DefinitionId = GuardNpc);
        alone.World.Spawn(EntityKind.Player, TestCombat.MapId, new GridCell(3, 1), Directions.S, e =>
        {
            e.Stats = TestCombat.PlayerSheet();
            e.View = quiet;
        });
        var lone = alone.AddMonster(Pest, new GridCell(2, 2));
        alone.Ticks(4);
        alone.Get(lone).Dead.ShouldBeTrue("the rule needs no guard");
        alone.Of<MonsterSlain>().ShouldHaveSingleItem().Guard.ShouldBeNull("the map names none");
        quiet.Deltas.SelectMany(d => d.Hits ?? []).ShouldBeEmpty();
    }

    // ---- the client ---------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_client_keeps_a_nodes_wait_from_the_dialogue_message_and_forgets_it_with_the_next_node()
    {
        var view = new Game.Client.Core.Dialogue.DialogueView();
        view.Apply(new DialogueMessage(12, "npc.gate", null, "Sign here.", [new DialogueChoiceRecord(0, "done")], false, 5000));
        (view.Open, view.WaitMs).ShouldBe((true, 5000));
        var version = view.Version;

        view.Apply(new DialogueMessage(12, "npc.gate", null, "Pass.", [], false));
        (view.WaitMs, view.Version > version).ShouldBe((0, true), "a node without wait_ms has no wait");
        view.Apply(new DialogueMessage(12, "npc.gate", null, "Odd.", [], false, -3));
        view.WaitMs.ShouldBe(0, "a wait is never negative");
        view.Apply(new DialogueMessage(12, "npc.gate", null, "Sign here.", [], true, 300));
        view.Reset();
        (view.Open, view.WaitMs).ShouldBe((false, 0));
        Game.Client.Core.UiText.DialogueRefused(DialogueReasons.TooSoon).ShouldNotBeEmpty("a press the server refused as too soon says so");
        Game.Client.Core.UiText.DialogueWait(4).ShouldContain("4");
    }
}
