using Game.Content.Registry;
using Game.Server.Events;
using Game.Server.World;
using Game.Server.World.Autopilot;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Effects;
using Game.Server.World.Quests;
using Game.Shared.Definitions;
using Game.Shared.Progression;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Autopilot;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.Content;

/// <summary>
/// The places of the office floor (T-1032) that the tests of the real content walk to, and the two lift rides. The cells are the ones the map's authoring scene
/// marks (<c>themes/default/maps/office_floor.authoring.tscn</c>, and the one new warp of <c>starter_meadow.authoring.tscn</c>).
/// </summary>
internal static class OfficeFloor
{
    public const string Map = "map.office_floor";
    public const string Plaza = QuestRig.Meadow;

    /// <summary>The plaza's lift: a warp on its west edge, seven cells west of the safe zone, where no monster spawns and no other test walks.</summary>
    public static readonly GridCell PlazaLift = new(1, 10);

    /// <summary>Where the lift lets a character out on the plaza.</summary>
    public static readonly GridCell PlazaArrival = new(3, 10);

    /// <summary>The floor's lift: two warp cells side by side on its south edge.</summary>
    public static readonly GridCell[] Lifts = [new(23, 34), new(24, 34)];

    /// <summary>Where the lift lets a character out on the floor, and where the map sends a character back to.</summary>
    public static readonly GridCell Arrival = new(24, 31);

    /// <summary>The cell beside the reception counter that T-1032 kept free for the time clock; since T-1016 its timekeeper stands on it.</summary>
    public static readonly GridCell TimeClock = new(21, 29);

    /// <summary>T-1016: the timekeeper at the Bundy clock.</summary>
    public const string Timekeeper = "npc.timekeeper";

    public const string Receptionist = "npc.receptionist";
    public const string DeveloperLead = "npc.dev_lead";

    /// <summary>The lead who gives and takes each job's regularization quest, at its team's desk.</summary>
    public static readonly IReadOnlyDictionary<string, string> Leads = new Dictionary<string, string>
    {
        ["job.company_nurse"] = "npc.clinic_nurse",
        ["job.project_accountant"] = "npc.finance_lead",
        ["job.project_manager"] = "npc.pmo_lead",
        ["job.sales_marketing"] = "npc.sales_lead",
        ["job.quality_assurance"] = "npc.qa_lead",
        ["job.accounts_payable"] = "npc.payables_lead",
        ["job.procurement"] = "npc.procurement_lead",
        ["job.billing_collection"] = "npc.billing_lead",
        ["job.human_resources"] = "npc.hr_officer",
        ["job.business_analyst"] = "npc.analyst_lead",
        ["job.network_engineer"] = "npc.network_lead",
        // T-1076: the Software Developer's regularization ("Bug Bash") is TL Paolo's, like every other team's.
        ["job.spellbinder"] = DeveloperLead,
    };

    /// <summary>The words of the choice that takes each job's quest at its lead's desk.</summary>
    public static readonly IReadOnlyDictionary<string, string> Applications = new Dictionary<string, string>
    {
        ["job.company_nurse"] = "work at the clinic",
        ["job.project_accountant"] = "Take me in finance",
        ["job.project_manager"] = "The PMO?",
        ["job.sales_marketing"] = "Sales?",
        ["job.quality_assurance"] = "QA?",
        ["job.accounts_payable"] = "Payables?",
        ["job.procurement"] = "Procurement?",
        ["job.billing_collection"] = "Billing?",
        ["job.human_resources"] = "HR?",
        ["job.business_analyst"] = "The analysts?",
        ["job.network_engineer"] = "Network team?",
        ["job.spellbinder"] = "Dev team?",
    };

    /// <summary>A walk up to a desk from the lift may cross the whole floor: the ticks a test allows for it (a test below holds it above the longest walk).</summary>
    public const int WalkTicks = 400;

    /// <summary>From anywhere near the plaza's safe zone: the walk to the lift and the ride up.</summary>
    public static void GoUp(QuestRig rig, EntityId player)
    {
        rig.TakeWarp(player, PlazaLift, Map);
        rig.Get(player).Cell.ShouldBe(Arrival);
    }

