using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Godot;

namespace Game.Client.Scene;

// T-1026: a guild war end to end (run-e2e.ps1 -Run war), four client processes on one server, each a development login, on a content copy with a short war
// (two a side) whose schedule begins seconds after the server starts. Two guilds given to the server for the run (--war-dev-guilds): this client leads the
// first and has one mate; the foe leads the second and has one mate. Both leaders sign up; the guilds are paired; all four join; this client and the foe
// meet on the middle capture point, where nobody holds it while both stand there; this client fights the foe down; the point is its team's; the mate holds
// another; the score reaches the war's and the match ends; everybody is paid once and put at the exit. No war, map, guild or number is in this code: the
// clients only read what the server says and what the display bundle holds of the map.
public sealed partial class AutoRun
{
    private Game.Client.Core.War.WarBook WarBook => Session.War;

    private WarRecord? OwnWar => WarBook.Wars.Count > 0 ? WarBook.Wars[0] : null;

    /// <summary>
    /// Waits until <paramref name="done"/> holds. The open panel asks the server by itself every few seconds and the server tells a guild's members what
    /// changes; only with the panel closed does this ask, as seldom as the panel would (the server limits how often an account may).
    /// </summary>
    private async Task WarsUntilAsync(Func<bool> done, double seconds, string what)
    {
        var asked = Clocks.Wall();
        await UntilAsync(() =>
        {
            if (done()) return true;
            if (!_main.Hud!.War!.Open && Clocks.Wall() - asked >= 4)
            {
                asked = Clocks.Wall();
                Session.LookAtWars();
            }
            return false;
        }, seconds, what);
    }

    private static GridCell Middle(GridRect area) => new(area.X + area.W / 2, area.Y + area.H / 2);

    private async Task WalkToAsync(GridCell cell, double seconds, string what)
    {
        await UntilAsync(() =>
        {
            if (Own().Cell.Equals(cell)) return true;
            if (!Own().IsWalking) Session.TapGround(cell, Clocks.View());   // may be off screen: the intent a far tap would make
            return false;
        }, seconds, what);
    }

    /// <summary>Joins the guild's match through the panel's own button and waits until the character stands in it.</summary>
    private async Task<(MapData Map, int Team)> EnterWarAsync(string role)
    {
        var hud = _main.Hud!;
        var panel = hud.War!;
        if (!panel.Open)
        {
            hud.Guild!.SetOpen(true);
            await FramesAsync(3);
            Press(hud.Guild.WarButton);
            await FramesAsync(3);
        }
        Check(panel.Open && !hud.Guild!.Open, "Guild war in the guild panel opens the war panel");
        await WarsUntilAsync(() => OwnWar is { Phase: WarPhases.Match, Match: not null }, 120, $"the {role}'s guild being paired");
        var war = OwnWar!;
        await UntilAsync(() => panel.ActionTextOf(war.Id) == UiText.WarJoin, 10, "Join on the war's row: " + panel.Text);
        Print($"war: {role}: paired against {war.Match!.Opponent}; the panel: {panel.Text}");
        var before = World.MapId;
        Press(panel.ActionOf(war.Id)!);
        await UntilAsync(() => WarBook.InMatch && World.MapId != before && World.Own is not null, 20, $"the {role} standing in the match (the flash line says \"{Session.Ui.Flash}\")");
        var map = CurrentMap();
        var team = WarBook.Team;
        var home = map.Zones.First(z => z.Kind == ZoneKinds.TeamBase && z.Team == team);
        Check(Inside(home.Area, Own().Cell), $"the {role} arrived at its own team's base ({Own().Cell}, team {team})");
        Press(panel.CloseButton);
        await FramesAsync(3);
        Check(panel.StripShown && panel.StripText.Contains(UiText.WarTeam(WarTeams.First)) && panel.StripText.Contains(UiText.WarTeam(WarTeams.Second)),
            "the score line names both teams with their shapes: " + panel.StripText);
        Print($"war: {role}: inside {World.MapId} as {UiText.WarTeam(team)} at {Own().Cell}; \"{panel.StripText}\"");
        return (map, team);
    }

