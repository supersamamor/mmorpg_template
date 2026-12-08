using System.Diagnostics;
using Game.Client.Core;
using Game.Client.Core.Net;
using Game.Client.Core.World;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The scripted duo runs (T-1019), two dev-login clients on one map against a real server without a database (the server keeps cards and bonds in memory then):
/// <list type="bullet">
/// <item><c>--e2e-duo &lt;partner&gt;</c> (the asker): enters, asks the script for the second client, opens the duo panel from the party panel, fills in its card
/// (a playstyle, Looking for Duo) and saves it, finds the partner on the discover list and asks it from there, sees the bond; kills a monster with the partner
/// near and sees the affinity and the level go up; checks in and sees the teleport unlock; waits for the partner to walk off, teleports to it with the panel's
/// button and stands on its cell; sees the cooldown on the button; breaks the bond through the one confirmation; and is refused a new ask while the wait runs.</item>
/// <item><c>--e2e-duo-join &lt;asker&gt;</c> (the partner): enters, saves a card that is looking, answers the ask prompt with Team up, follows the asker until the two
/// have checked in, walks off and waits there, and sees the bond end when the asker breaks it.</item>
/// </list>
/// The script's content copy only lowers the bond's level thresholds, so one kill and one check-in reach the teleport; the clients decide nothing.
/// </summary>
public sealed class DuoRuns
{
    private const int WalkOff = 6;

    private readonly Main _main;
    private readonly string _monster;
    private readonly Func<string, Task> _shot;
    private readonly Func<Task<string>> _cost;

    /// <summary>
    /// Prepares the runs; <paramref name="monster"/> is the monster id the asker hunts (the script's <c>--e2e-monster</c>); <paramref name="shot"/> saves a picture with a
    /// suffix; <paramref name="cost"/> reads the frame's draw calls and triangles over a second (zeros without a renderer).
    /// </summary>
    public DuoRuns(Main main, string monster, Func<string, Task> shot, Func<Task<string>> cost)
    {
        _main = main;
        _monster = monster;
        _shot = shot;
        _cost = cost;
    }