    /// <summary>From anywhere on the floor: the walk to the lift and the ride down.</summary>
    public static void GoDown(QuestRig rig, EntityId player)
    {
        rig.TakeWarp(player, Lifts[1], Plaza);
        rig.Get(player).Cell.ShouldBe(PlazaArrival);
    }

    /// <summary>
    /// What every regularization quest starts with since T-1032: the ride up, the lead's desk where a character below base level 5 is only told what it takes,
    /// then the application at base level 5, which starts the quest.
    /// </summary>
    public static void Apply(QuestRig rig, EntityId player, string jobId, string quest)
    {
        var state = rig.Progress(player);
        GoUp(rig, player);
        var greet = rig.Talk(player, Leads[jobId], WalkTicks);
        greet.Choices.Select(c => c.Text).ShouldBe(["What does it take to join?", "Maybe later."]);
        rig.Choose(player, "What does it take");
        rig.Of<DialogueShown>().Last(e => e.Player == player).Text.ShouldContain("base level five");
        rig.Close(player);
        state.ActiveQuests.ShouldNotContainKey(quest);

        rig.Owe(player, 1400, 0);
        rig.TickUntil(() => state.BaseLevel >= 5, 10, "base level 5");
        rig.Talk(player, Leads[jobId]);
        rig.Choose(player, Applications[jobId]);
        rig.Close(player);
        rig.TickUntil(() => state.ActiveQuests.ContainsKey(quest), 10, "the quest");
    }

    /// <summary>What every regularization quest ends with: back up the lift, refused the job until the lead has been seen, then the talk that turns the quest in.</summary>
    public static void TurnIn(QuestRig rig, EntityId player, string jobId, string quest)
    {
        var state = rig.Progress(player);
        GoUp(rig, player);
        rig.Send(new ChangeJob(player, jobId));
        rig.Ticks(2);
        rig.Of<JobChangeRefused>().Last().Reason.ShouldBe(SkillReasons.QuestNotCompleted);

        rig.Talk(player, Leads[jobId], WalkTicks);
        rig.TickUntil(() => rig.Of<QuestCompleted>().Any(c => c.QuestId == quest), 10, "the completion");
        rig.Ticks(3);
        state.UnlockedJobs.ShouldContain(jobId);
        // The lead's dialogue now says what to do with the signed papers, and nothing about applying.
        rig.Close(player);
        rig.Talk(player, Leads[jobId]).Choices.Select(c => c.Text).ShouldBe(["What happens now?", "Maybe later."]);
        rig.Close(player);
    }
}

/// <summary>
/// T-1032: the office floor (<c>map.office_floor</c>, "Sinag Tower, 12F") as the real content has it: a safe hub with no monsters, joined to the plaza by a lift
/// both ways, with a desk NPC per team that can be walked to, a free cell for the time clock, aisles wide enough for a crowd, and the autopilot able to ride the
/// lift to a desk. The floor plan is the map's export (<c>content/maps/office_floor.grid.json</c>); nothing here redraws it.
/// </summary>
public class OfficeFloorMapTests
{
    private static ContentDatabase Db => TestGrids.SampleContent;

    private static MapGrid Floor => Db.GetGrid(OfficeFloor.Map);

    private static PathLimits Limits => new(Db.Balance.Movement.MaxPathLength, Db.Balance.Movement.MaxNodesExpanded);

    private static int Steps(MapGrid grid, GridCell from, GridCell to)
    {
        var path = new List<GridCell>();
        new Pathfinder().FindPath(grid, from, to, Limits, path).ShouldBe(PathStatus.Found, $"{from} to {to} on {grid.MapId}, within the server's own path limits");
        return path.Count;
    }