    /// <summary>The end of the match as this client sees it: the result with its outcome, the pay in the bag once, then the exit.</summary>
    private async Task WarEndAsync(string role, string outcome, long currencyBefore)
    {
        var panel = _main.Hud!.War!;
        var inside = World.MapId;
        await UntilAsync(() => WarBook.Result is not null, 240, $"the {role}'s result");
        var result = WarBook.Result!;
        Check(result.Outcome == outcome, $"the {role}'s outcome is {outcome}: {result.Outcome}");
        Check(result.Reward == WarRewardStates.Full && result.Currency > 0, $"the {role} was paid in full: {result.Reward}, {result.Currency}");
        await UntilAsync(() => Session.Inventory.Currency == currencyBefore + result.Currency, 10, $"the {role}'s pay in the bag ({Session.Inventory.Currency} of {currencyBefore} + {result.Currency})");
        await FramesAsync(3);
        Check(panel.StripShown && panel.OkButton.IsVisibleInTree(), "the result shows with its OK: " + panel.StripText);
        Print($"war: {role}: \"{panel.StripText}\"");
        await SecondsAsync(2);
        Check(Session.Inventory.Currency == currencyBefore + result.Currency, $"the {role} is paid once");
        if (role == "leader") await ShotAsync("-result");
        Press(panel.OkButton);
        await UntilAsync(() => World.MapId != inside && World.Own is not null, 60, $"the {role} being put at the exit when the match's instance closes");
        await WarsUntilAsync(() => !WarBook.InMatch, 10, "no match is left once outside");
        await FramesAsync(3);
        Check(!panel.StripShown, "the score line is gone");
        Check(Session.Inventory.Currency == currencyBefore + result.Currency, "nothing more was paid on the way out");
        Print($"war: {role}: back on {World.MapId} at {Own().Cell} with {Session.Inventory.Currency} {_main.Bundle!.CurrencyName}");
    }

