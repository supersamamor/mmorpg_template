using System.Diagnostics;
using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Godot;

namespace Game.Client.Scene;

// T-1032: a hub map behind a warp (run-e2e.ps1 -Run office). Which map that is, who stands there and where come from the bundle; which of them to visit is an
// argument of the run, so no map or NPC id is in this code.
public sealed partial class AutoRun
{
    /// <summary>
    /// A new character walks to the nearest warp of the map it starts on and arrives on a map that is safe all over, with nothing to fight in view. It then
    /// walks to each NPC the run names (their places are the bundle's), taps it, sees its dialogue open with its name, and closes it; a picture and the
    /// frame's draw calls and triangles are taken at the arrival and at each visit. Last it takes the nearest warp again and is back on the first map.
    /// </summary>
    /// <remarks>
    /// T-1016: with <paramref name="choice"/>, a dialogue choice whose text contains it is picked where it is offered (the run's argument, so no dialogue text is in
    /// this code; T-1017: several, separated by ';', are picked in turn, waiting where a node makes the player wait); and when the server has sent a daily track, the run ends on the quest log's checklist page: it must fit the screen, and a milestone the
    /// server's points have reached is claimed with its button and comes back claimed.
    /// </remarks>
    private async Task OfficeRunAsync(string[] visits, string? choice = null)
    {
        await LoginAsync();
        var home = CurrentMap();
        Print($"office: before the warp, on {home.Id} \"{home.Name}\", {_main.Map!.Triangles} map triangles; {await RenderCostAsync()}");
        await WarpAsync();
        var hub = CurrentMap();
        Check(hub.Id != home.Id, "the warp led to another map");
        var arrival = Own().Cell;
        Check(IsSafe(hub, arrival) && hub.Warps.All(w => w.X != arrival.X || w.Y != arrival.Y), "the arrival cell is safe and is no warp");
        var unsafeCells = 0;
        for (var y = 0; y < hub.Height; y++)
            for (var x = 0; x < hub.Width; x++)
                if (hub.IsWalkable(x, y) && !IsSafe(hub, new GridCell(x, y))) unsafeCells++;
        Check(unsafeCells == 0, $"every walkable cell of {hub.Name} is in a safe zone ({unsafeCells} are not)");
        await SecondsAsync(1);
        Check(World.Entities.All(e => e.Kind != EntityKinds.Monster), "nothing to fight is in view");
        Print($"office: on {hub.Id} \"{hub.Name}\" {hub.Width}x{hub.Height} at {arrival}; {hub.Npcs.Count} NPC places, {hub.Warps.Count} warps, {_main.Map!.Triangles} map triangles; {await RenderCostAsync()}");
        await ShotAsync("-office-arrival");

        var dialogue = Session.Dialogue;
        var panel = _main.Hud!.Dialogue!;
        foreach (var id in visits)
        {
            var place = hub.Npcs.FirstOrDefault(n => n.NpcId == id);
            Check(place is not null, $"the bundle places {id} on {hub.Id}");
            var stand = StandingCellBefore(hub, place!.Cell);
            var clock = Stopwatch.StartNew();
            while (Own().Cell.X != stand.X || Own().Cell.Y != stand.Y || Own().IsWalking)
            {
                Check(clock.Elapsed.TotalSeconds < 60, $"walked to {stand}, in front of {id}, within a minute (at {Own().Cell})");
                if (!Own().IsWalking)
                {
                    Session.TapGround(stand, Clocks.View());   // may be off screen: the intent a tap on the minimap's far side would make
                    await SecondsAsync(0.5);
                }
                await FrameAsync();
            }
            var seconds = clock.Elapsed.TotalSeconds;
            await UntilAsync(() => World.Entities.Any(e => e.Kind == EntityKinds.Npc && e.DisplayKey == id), 10, $"{id} in view");
            var npc = World.Entities.First(e => e.Kind == EntityKinds.Npc && e.DisplayKey == id);
            Check(npc.Cell.X == place.Cell.X && npc.Cell.Y == place.Cell.Y, $"{id} stands where the bundle says");
            Check(OnScreen(npc), $"{id} is on screen from the cell in front of it");
            await SecondsAsync(0.5);
            var name = _main.Bundle!.NameOf(id);
            Print($"office: {name} ({id}) at {npc.Cell}, reached in {seconds:0.0} s, standing at {stand}; {await RenderCostAsync()}");
            await ShotAsync("-office-" + id[(id.IndexOf('.') + 1)..]);

            await TapWorldAsync(new Vector3((float)npc.X, 0.8f, (float)npc.Z));
            await UntilAsync(() => dialogue.Open, 20, $"the dialogue of {id}");
            await FramesAsync(3);
            Check(panel.Open && panel.Text.StartsWith(name, StringComparison.Ordinal), $"the panel shows {name}: {panel.Text}");
            Check(dialogue.Choices.Count >= 2, "its first node offers something and a goodbye");
            Check(_main.Hud.FindProblems().Count == 0, "the dialogue fits the screen: " + string.Join(", ", _main.Hud.FindProblems().Take(3)));
            Print($"office: {panel.Text} [{string.Join(" | ", dialogue.Choices.Select(c => c.Text))}]");
            await ShotAsync("-office-" + id[(id.IndexOf('.') + 1)..] + "-talk");
            // T-1017: several choices, separated by ';', are picked one after the other, each where the node on screen offers it. A node that makes the player wait
            // (wait_ms) has its buttons off until the wait is over: the run waits with it. The server's answer is a quest change or the next node.
            var picked = 0;
            foreach (var part in (choice ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!panel.Open) break;
                await FramesAsync(2);
                var wanted = panel.ChoiceButtons.Where(b => dialogue.Choices.Any(c => c.Index == b.Index && c.Text.Contains(part, StringComparison.Ordinal))).Select(b => b.Button).FirstOrDefault();
                if (wanted is null) break;
                if (panel.Waiting)
                {
                    Check(wanted.Disabled, "a node that waits keeps its buttons off");
                    Check(_main.Hud.FindProblems().Count == 0, "the waiting node fits the screen: " + string.Join(", ", _main.Hud.FindProblems().Take(3)));
                    await ShotAsync("-office-" + id[(id.IndexOf('.') + 1)..] + "-wait");
                    var waited = Stopwatch.StartNew();
                    await UntilAsync(() => !panel.Waiting, 70, "the node's wait ending");
                    await FramesAsync(2);
                    Check(!wanted.Disabled, "and turns them on when the wait is over");
                    Print($"office: waited {waited.Elapsed.TotalSeconds:0.0} s at {name} for \"{part}\" (the server said {dialogue.WaitMs} ms)");
                }
                var quests = Session.Quests.Version;
                var node = dialogue.Version;
                Press(wanted);
                await UntilAsync(() => Session.Quests.Version != quests || dialogue.Version != node, 10, $"the server answering \"{part}\"");
                await SecondsAsync(1);
                picked++;
                Print($"office: picked \"{part}\" at {name}: {Session.Quests.Active.Count} active quest(s), {Session.Quests.Completed.Count} completed; " +
                      $"wearing [{string.Join(", ", Own().Outfit.Select(o => o.Slot + ":" + o.Outfit))}]");
            }
            if (picked > 1)
            {
                Check(_main.Hud.FindProblems().Count == 0, "the last node fits the screen: " + string.Join(", ", _main.Hud.FindProblems().Take(3)));
                await ShotAsync("-office-" + id[(id.IndexOf('.') + 1)..] + "-picked");
            }
            if (panel.Open) Press(panel.CloseButton);
            await UntilAsync(() => !dialogue.Open && !panel.Open, 10, "the dialogue closing");
        }
        if (Session.Tracks.Tracks.Count > 0) await ChecklistAsync();

        // T-1020: the floor has a second warp since the After-Hours Floor's door (the back of meeting room A), and after the last visit that door may be the
        // nearer one. The way back is the warp beside the cell the run arrived on: the lift.
        await WarpAsync(arrival);
        Check(CurrentMap().Id == home.Id, "the hub's warp leads back to the first map");
        Check(CurrentMap().IsWalkable(Own().Cell.X, Own().Cell.Y) && CurrentMap().Warps.All(w => w.X != Own().Cell.X || w.Y != Own().Cell.Y), "and lets out on a walkable cell that is no warp");
        Print($"office: back on {home.Id} at {Own().Cell} after {visits.Length} visits");
        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
    }