    [Fact]
    public void The_floor_is_one_safe_zone_with_no_monsters_and_sends_a_character_back_to_the_lift_lobby()
    {
        var map = Db.Maps.Get(OfficeFloor.Map);
        map.Name.ShouldBe("Sinag Tower, 12F");
        (Floor.Width, Floor.Height).ShouldBe((48, 36));
        Floor.Spawns.ShouldBeEmpty();
        Floor.Zones.Where(z => z.Kind != ZoneKinds.Checkpoint).ShouldAllBe(z => z.Kind == ZoneKinds.Safe);   // T-1017: and the turnstile's checkpoint lane (GuardContentTests)
        for (var y = 0; y < Floor.Height; y++)
        for (var x = 0; x < Floor.Width; x++)
            if (Floor.IsWalkable(x, y)) Floor.Zones.ShouldContain(z => z.Area.Contains(x, y), $"({x}, {y}) is safe");
        new GridCell(map.Respawn!.X, map.Respawn.Y).ShouldBe(OfficeFloor.Arrival);
        (Floor.Width * Floor.Height).ShouldBeLessThanOrEqualTo(Db.Balance.Movement.MaxNodesExpanded, "no path search on the floor is cut off (balance.yaml movement)");
    }

    [Fact]
    public void The_lift_joins_the_plaza_and_the_floor_both_ways_and_lets_out_on_walkable_cells_that_are_no_warp()
    {
        var plaza = Db.GetGrid(OfficeFloor.Plaza);
        var up = plaza.Warps.Single(w => w.TargetMapId == OfficeFloor.Map);
        up.Cell.ShouldBe(OfficeFloor.PlazaLift);
        up.TargetCell.ShouldBe(OfficeFloor.Arrival);
        // T-1020: the floor has a third warp, the back door of meeting room A into the After-Hours Floor (DungeonContentTests); the lift is the other two.
        var lifts = Floor.Warps.Where(w => w.TargetMapId == OfficeFloor.Plaza).ToList();
        lifts.Select(w => w.Cell).ShouldBe(OfficeFloor.Lifts, ignoreOrder: true);
        lifts.ShouldAllBe(w => w.TargetCell.Equals(OfficeFloor.PlazaArrival));
        Floor.Warps.Count.ShouldBe(5);   // T-1021: and the pantry's service door into Coffee Break, the duo trial (QueueContentTests); T-1065: the fire door to the rooftop (RooftopMapTests)

        foreach (var (grid, arrival) in new[] { (Floor, OfficeFloor.Arrival), (plaza, OfficeFloor.PlazaArrival) })
        {
            grid.IsWalkable(arrival.X, arrival.Y).ShouldBeTrue();
            grid.Warps.ShouldNotContain(w => w.Cell.Equals(arrival), "an arrival on a warp would send the character straight back");
        }
        foreach (var lift in OfficeFloor.Lifts) Steps(Floor, OfficeFloor.Arrival, lift).ShouldBeLessThanOrEqualTo(4);

        // The plaza's lift is outside every spawn area and reached from the start cell without stepping on the other warp.
        plaza.Spawns.ShouldNotContain(s => s.Area.Contains(up.Cell.X, up.Cell.Y) || s.Area.Contains(OfficeFloor.PlazaArrival.X, OfficeFloor.PlazaArrival.Y));
        var start = new GridCell(Db.Balance.NewCharacter.StartX, Db.Balance.NewCharacter.StartY);
        var walk = new List<GridCell>();
        new Pathfinder().FindPath(plaza, start, up.Cell, Limits, walk).ShouldBe(PathStatus.Found);
        walk.Take(walk.Count - 1).ShouldNotContain(c => plaza.Warps.Any(w => w.Cell.Equals(c)));
        walk.Count.ShouldBeLessThanOrEqualTo(15, "the lift is a short walk from where a new character stands");
    }

