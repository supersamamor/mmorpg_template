using System.Diagnostics;
using Game.Client.Core;
using Game.Client.Core.Combat;
using Game.Client.Core.World;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Client.Scene;

// T-817: the party auto-battle run (run-e2e.ps1 -Run party_battle), two dev-login clients against the battle content copy. The leader invites the ally; both stand by the slimes,
// each turns auto-battle on from the quest log, both see the two characters hit the same monster at least once, and each ends its run with a manual move. The server decides
// everything; the clients only start, watch and end.
public sealed partial class AutoRun
{
    /// <summary>
    /// <paramref name="partner"/> is the other client's name; <paramref name="leads"/> says whether this one invites (<c>--e2e-party-battle &lt;ally&gt;</c>) or answers
    /// (<c>--e2e-party-battle-join &lt;leader&gt;</c>).
    /// </summary>
    private async Task PartyBattleRunAsync(string partner, bool leads)
    {
        await LoginAsync();
        var hud = _main.Hud!;
        var auto = Session.Autopilot;
        if (leads)
        {
            Print("@ partybattle-second:" + _main.Config.DevName);
            var sent = false;
            void Notice(PartyNoticeMessage n) => sent |= n.Notice == PartyNotices.InviteSent;
            Session.PartyNoticeReceived += Notice;
            for (var tries = 0; !sent; tries++)
            {
                if (tries > 40) throw new TimeoutException("the ally never came online");
                Session.InviteToParty(partner);
                await SecondsAsync(1.5);
            }
            Session.PartyNoticeReceived -= Notice;
            await UntilAsync(() => Session.Party.InParty && Session.Party.Members.Count == 2, 30, "the ally joining");
        }
        else
        {
            await UntilAsync(() => Session.Party.Invite?.Name == partner, 90, "the invite");
            Session.AnswerParty(true);
            await UntilAsync(() => Session.Party.InParty && Session.Party.Members.Count == 2, 15, "joining");
        }
        var other = Session.Party.Members.First(m => !m.Mine).Id;
        Print($"party battle: {(leads ? "leader" : "ally")} {_main.Config.DevName} (#{World.OwnId}) in a party with {partner} (#{other})");

        // The leader stands by the slimes; the ally stands by the leader. Each waits for the other to stand still near it (the same cell for two seconds: a remote walk's end is
        // seen as its cell staying put). The partner's cell: the world view's when in view, else the one the server reports in party_members.
        GridCell? Mate() => World.Find(other) is { } seen ? seen.Cell : Session.Party.Members.FirstOrDefault(m => !m.Mine)?.Cell;
        for (var step = 0; step < 40; step++)
        {
            var near = leads ? NearestMonster()?.Cell : Mate();
            if (near is { } cell && GridDistance.Chebyshev(cell, Own().Cell) <= (leads ? 3 : 2) && !Own().IsWalking) break;
            if (near is null) await WalkTowardMapMiddleAsync();
            else await TapCellAsync(StepToward(near.Value));
            await SecondsAsync(1);
        }
        await UntilAsync(() => !Own().IsWalking, 10, "standing still");
        var standing = Stopwatch.StartNew();
        GridCell? last = null;
        var told = Stopwatch.StartNew();
        await UntilAsync(() =>
        {
            var mate = Mate();
            if (mate is null || !mate.Equals(last) || GridDistance.Chebyshev(mate.Value, Own().Cell) > 3) standing.Restart();
            last = mate;
            if (told.Elapsed.TotalSeconds >= 10)
            {
                told.Restart();
                Print($"party battle: at {Own().Cell}, the partner at {(mate?.ToString() ?? "?")} ({(World.Find(other) is null ? "not in view" : "in view")})");
                if (!leads && mate is { } far && GridDistance.Chebyshev(far, Own().Cell) > 2) _ = TapCellAsync(StepToward(far));
            }
            return standing.Elapsed.TotalSeconds >= 2;
        }, 90, "the partner standing beside");
        var anchor = Own().Cell;

        var mine = new HashSet<long>();
        var theirs = new HashSet<long>();
        World.Combat.Impact += (in HitImpact impact) =>
        {
            if (impact.Kind is not (HitKind.Hit or HitKind.Crit)) return;
            if (impact.Attacker == World.OwnId) mine.Add(impact.Target);
            else if (impact.Attacker == other) theirs.Add(impact.Target);
        };

        var log = hud.Quests!;
        if (!log.Open) Press(hud.Tracker);
        await FramesAsync(3);
        var (battle, _) = log.BattleButtons;
        Check(!battle.Disabled, "auto-battle can be started");
        Press(battle);
        await UntilAsync(() => auto.On && auto.Battle, 10, "the server's auto-battle status");
        Print($"party battle: auto-battle on at {anchor}, the partner {GridDistance.Chebyshev(World.Find(other)!.Cell, anchor)} cells away");

        var clock = Stopwatch.StartNew();
        while (auto.On && clock.Elapsed.TotalSeconds < 180 && !mine.Overlaps(theirs)) await FrameAsync();
        var shared = mine.Intersect(theirs).ToList();
        Print($"party battle: hit {mine.Count} monster(s), the partner {theirs.Count}, both {shared.Count} ({string.Join(", ", shared.Select(id => "#" + id))}) in {clock.Elapsed.TotalSeconds:0.0} s");
        Check(auto.On, $"the run went on by itself (it ended with {auto.Reason})");
        Check(shared.Count > 0, "both characters hit the same monster at least once");

        var open = NearestOpenCellOutsideSafeZones(CurrentMap(), new GridCell(Own().Cell.X + (leads ? 2 : -2), Own().Cell.Y));
        await TapCellAsync(open);   // the player's own order
        await UntilAsync(() => !auto.On, 10, "the manual input to end the run");
        Check(auto.Reason == AutopilotStops.ManualInput, $"walking ends it by manual input (the server said {auto.Reason})");
        Print("party battle: ended by a manual move");

        if (leads)
        {
            await SecondsAsync(3);   // the ally checks and walks too
            Session.LeaveParty();
        }
        await UntilAsync(() => !Session.Party.InParty, 120, "the party ending");
        Print("party battle: the party ended");
    }
}