    /// <summary>The leader of the first guild: this client. <paramref name="foe"/> leads the other guild.</summary>
    private async Task WarLeaderRunAsync(string foe)
    {
        await LoginAsync();
        var hud = _main.Hud!;
        var panel = hud.War!;
        var before = Session.Inventory.Currency;
        // The way to the panel: Guild in the chat panel, then Guild war.
        hud.Guild!.SetOpen(true);
        await FramesAsync(3);
        Check(hud.Guild.WarButton.IsVisibleInTree(), "the guild panel has the Guild war button");
        Press(hud.Guild.WarButton);
        await FramesAsync(3);
        Check(panel.Open && !hud.Guild.Open, "it opens the war panel and closes the guild panel");
        await UntilAsync(() => WarBook.Known && OwnWar is not null, 10, "the wars as they stand");
        Check(WarBook.Guild is not null && WarBook.Leader, "this character leads a guild: " + panel.Text);
        Print("war: leader: the panel: " + panel.Text);
        Print("@ war-others:" + _main.Config.DevName);

        // The sign-up opens with the schedule; the leader signs the guild up with the row's button.
        await WarsUntilAsync(() => OwnWar!.Phase == WarPhases.SignUp, 60, "the sign-up opening");
        var war = OwnWar!;
        await UntilAsync(() => panel.ActionTextOf(war.Id) == UiText.WarSignUp, 10, "Sign up on the war's row: " + panel.Text);
        Press(panel.ActionOf(war.Id)!);
        await WarsUntilAsync(() => OwnWar!.SignedUp, 10, "the guild being signed up");
        await UntilAsync(() => panel.ActionTextOf(war.Id) == UiText.WarWithdraw, 10, "Withdraw in its place: " + panel.Text);
        Check(Session.Ui.Flash == UiText.WarNotice(WarNotices.SignedUp, war.Name), "the flash line says so: " + Session.Ui.Flash);
        Print("war: leader: signed up: " + panel.Text);
        await ShotAsync("-panel");

        var (map, team) = await EnterWarAsync("leader");
        Check(team == WarTeams.First, "the guild that signed up first is team 1: " + team);
        var marks = _main.WarMarks!;
        var points = map.Zones.Where(z => z.Kind == ZoneKinds.Capture).ToList();
        Check(points.Count > 0 && marks.TileCount > 0, $"the capture points and bases are painted on the ground from the bundle's zones ({marks.TileCount} tiles, {points.Count} points)");
        Check(WarBook.Points.Count == points.Count, "the server names as many points as the map has");

        // Once everybody of both teams is inside the server's list of fighters stands still, and the client can be measured with a full match in view.
        await UntilAsync(() => WarBook.FighterCount >= 2 * OwnWar!.TeamSize, 60, $"both teams inside ({WarBook.FighterCount} fighters)");
        await MeasureWarAsync(map, team);

        // To the middle point, where the foe comes too: while both stand in it nobody holds it.
        var middle = points[points.Count / 2];
        var number = points.IndexOf(middle) + 1;
        await WalkToAsync(Middle(middle.Area), 60, "the walk to the middle point");
        long foeId = 0;
        await UntilAsync(() => (foeId = World.Entities.FirstOrDefault(e => e.Kind == EntityKinds.Player && WarBook.IsEnemy(e.Id) && Inside(middle.Area, e.Cell))?.Id ?? 0) != 0, 90, "the foe on the middle point");
        await UntilAsync(() => WarBook.Points.First(p => p.Number == number) is { Holder: WarTeams.None, Contested: true }, 15, "the point contested and nobody's");
        await FramesAsync(3);
        Check(marks.MarkCount >= 2, $"the fighters in view carry their team's mark ({marks.MarkCount})");
        Check(panel.StripText.Contains(UiText.WarPointName(number) + UiText.WarTeamMark(WarTeams.None) + "!"), "the score line says the point is contested: " + panel.StripText);
        Print($"war: leader: on point {UiText.WarPointName(number)} with the foe: \"{panel.StripText}\"; {marks.MarkCount} team marks, {marks.TileCount} tiles");

        // The fight: a tap on a fighter of the other team asks to attack it; the server lets it land.
        var foeView = World.Find(foeId)!;
        var hp = foeView.Hp;
        Session.TapPlayer(foeId);
        await UntilAsync(() => foeView.Hp < hp || foeView.Dead, 30, "the first hit on the foe");
        await ShotAsync("-fight");
        await UntilAsync(() => foeView.Dead || World.Find(foeId) is null, 180, "the foe going down");
        Print("war: leader: the foe is down");
        await UntilAsync(() => WarBook.Points.First(p => p.Number == number).Holder == team, 15, "the point being this team's");
        var score = WarBook.First;
        await UntilAsync(() => WarBook.First > score, 10, "the score rising");
        Check(panel.StripText.Contains(UiText.WarPointName(number) + UiText.WarTeamMark(team)), "the score line marks the point with the team's shape: " + panel.StripText);
        Print($"war: leader: holding point {UiText.WarPointName(number)}: \"{panel.StripText}\"");

        await WarEndAsync("leader", WarOutcomes.Win, before);
        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
        Check(!WarBook.Known && !WarBook.InMatch, "no war is left once signed out");
        Print("war: the leader is done");
    }