    [Fact]
    public void Every_team_has_a_desk_npc_that_faces_the_camera_and_can_be_walked_to_from_the_lift()
    {
        var expected = OfficeFloor.Leads.Values.Append(OfficeFloor.Receptionist).Append(OfficeFloor.Timekeeper).Append("npc.gatekeeper").ToList();   // T-1016: and the timekeeper; T-1017: and the turnstile guard; T-1076: TL Paolo is one of the leads
        Floor.Npcs.Select(n => n.NpcId).ShouldBe(expected, ignoreOrder: true);
        var talkRange = Db.Balance.Dialogue.TalkRange;
        var longest = 0;
        foreach (var placed in Floor.Npcs)
        {
            var npc = Db.Npcs.Get(placed.NpcId);   // a marker names an NPC that exists
            Db.Dialogue.Get(npc.DialogueId!).Nodes.Values.ShouldContain(n => n.SpeakerNpcId == npc.Id, npc.Id);
            placed.Facing.ShouldBe(Directions.S, npc.Id + ": the fixed camera looks north, so a face turned south is seen");
            longest = Math.Max(longest, Steps(Floor, OfficeFloor.Arrival, placed.Cell));

            // A visitor has room: at least three free cells in talking range that are no other NPC's cell.
            var room = 0;
            for (var dy = -talkRange; dy <= talkRange; dy++)
            for (var dx = -talkRange; dx <= talkRange; dx++)
            {
                var cell = new GridCell(placed.Cell.X + dx, placed.Cell.Y + dy);
                if (Floor.IsWalkable(cell.X, cell.Y) && !Floor.Npcs.Any(n => n.Cell.Equals(cell))) room++;
            }
            room.ShouldBeGreaterThanOrEqualTo(3, npc.Id);
        }
        // Brief: the floor is crossed in under 20 seconds at a new character's walking speed (3.5 cells a second; a diagonal step costs 1.41).
        (longest * 1.41 / 3.5).ShouldBeLessThan(20);
        (longest * 1.41 / 3.5 * 10).ShouldBeLessThan(OfficeFloor.WalkTicks, "the tests' walking allowance, in ticks, covers the longest walk");

        // No two NPCs share a cell or stand on a lift, and none of the plaza's people moved.
        Floor.Npcs.Select(n => n.Cell).Distinct().Count().ShouldBe(Floor.Npcs.Count);
        Floor.Npcs.ShouldNotContain(n => OfficeFloor.Lifts.Contains(n.Cell) || n.Cell.Equals(OfficeFloor.Arrival));
        Db.GetGrid(OfficeFloor.Plaza).Npcs.Select(n => n.NpcId).ShouldBe(["npc.guide", "npc.trainer", "npc.smith", "npc.merchant", "npc.patrol_guard", "npc.night_watchman"], ignoreOrder: true);   // T-1017: and two guards
    }

    [Fact]
    public void Every_regularization_quest_is_given_and_taken_by_its_team_s_lead_on_the_floor()
    {
        var unlocking = Db.Quests.All.Where(q => q.Rewards.OfType<UnlockJobReward>().Any()).ToList();
        unlocking.Select(q => q.Rewards.OfType<UnlockJobReward>().Single().JobId).ShouldBe(OfficeFloor.Leads.Keys.Append("job.warden"), ignoreOrder: true);
        foreach (var quest in unlocking)
        {
            var job = quest.Rewards.OfType<UnlockJobReward>().Single().JobId;
            if (job == "job.warden")
            {
                quest.GiverNpcId.ShouldBe("npc.trainer", "Customer Service stays with TL Carmela on the plaza");
                continue;
            }
            var lead = OfficeFloor.Leads[job];
            quest.GiverNpcId.ShouldBe(lead, quest.Id);
            quest.Steps[^1].Objectives.OfType<TalkObjective>().Single().NpcId.ShouldBe(lead, quest.Id + ": the last step is turned in at the same desk");
            quest.Steps.Select(s => s.Description!).ShouldNotContain(d => d.Contains("Carmela", StringComparison.Ordinal), quest.Id);
            quest.Steps[^1].Description!.ShouldContain(Db.Npcs.Get(lead).Name, customMessage: quest.Id + ": the step names who to see");
            // T-1071: Kuya Rodel (procurement) also gives the gear requisitions, which unlock no job: only the job quests are counted here.
            Db.Dialogue.Get(Db.Npcs.Get(lead).DialogueId!).Nodes.Values.SelectMany(n => n.Choices).SelectMany(c => c.Actions).OfType<StartQuestAction>()
                .Select(a => a.QuestId).Where(id => Db.Quests.Get(id).Rewards.OfType<UnlockJobReward>().Any())
                .ShouldBe([quest.Id], quest.Id + ": its lead's dialogue starts it, and it is the only job quest there");
        }
        Db.Dialogue.Get("dialogue.trainer_intro").Nodes.Values.SelectMany(n => n.Choices).SelectMany(c => c.Actions).OfType<StartQuestAction>()
            .Select(a => a.QuestId).ShouldBe(["quest.warden_trial", "quest.warden_oath"], ignoreOrder: true);
    }