    /// <summary>
    /// T-1016: the quest log's checklist page for the first track the server sent. Its texts are the server's; the run checks that the page fits, that it shows the
    /// server's points, and, when the points reach a milestone, that pressing Claim comes back as claimed (the server paid it; the client only asked).
    /// </summary>
    private async Task ChecklistAsync()
    {
        var hud = _main.Hud!;
        var log = hud.Quests!;
        Press(hud.Tracker);
        await UntilAsync(() => log.Open, 5, "the quest log opening");
        Check(log.ChecklistButton.IsVisibleInTree() && log.ChecklistButton.Text == Session.Tracks.Tracks[0].Name, "the log has a button named after the server's track");
        Press(log.ChecklistButton);
        await UntilAsync(() => log.ChecklistOpen, 5, "the checklist page");
        await FramesAsync(3);
        var track = Session.Tracks.Tracks[0];
        Check(log.Text.Contains(UiText.TrackPoints(track.PointsName, track.Points, track.Max), StringComparison.Ordinal), "the page shows the server's points: " + log.Text);
        Check(log.ClaimButtons.Count == track.Milestones.Count, $"one button per milestone ({log.ClaimButtons.Count} of {track.Milestones.Count})");
        Check(hud.FindProblems().Count == 0, "the checklist fits the screen: " + string.Join(", ", hud.FindProblems().Take(3)));
        Print($"checklist: {log.Text} [{string.Join(" | ", log.ClaimButtons.Select(b => b.Points + ":" + b.Button.Text))}]; {hud.NodeCount} UI nodes; {await RenderCostAsync()}");
        await ShotAsync("-checklist");
        var ready = log.ClaimButtons.Where(b => !b.Button.Disabled).Select(b => (int?)b.Points).FirstOrDefault();
        if (ready is { } points)
        {
            var bag = Session.Inventory.Version;
            Press(log.ClaimButtons.First(b => b.Points == points).Button);
            await UntilAsync(() => Session.Tracks.Tracks[0].Milestones.Any(m => m.Points == points && m.Claimed), 10, $"the server marking {points} claimed");
            await UntilAsync(() => Session.Inventory.Version != bag, 10, "the reward arriving in the bag");
            await FramesAsync(3);
            var button = log.ClaimButtons.First(b => b.Points == points).Button;
            Check(button.Disabled && button.Text == UiText.TrackClaimed, "the button says claimed and takes no second press");
            Print($"checklist: claimed {points}; the bag changed; [{string.Join(" | ", log.ClaimButtons.Select(b => b.Points + ":" + b.Button.Text))}]");
            await ShotAsync("-checklist-claimed");
        }
        Press(log.ChecklistButton);
        await FramesAsync(2);
        Check(log.Open && !log.ChecklistOpen, "the same button turns back to the quest log");
        Press(log.CloseButton);
        await UntilAsync(() => !log.Open, 5, "the quest log closing");
    }