    /// <summary>The budget (ARCHITECTURE §9) with the panel as it is now: the HUD's nodes, the frame's draw calls, and what the panel's own refresh allocates and takes.</summary>
    private async Task MeasureAsync(string what)
    {
        var hud = _main.Hud!;
        var cost = await _cost();
        // The panel's own share of a frame: its refresh, as the HUD calls it once a frame, a thousand times over with nothing new from the server. (A frame's whole
        // allocation is the world's: with monsters walking in view it is thousands of bytes whatever panel is open.)
        const int Calls = 1000;
        hud.Duo!.Refresh(ConnectionPhase.Online);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < Calls; i++) hud.Duo.Refresh(ConnectionPhase.Online);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Print($"duo: measure, {what}: {hud.NodeCount} UI nodes; {cost}; the panel's refresh allocated {bytes} bytes in {Calls} calls and took {clock.Elapsed.TotalMilliseconds * 1000 / Calls:0.00} us a call");
    }

    private ClientSession Session => _main.Session!;

    private WorldView World => Session.World;

    /// <summary>The asker.</summary>
    public async Task AskerAsync(string partner)
    {
        await EnterAsync();
        Print($"duo: asker {_main.Config.DevName} in the world as {World.OwnId}; asking for {partner}");
        Print("@ duo-second:" + _main.Config.DevName);
        await MeasureAsync("the panel closed");
        var panel = await OpenPanelAsync();
        await UntilAsync(() => Session.Duo.HasProfile && Session.Duo.State is not null, 20, "the options and the (empty) bond from the server");
        await FramesAsync(2);
        Check(!Session.Duo.Bonded && panel.BondText.Contains(UiText.DuoNone), "a new character has no duo: " + panel.BondText);
        Check(Session.Duo.State!.Unlocks.Count == 3, "the three unlocks are listed, locked: " + panel.BondText);

        // The card: a playstyle and Looking for Duo, saved; the server answers with the card it holds.
        await SaveCardAsync(panel, pickPlaystyle: true);
        Print("duo: card saved: " + panel.CardText);
        await _shot("-card");
        await MeasureAsync("the card page");

        // The discover list until the partner is on it (it saves its own card first), then Ask from its row.
        Button? ask = null;
        for (var tries = 0; ask is null; tries++)
        {
            if (tries > 30) throw new TimeoutException("the partner never showed on the discover list: " + panel.ListText);
            Press(panel.FindTab);   // each turn to the page asks the server anew
            await SecondsAsync(4);  // within the look bucket's refill
            ask = panel.ListAskButton(partner);
        }
        Print("duo: discover list: " + panel.ListText);
        Check(!panel.ListText.Contains(_main.Config.DevName + ":"), "the list does not show the asker itself");
        await _shot("-discover");
        await MeasureAsync("the discover page");
        Press(ask);
        await UntilAsync(() => Session.Duo.Bonded, 60, "the partner's answer");
        Press(panel.BondTab);
        await FramesAsync(3);
        var state = Session.Duo.State!;
        Check(state.Partner!.Name == partner && state.Level == 1 && state.Affinity == 0, $"a new bond is level 1 with no affinity: {panel.BondText}");
        Check(panel.UnlockButton(DuoUnlocks.Teleport) is { Disabled: true, Text: UiText.DuoLocked }, "the teleport is locked at level 1");
        Print("duo: bonded: " + panel.BondText);
        panel.SetOpen(false);
        await MeasureAsync("the panel closed, the partner in view");

        // Affinity from a kill with the partner near (it follows).
        var partnerId = state.Partner.Id ?? throw new InvalidOperationException("the partner plays, so it has an id");
        var clock = Stopwatch.StartNew();
        while (Session.Duo.State!.Affinity < 1)
        {
            if (clock.Elapsed.TotalSeconds > 240) throw new TimeoutException("no affinity from a kill; " + Where(partnerId));
            var monster = NearestMonster();
            if (monster is null)
            {
                Session.TapGround(StepToward(new GridCell(CurrentMap().Width / 2, CurrentMap().Height / 2)), Clocks.View());
                await SecondsAsync(2);
                continue;
            }
            if (World.Find(partnerId) is not { } near || GridDistance.Chebyshev(near.Cell, Own().Cell) > 4)
            {
                await SecondsAsync(1);   // the partner follows by what it sees
                continue;
            }
            Session.TapEntity(monster.Id);
            await SecondsAsync(0.5);
            var refused = Session.Ui.Target != monster.Id;
            var fight = Stopwatch.StartNew();
            while (Session.Ui.Target == monster.Id && !Session.Ui.Dead && fight.Elapsed.TotalSeconds < 30) await FramesAsync(1);
            if (World.Find(monster.Id) is not null and { Dead: false } && refused)
            {
                Session.TapGround(StepToward(monster.Cell), Clocks.View());   // out of the safe zone first
                await SecondsAsync(1.5);
                continue;
            }
            await SecondsAsync(1.5);   // the duo service counts what the tick earned at its next pulse
        }
        Check(Session.Duo.State!.Level >= 2, "one shared kill reached level 2 on the run's thresholds: " + Session.Duo.State.Affinity);
        Print($"duo: a shared kill: affinity {Session.Duo.State.Affinity}, level {Session.Duo.State.Level} ({Session.Duo.State.LevelName}), today {Session.Duo.State.Today}/{Session.Duo.State.Cap}");

        // The check-in: the two are near each other.
        panel = await OpenPanelAsync();
        await UntilAsync(() => World.Find(partnerId) is { } p && GridDistance.Chebyshev(p.Cell, Own().Cell) <= 4, 30, "the partner near for the check-in; " + Where(partnerId));
        var before = Session.Duo.State.Affinity;
        Press(panel.CheckInButton);
        await UntilAsync(() => Session.Duo.State!.CheckedIn, 15, "the check-in");
        await FramesAsync(3);
        state = Session.Duo.State!;
        Check(state.Affinity > before && state.Level >= 3, $"the check-in gave affinity and reached the teleport's level: {panel.BondText}");
        Check(panel.UnlockButton(DuoUnlocks.Teleport) is { Text: UiText.DuoGo }, "the teleport's button says Go: " + panel.BondText);
        Check(panel.UnlockButton(DuoUnlocks.Revive) is { Disabled: true, Text: UiText.DuoLocked }, "the revive stays locked below its level");
        Print("duo: checked in: " + panel.BondText);
        await _shot("-bonded");
        await MeasureAsync("the bond page");

        // The teleport: the partner walks off; Go until the fight's in-combat time is over; then the two stand on one cell.
        await UntilAsync(() => World.Find(partnerId) is { } p && GridDistance.Chebyshev(p.Cell, Own().Cell) >= WalkOff - 1, 60, "the partner walking off; " + Where(partnerId));
        await SecondsAsync(2);   // it stands still by now
        var from = Own().Cell;
        var refusals = new List<string>();
        void Refused(DuoRefusedMessage r) => refusals.Add(r.Reason);
        Session.DuoRefusedReceived += Refused;
        clock.Restart();
        while (Session.Duo.CooldownLeft(DuoUnlocks.Teleport, Clocks.Wall()) <= 0)
        {
            if (clock.Elapsed.TotalSeconds > 60) throw new TimeoutException("the teleport never went: " + string.Join(", ", refusals));
            Press(panel.UnlockButton(DuoUnlocks.Teleport)!);
            await SecondsAsync(2);
        }
        Session.DuoRefusedReceived -= Refused;
        Check(refusals.All(r => r == DuoReasons.InCombat), "the only refusal was the fight's in-combat time: " + string.Join(", ", refusals));
        await UntilAsync(() => World.Find(partnerId) is { } p && GridDistance.Chebyshev(p.Cell, Own().Cell) == 0, 15, "standing on the partner's cell; " + Where(partnerId));
        await FramesAsync(3);
        Check(panel.UnlockButton(DuoUnlocks.Teleport) is { Disabled: true } wait && wait.Text != UiText.DuoGo, "the teleport's button shows its cooldown");
        Print($"duo: teleported from {from} to the partner at {Own().Cell}; the button says {panel.UnlockButton(DuoUnlocks.Teleport)!.Text}; refused first: {refusals.Count}");

        // Break Bond: one confirmation, then at once.
        Press(panel.BreakButton);
        await FramesAsync(2);
        Check(panel.Confirming && Session.Duo.Bonded, "Break Bond asks once before it sends anything");
        Press(panel.BreakYesButton);
        await UntilAsync(() => !Session.Duo.Bonded, 15, "the bond ending");
        await FramesAsync(3);
        Check(Session.Duo.RebondLeft(Clocks.Wall()) > 0, "the wait before a new bond runs");
        Check(panel.BondText.Contains(UiText.DuoNone), "the panel is back to no duo: " + panel.BondText);
        var again = string.Empty;
        void Again(DuoRefusedMessage r) => again = r.Reason;
        Session.DuoRefusedReceived += Again;
        panel.NameField.Text = partner;
        Press(panel.AskButton);
        await UntilAsync(() => again.Length > 0, 15, "the answer to an ask during the wait");
        Session.DuoRefusedReceived -= Again;
        Check(again == DuoReasons.Cooldown, "an ask during the wait is refused as cooldown: " + again);
        Print("duo: broken; a new ask is refused: " + Session.Ui.Flash);
        panel.SetOpen(false);
        await LeaveAsync();
    }

    /// <summary>The partner.</summary>
    public async Task PartnerAsync(string asker)
    {
        await EnterAsync();
        Print($"duo: partner {_main.Config.DevName} in the world as {World.OwnId}; waiting for {asker}'s ask");
        var panel = await OpenPanelAsync();
        await UntilAsync(() => Session.Duo.HasProfile, 20, "the options from the server");
        await SaveCardAsync(panel, pickPlaystyle: false);
        panel.SetOpen(false);
        await UntilAsync(() => panel.PromptShown && Session.Duo.Ask?.Name == asker, 180, "the ask prompt");
        Press(panel.AcceptButton);
        await UntilAsync(() => Session.Duo.Bonded, 15, "the bond");
        Check(Session.Duo.State!.Partner!.Name == asker, "bonded with the asker");
        var askerId = Session.Duo.State.Partner.Id ?? throw new InvalidOperationException("the asker plays, so it has an id");
        Print("duo: bonded with " + asker);

        // Follow the asker until the two have checked in.
        var clock = Stopwatch.StartNew();
        while (Session.Duo.State is { Partner: not null, CheckedIn: false })
        {
            if (clock.Elapsed.TotalSeconds > 300) throw new TimeoutException("no check-in");
            if (World.Find(askerId) is { } lead && GridDistance.Chebyshev(lead.Cell, Own().Cell) > 2) Session.TapGround(lead.Cell, Clocks.View());
            await SecondsAsync(1);
        }
        Check(Session.Duo.Bonded, "still bonded at the check-in");
        Print($"duo: checked in: affinity {Session.Duo.State!.Affinity}, level {Session.Duo.State.Level}");

        // Walk off and stand there: the asker comes by the teleport.
        var away = AwayFrom(Own().Cell, World.Find(askerId)?.Cell ?? Own().Cell);
        Session.TapGround(away, Clocks.View());
        await UntilAsync(() => GridDistance.Chebyshev(Own().Cell, away) == 0 || !Session.Duo.Bonded, 30, "walking off to " + away);
        Print($"duo: waiting at {Own().Cell}");
        await UntilAsync(() => !Session.Duo.Bonded, 180, "the asker breaking the bond");
        Check(Session.Duo.RebondLeft(Clocks.Wall()) > 0, "the one who did not break it waits too");
        Print("duo: the bond ended (" + Session.Ui.Flash + ")");
        await LeaveAsync();
    }

    private async Task<DuoPanel> OpenPanelAsync()
    {
        var hud = _main.Hud!;
        if (hud.Duo is { Open: true } open) return open;
        Press(hud.Chat!.OpenButton);
        await FramesAsync(2);
        Press(hud.Chat.PartyButton);
        await FramesAsync(2);
        Press(hud.Party!.DuoButton);
        await FramesAsync(2);
        var panel = hud.Duo!;
        Check(panel.Open && !hud.Party.Open && !hud.Chat.Open, "the party panel's Duo button opens the duo panel");
        return panel;
    }

    private async Task SaveCardAsync(DuoPanel panel, bool pickPlaystyle)
    {
        Press(panel.CardTab);
        await FramesAsync(2);
        Check(panel.SaveButton.Disabled, "nothing to save before a choice is made");
        if (pickPlaystyle) Press(panel.PlaystyleButton);
        Press(panel.LookingButton);
        await FramesAsync(2);
        Press(panel.SaveButton);
        await UntilAsync(() => Session.Duo.Card.Looking && !Session.Duo.DraftChanged, 15, "the server's answer to the card");
        Check(!pickPlaystyle || Session.Duo.Card.Playstyle == Session.Duo.Playstyles[0].Id, "the server holds the playstyle that was picked");
        await FramesAsync(2);
        Check(panel.LookingButton.Text == UiText.DuoLooking(true), "the switch says On: " + panel.LookingButton.Text);
    }

    /// <summary>
    /// A cell a straight walk from <paramref name="from"/> that is at least <see cref="WalkOff"/> cells from <paramref name="other"/> (the asker, who stands a cell or
    /// two aside), in the first direction that has one.
    /// </summary>
    private GridCell AwayFrom(GridCell from, GridCell other)
    {
        var map = CurrentMap();
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1) })
        {
            for (var step = 1; step <= WalkOff + 4 && map.IsWalkable(from.X + dx * step, from.Y + dy * step); step++)
            {
                var cell = new GridCell(from.X + dx * step, from.Y + dy * step);
                if (GridDistance.Chebyshev(cell, other) >= WalkOff) return cell;
            }
        }
        throw new InvalidOperationException("no straight walk to " + WalkOff + " cells from " + other + " starting at " + from);
    }

    private string Where(long partnerId) => $"own {World.Own?.Cell}, partner {World.Find(partnerId)?.Cell.ToString() ?? "out of view"}";

    private EntityView? NearestMonster()
    {
        var own = Own().Cell;
        EntityView? best = null;
        foreach (var e in World.Entities)
        {
            if (e.Kind != EntityKinds.Monster || e.Dead || (_monster.Length > 0 && e.DisplayKey != _monster)) continue;
            if (best is null || GridDistance.Chebyshev(e.Cell, own) < GridDistance.Chebyshev(best.Cell, own)) best = e;
        }
        return best;
    }

    private EntityView Own() => World.Own ?? throw new InvalidOperationException("not in the world");

    private Game.Client.Core.Bundle.MapData CurrentMap() =>
        World.MapId is { } id && _main.Bundle!.TryGetMap(id, out var map) && map is not null ? map : throw new InvalidOperationException("no map " + World.MapId);

    private GridCell StepToward(GridCell target)
    {
        var map = CurrentMap();
        var own = Own().Cell;
        double dx = target.X - own.X, dy = target.Y - own.Y;
        var length = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
        for (var reach = Math.Min(4, length); reach >= 1; reach--)
        {
            var cell = new GridCell(own.X + (int)Math.Round(dx / length * reach), own.Y + (int)Math.Round(dy / length * reach));
            if (map.IsWalkable(cell.X, cell.Y)) return cell;
        }
        return own;
    }

    private async Task EnterAsync()
    {
        await FramesAsync(3);
        Session.Login(_main.Config.DevName, Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.Online && World.Own is not null && _main.LoadedMap == World.MapId, 20, "entering the world");
        await FramesAsync(3);
    }

    private async Task LeaveAsync()
    {
        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
        await FramesAsync(3);
        Check(!Session.Duo.Bonded && Session.Duo.Ask is null && !Session.Duo.HasProfile, "nothing of the duo is left once signed out");
    }

    private static void Press(Button button)
    {
        Check(button.IsVisibleInTree() && !button.Disabled, $"the button \"{button.Text}\" can be pressed");
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private async Task FramesAsync(int count)
    {
        for (var i = 0; i < count; i++) await _main.ToSignal(_main.GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task SecondsAsync(double seconds)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds) await FramesAsync(1);
    }

    private async Task UntilAsync(Func<bool> condition, double seconds, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed.TotalSeconds > seconds)
                throw new TimeoutException($"timed out after {seconds} s waiting for {what}; phase {Session.Connection.Phase}; bonded {Session.Duo.Bonded}; affinity " +
                                           $"{Session.Duo.State?.Affinity}; flash {Session.Ui.Flash}");
            await FramesAsync(1);
        }
    }

    private static void Check(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException("check failed: " + what);
    }

    private static void Print(string line) => GD.Print("[e2e] " + line);
}