    [Fact]
    public void The_cell_kept_for_the_time_clock_is_walkable_holds_the_timekeeper_and_is_beside_the_reception()
    {
        var cell = OfficeFloor.TimeClock;
        Floor.IsWalkable(cell.X, cell.Y).ShouldBeTrue();
        // T-1016: the cell T-1032 kept free is taken by the one it was kept for, and by nobody else.
        Floor.Npcs.Where(n => n.Cell.Equals(cell)).Select(n => n.NpcId).ShouldBe([OfficeFloor.Timekeeper]);
        Floor.Warps.ShouldNotContain(w => w.Cell.Equals(cell));
        Steps(Floor, OfficeFloor.Arrival, cell).ShouldBeLessThanOrEqualTo(4);
        var reception = Floor.Npcs.Single(n => n.NpcId == OfficeFloor.Receptionist).Cell;
        GridDistance.Chebyshev(cell, reception).ShouldBeLessThanOrEqualTo(2);
    }

    /// <summary>A main aisle is a rectangle of walkable cells, at least three wide across its run: the two east-west aisles from wall to wall, and the spine from the PMO to the lift.</summary>
    [Theory]
    [InlineData("the north aisle", 1, 8, 46, 3)]
    [InlineData("the south aisle", 1, 17, 46, 3)]
    [InlineData("the spine", 22, 4, 4, 31)]
    public void The_main_aisles_are_at_least_three_cells_wide_from_end_to_end(string aisle, int x, int y, int w, int h)
    {
        Math.Min(w, h).ShouldBeGreaterThanOrEqualTo(3);
        for (var cy = y; cy < y + h; cy++)
        for (var cx = x; cx < x + w; cx++)
        {
            Floor.IsWalkable(cx, cy).ShouldBeTrue($"{aisle}: ({cx}, {cy})");
            Floor.Npcs.ShouldNotContain(n => n.Cell.X == cx && n.Cell.Y == cy, $"{aisle}: nobody stands in it");
        }
    }

    [Fact]
    public void The_display_strings_of_the_floor_stay_within_the_layout_s_limits()
    {
        // ADR-005 point 6: a name of at most 24 characters with no word over 15 letters, a dialogue line of at most 158, a choice of at most 39.
        Db.Maps.Get(OfficeFloor.Map).Name.Length.ShouldBeLessThanOrEqualTo(24);
        foreach (var placed in Floor.Npcs)
        {
            var npc = Db.Npcs.Get(placed.NpcId);
            foreach (var name in new[] { npc.Name, npc.Title! })
            {
                name.Length.ShouldBeLessThanOrEqualTo(24, name);
                name.Split(' ').ShouldAllBe(word => word.Length <= 15, name);
            }
            foreach (var node in Db.Dialogue.Get(npc.DialogueId!).Nodes.Values)
            {
                node.Text.Length.ShouldBeLessThanOrEqualTo(158, node.Text);
                node.Choices.ShouldAllBe(c => c.Text.Length <= 39);
            }
        }
        Db.Dialogue.Get("dialogue.trainer_intro").Nodes.Values.ShouldAllBe(n => n.Text.Length <= 158);
        foreach (var quest in Db.Quests.All) quest.Steps.ShouldAllBe(s => s.Description!.Length <= 65, quest.Id);
    }