    private static bool IsSafe(MapData map, GridCell cell)
    {
        foreach (var zone in map.Zones)
            if (zone.Kind == ZoneKinds.Safe && cell.X >= zone.Area.X && cell.Y >= zone.Area.Y && cell.X < zone.Area.X + zone.Area.W && cell.Y < zone.Area.Y + zone.Area.H) return true;
        return false;
    }

    /// <summary>A walkable cell to talk from, south of the NPC when there is one (the camera looks north, so the NPC and what is behind it are in the picture).</summary>
    private static GridCell StandingCellBefore(MapData map, GridCell npc)
    {
        foreach (var (dx, dy) in new[] { (0, 2), (0, 1), (1, 1), (-1, 1), (1, 2), (-1, 2), (1, 0), (-1, 0), (0, -1) })
            if (map.IsWalkable(npc.X + dx, npc.Y + dy) && map.Npcs.All(n => n.Cell.X != npc.X + dx || n.Cell.Y != npc.Y + dy)) return new GridCell(npc.X + dx, npc.Y + dy);
        throw new InvalidOperationException($"no free cell beside {npc} on {map.Id}");
    }

    /// <summary>The frame's draw calls and triangles, averaged and at their highest over a second (zeros without a renderer).</summary>
    private async Task<string> RenderCostAsync()
    {
        OS.LowProcessorUsageMode = false;
        double sumDraws = 0, maxDraws = 0, maxTriangles = 0;
        var frames = 0;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < 1)
        {
            await FrameAsync();
            var draws = Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            sumDraws += draws;
            maxDraws = Math.Max(maxDraws, draws);
            maxTriangles = Math.Max(maxTriangles, Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame));
            frames++;
        }
        OS.LowProcessorUsageMode = true;
        return $"draw calls avg {sumDraws / Math.Max(1, frames):0.0} peak {maxDraws:0}, triangles peak {maxTriangles:0}, {CountOnScreen()} entities on screen";
    }
}