    /// <summary>
    /// The budget (ARCHITECTURE section 9) with a full match in view: 40 fighters, 20 of each team, each with its team's mark, on the map with its painted
    /// zones: draw calls, triangles and frame time with the marks and without, and what the frame path allocates while they stand. The 36 others are players
    /// the client is told of here, and their teams a roster it is handed here: nothing is sent, and the server's own roster is put back afterwards.
    /// </summary>
    private async Task MeasureWarAsync(MapData map, int team)
    {
        OS.LowProcessorUsageMode = false;
        var marks = _main.WarMarks!;
        var own = Own().Cell;
        var real = WarBook.Teams.Select(f => new WarFighterRecord(f.Key, f.Value)).ToList();   // the server's own list, in view or not
        var ids = new List<long>();
        var appeared = new List<EntityRecord>();
        var crowd = new List<WarFighterRecord>(real);
        for (var i = 0; crowd.Count < 40; i++)
        {
            var cell = new GridCell(own.X + 2 + i % 9, Math.Max(1, own.Y - 2) + i / 9);
            if (!map.IsWalkable(cell.X, cell.Y)) continue;
            var id = 9_100_000 + i;
            ids.Add(id);
            appeared.Add(new EntityRecord(id, EntityKinds.Player, Own().DisplayKey, cell, Directions.S, null, 0, 1));
            crowd.Add(new WarFighterRecord(id, crowd.Count(f => f.Team == WarTeams.First) < 20 ? WarTeams.First : WarTeams.Second));
        }
        WarMatchMessage Roster(IReadOnlyList<WarFighterRecord> fighters) =>
            new(WarBook.MatchWar!, team, WarBook.First, WarBook.Second, WarBook.Target, WarBook.SecondsLeft(Clocks.Wall()), WarBook.Points, fighters);
        IReadOnlyList<WarFighterRecord> shown = real;
        void Told(WarMatchMessage told)
        {
            if (told.Fighters is not { } listed) return;
            real = listed.ToList();                                  // the server listed them again meanwhile: that is what is put back at the end,
            WarBook.Apply(Roster(shown), Clocks.Wall());             // and what is being measured stays on screen until then
        }
        Session.WarMatchReceived += Told;

        async Task<(double Calls, double Triangles, double Ms)> SampleAsync(double seconds)
        {
            await SecondsAsync(0.5);
            double calls = 0, triangles = 0;
            var frames = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                await AwaitFrame();
                calls += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
                triangles = Math.Max(triangles, Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame));
                frames++;
            }
            return (calls / Math.Max(1, frames), triangles, clock.Elapsed.TotalMilliseconds / Math.Max(1, frames));
        }

        World.ApplyDelta(new DeltaMessage(World.Tick, appeared, [], []), Clocks.View());
        shown = [];
        WarBook.Apply(Roster(shown), Clocks.Wall());              // the same 40 characters with no team: no mark
        await FramesAsync(4);
        Check(marks.MarkCount == 0, $"no mark without a roster ({marks.MarkCount})");
        var without = await SampleAsync(2);
        shown = crowd;
        WarBook.Apply(Roster(shown), Clocks.Wall());
        await FramesAsync(4);
        var inView = World.Entities.Count(e => WarBook.TeamOf(e.Id) != WarTeams.None);
        Check(marks.MarkCount == inView && inView >= 38, $"every fighter in view carries its team's mark ({marks.MarkCount} of {inView})");
        var (bytesBefore, framesBefore, _, _) = _main.Allocations;
        _main.CountAllocations = true;
        var with = await SampleAsync(3);
        _main.CountAllocations = false;
        var (bytes, quiet, _, _) = _main.Allocations;
        (bytes, quiet) = (bytes - bytesBefore, quiet - framesBefore);
        await ShotAsync("-crowd");
        World.ApplyDelta(new DeltaMessage(World.Tick, [], [], ids), Clocks.View());
        Session.WarMatchReceived -= Told;
        WarBook.Apply(Roster(real), Clocks.Wall());
        await FramesAsync(4);
        Check(WarBook.FighterCount == real.Count && marks.MarkCount <= real.Count, $"the server's own roster is back ({WarBook.FighterCount} of {real.Count}, {marks.MarkCount} marks in view)");
        OS.LowProcessorUsageMode = true;
        Print($"war: measure: {inView} fighters in view on {map.Width}x{map.Height} cells, {marks.TileCount} zone tiles: draw calls avg {with.Calls:0.0} with the team marks against {without.Calls:0.0} without; " +
              $"triangles peak {with.Triangles:0}; frame {with.Ms:0.0} ms against {without.Ms:0.0} ms; the frame path allocated {bytes} bytes in {quiet} quiet frames with the marks ({(quiet > 0 ? bytes / (double)quiet : 0):0.0} per frame)");
    }

    /// <summary>One of the three others: the leader's <c>mate</c>, the <c>foe</c> (who leads the other guild) or the <c>foe-mate</c>.</summary>
    private async Task WarJoinRunAsync(string role)
    {
        await LoginAsync();
        var hud = _main.Hud!;
        var panel = hud.War!;
        var before = Session.Inventory.Currency;
        hud.Guild!.SetOpen(true);
        await FramesAsync(3);
        Press(hud.Guild.WarButton);
        await UntilAsync(() => WarBook.Known && OwnWar is not null, 10, "the wars as they stand");
        if (role == "foe")
        {
            // After the leader's guild, whichever client is the faster one: guilds are paired in the order they signed up, and the leader's run expects team 1.
            await WarsUntilAsync(() => OwnWar!.Phase == WarPhases.SignUp && OwnWar.Guilds >= 1, 70, "the sign-up opening and the leader's guild being signed up");
            var war = OwnWar!;
            await UntilAsync(() => panel.ActionTextOf(war.Id) == UiText.WarSignUp, 10, "Sign up on the war's row: " + panel.Text);
            Press(panel.ActionOf(war.Id)!);
            await WarsUntilAsync(() => OwnWar!.SignedUp, 10, "the foe's guild being signed up");
        }
        else
        {
            Check(!WarBook.Leader, "a member does not lead: " + panel.Text);
            await WarsUntilAsync(() => OwnWar!.Phase != WarPhases.Idle, 60, "the sign-up opening");
            Check(OwnWar!.Phase != WarPhases.SignUp || panel.ActionOf(OwnWar.Id) is null, "a member has no Sign up: " + panel.Text);
        }
        var (map, team) = await EnterWarAsync(role);
        var points = map.Zones.Where(z => z.Kind == ZoneKinds.Capture).ToList();
        var home = map.Zones.First(z => z.Kind == ZoneKinds.TeamBase && z.Team == team);
        switch (role)
        {
            case "mate":
                // Waits at its base until its leader has won the middle point; then it takes the first one alone, and its team scores twice as fast.
                var mid = points.Count / 2 + 1;
                await UntilAsync(() => WarBook.Points.FirstOrDefault(p => p.Number == mid) is { Contested: false } won && won.Holder == team, 300, "the leader winning the middle point");
                await WalkToAsync(Middle(points[0].Area), 60, "the mate's walk to the first point");
                await UntilAsync(() => WarBook.Points.First(p => p.Number == 1).Holder == team, 15, "the first point being the mate's team's");
                Print($"war: mate: holding point {UiText.WarPointName(1)}: \"{panel.StripText}\"");
                await WarEndAsync(role, WarOutcomes.Win, before);
                break;
            case "foe":
                // Stands on the middle point, a cell beside where the leader will stand, until it is fought down; then it is put back at its base, having lost nothing.
                var stand = Middle(points[points.Count / 2].Area);
                await WalkToAsync(new GridCell(stand.X - 1, stand.Y), 60, "the foe's walk to the middle point");
                var exp = World.Exp?.BaseExp ?? 0;
                await UntilAsync(() => Session.Ui.Dead, 240, "the foe going down");
                Print("war: foe: down");
                await UntilAsync(() => !Session.Ui.Dead && World.Own is { Dead: false }, 30, "the foe being put back by the server after the war's delay");
                Check(Inside(home.Area, Own().Cell), $"the foe is back at its own base ({Own().Cell})");
                Check((World.Exp?.BaseExp ?? 0) == exp && Session.Inventory.Currency == before, $"a war death costs nothing: {World.Exp?.BaseExp ?? 0} EXP of {exp}, {Session.Inventory.Currency} of {before}");
                Print($"war: foe: back at the base at {Own().Cell} with its EXP and pay untouched");
                await WarEndAsync(role, WarOutcomes.Loss, before);
                break;
            default:
                // A late joiner: it stays at its base (a fighter inside at the end is paid, whatever it did).
                Check(Inside(home.Area, Own().Cell), "the foe's mate is at its base");
                await WarEndAsync(role, WarOutcomes.Loss, before);
                break;
        }
        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
        Print($"war: the {role} is done");
    }
}