    [Fact]
    public void The_floor_s_look_is_three_meshes_and_its_scenes_follow_the_map_rules()
    {
        // ARCHITECTURE §9: a mesh node is a draw call, and a hub has a crowd on it. The ground, everything built on it as one mesh, and the lift's mat.
        var maps = Path.Combine(RepoRoot(), "themes", "default", "maps");
        var look = File.ReadAllText(Path.Combine(maps, "office_floor.tscn"));
        System.Text.RegularExpressions.Regex.Matches(look, "type=\"MeshInstance3D\"").Count.ShouldBe(3);
        look.ShouldContain("vertex_color_use_as_albedo = true", customMessage: "the one mesh carries its colours, so it needs one material");
        look.ShouldNotContain("Marker3D", customMessage: "the look scene ships in the app: markers belong to the authoring scene (hard rule 11)");
        look.ShouldNotContain("ext_resource", customMessage: "no file beside the scene: no texture, no binary art");

        var authoring = File.ReadAllText(Path.Combine(maps, "office_floor.authoring.tscn"));
        System.Text.RegularExpressions.Regex.Matches(authoring, "map_marker = \"npc\"").Count.ShouldBe(Floor.Npcs.Count);
        var presets = File.ReadAllText(Path.Combine(RepoRoot(), "client", "export_presets.cfg"));
        foreach (System.Text.RegularExpressions.Match filter in System.Text.RegularExpressions.Regex.Matches(presets, "^exclude_filter=\"(.*)\"$", System.Text.RegularExpressions.RegexOptions.Multiline))
            filter.Groups[1].Value.Split(',').ShouldContain("themes/*/maps/*.authoring.tscn", "every export preset leaves the authoring scene out of the app");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Game.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Game.sln not found above " + AppContext.BaseDirectory);
    }

    // ---- on the server ----

    [Fact]
    public void A_new_character_rides_the_lift_up_is_safe_there_and_rides_it_down_again()
    {
        var rig = new QuestRig();
        var player = rig.Join();
        OfficeFloor.GoUp(rig, player);
        rig.Get(player).MapId.ShouldBe(OfficeFloor.Map);
        rig.World.GetInstance(OfficeFloor.Map).Entities.Count(e => e.Kind == EntityKind.Monster).ShouldBe(0);
        rig.World.GetInstance(OfficeFloor.Map).Entities.Count(e => e.Kind == EntityKind.Npc).ShouldBe(15);   // T-1016: the thirteen of T-1032 and the timekeeper; T-1017: the turnstile guard

        OfficeFloor.GoDown(rig, player);
        rig.Get(player).MapId.ShouldBe(OfficeFloor.Plaza);
        rig.Of<EntityEnteredMap>().Count(e => e.Entity == player && e.Reason == MapChangeReason.Warp).ShouldBe(2);
        rig.Log.Lines.ShouldNotContain(l => l.StartsWith("ERROR", StringComparison.Ordinal));
    }

    [Fact]
    public void The_receptionist_says_where_each_team_sits_in_three_lines()
    {
        var rig = new QuestRig();
        var player = rig.Join();
        OfficeFloor.GoUp(rig, player);
        var greet = rig.Talk(player, OfficeFloor.Receptionist, OfficeFloor.WalkTicks);
        greet.Speaker.ShouldBe(OfficeFloor.Receptionist);
        rig.Choose(player, "Where does each team sit");

        var said = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            var node = rig.Of<DialogueShown>().Last(e => e.Player == player);
            said.Add(node.Text);
            node.More.ShouldBe(i < 2, "the directory is read on with one button, and ends after the third line");
            if (!node.More) break;
            var shown = rig.Of<DialogueShown>().Count;
            rig.Send(new DialogueChoose(player, 0));
            rig.TickUntil(() => rig.Of<DialogueShown>().Count > shown, 10, "the next line");
        }
        var directory = string.Join(" ", said);
        foreach (var team in new[] { "clinic", "HR", "PMO", "network", "Sales", "QA", "developers", "analysts", "finance", "procurement", "pantry" }) directory.ShouldContain(team);
    }

    [Fact]
    public void TL_Carmela_keeps_customer_service_and_points_to_the_lift_for_every_other_team()
    {
        var rig = new QuestRig();
        var player = rig.Join();
        var greet = rig.Talk(player, "npc.trainer");
        greet.Choices.Select(c => c.Text).ShouldBe(["What does it take to join the team?", "Are other teams hiring?", "Maybe later."]);
        greet.Choices.Single(c => c.Text.Contains("other teams", StringComparison.Ordinal)).Index.ShouldBe(4, "the choice kept its place in the node");
        rig.Choose(player, "other teams");
        var pointer = rig.Of<DialogueShown>().Last(e => e.Player == player);
        pointer.Choices.ShouldBeEmpty();
        pointer.More.ShouldBeFalse("one line, then the dialogue ends: no menu below it any more");
        pointer.Text.ShouldContain("lift");
        pointer.Text.ShouldContain(Db.Maps.Get(OfficeFloor.Map).Name);
        Db.Dialogue.Get("dialogue.trainer_intro").Nodes.Values.Count(n => n.Choices.Count > 0).ShouldBe(1, "her dialogue is one menu deep");
    }

    [Fact]
    public void The_developers_lead_gives_the_bug_bash_like_every_other_lead_and_a_developer_is_greeted_as_a_colleague()
    {
        // T-1076 (D-1067 §5): until then TL Paolo only said "base level five and job level five" and gave no quest.
        var job = Db.Jobs.Get("job.spellbinder");
        (job.Requirements!.MinBaseLevel, job.Requirements.MinJobLevel, job.Requirements.RequiresUnlock).ShouldBe((10, 8, true));
        job.Requirements.QuestIds.ShouldBe(["quest.dev_regularization"]);
        Db.Dialogue.Get("dialogue.dev_lead_intro").Nodes.Values.ShouldNotContain(n => n.Text.Contains("job level five", StringComparison.Ordinal), "nothing tells of the old rule");

        var rig = new QuestRig();
        var player = rig.Join();
        OfficeFloor.GoUp(rig, player);
        rig.Talk(player, OfficeFloor.DeveloperLead, OfficeFloor.WalkTicks).Choices.Select(c => c.Text).ShouldBe(["What does it take to join?", "Maybe later."]);
        rig.Close(player);

        // A character who is already a Software Developer (an older save: base 5 at least, the old rule) is greeted as one and offered nothing to apply for.
        var developer = rig.Join();
        rig.Progress(developer).JobId = "job.spellbinder";
        rig.Progress(developer).BaseLevel = 5;
        OfficeFloor.GoUp(rig, developer);
        rig.Talk(developer, OfficeFloor.DeveloperLead, OfficeFloor.WalkTicks).Choices.Select(c => c.Text).ShouldBe(["How is the sprint, TL?", "Maybe later."]);
        rig.Progress(developer).ActiveQuests.ShouldBeEmpty();
    }

    [Fact]
    public void The_autopilot_takes_the_lift_from_the_plaza_to_a_desk_and_turns_the_regularization_quest_in()
    {
        const string quest = "quest.payables_regularization";   // level, a talk on the plaza, then the report at the desk upstairs
        var rig = new AutopilotRig(Db);
        var player = rig.Join();
        rig.Get(player).MapId.ShouldBe(OfficeFloor.Plaza);
        rig.Progress(player).OwedRewards.Add(new OwedQuestRewards("test.setup", 100_000, 100_000, 0, 0, [], []));
        rig.World.GetInstance(OfficeFloor.Plaza).Events.Publish(new QuestRewardsRequested(player, "test.setup"));
        rig.TickUntil(() => rig.Progress(player).BaseLevel >= 10, 10, "base level 10");
        rig.Accept(player, quest);

        rig.Start(player, quest);
        rig.RunsTo(player, AutopilotStops.Finished, 3000);
        rig.Completed(player, quest).ShouldBeTrue();
        rig.Progress(player).UnlockedJobs.ShouldContain("job.accounts_payable");
        rig.Get(player).MapId.ShouldBe(OfficeFloor.Map, "it ends where the quest is turned in");
        var lead = Floor.Npcs.Single(n => n.NpcId == OfficeFloor.Leads["job.accounts_payable"]).Cell;
        GridDistance.Chebyshev(rig.Get(player).Cell, lead).ShouldBeLessThanOrEqualTo(Db.Balance.Dialogue.TalkRange);
        rig.Of<EntityEnteredMap>().Count(e => e.Entity == player && e.Reason == MapChangeReason.Warp).ShouldBe(1, "one ride up, and no warp taken by mistake");
        rig.Log.Lines.ShouldNotContain(l => l.StartsWith("ERROR", StringComparison.Ordinal));
    }
}
