using System.Diagnostics;
using Game.Client.Core;
using Game.Client.Core.Net;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Godot;

namespace Game.Client.Scene;

// T-1023: the scripted risk mode runs, one dev-login client against a real server on a content copy (weak monsters whose kills always drop, a mode whose status
// stacks every few seconds and whose cooldown is two seconds). The ids of the status and of the monster that kills are the script's: nothing of the content is
// written here.
public sealed partial class AutoRun
{
    /// <summary>
    /// <c>--e2e-overtime &lt;status id&gt;</c>: the mode is refused inside the safe zone in words; outside, the confirmation states the risk and switches it on (its
    /// mark on the HUD); kills drop loot that goes to the pouch and not to the bag while the status stacks; the pouch shows as a list; walking back into the safe
    /// zone banks it into the bag; switched off there, the status goes.
    /// </summary>
    private async Task OvertimeRunAsync(string statusId)
    {
        await LoginAsync();
        var hud = _main.Hud!;
        var risk = Session.Risk;
        var start = Own().Cell;
        await UntilAsync(() => risk.Modes.Count > 0, 10, "the risk message with the game's modes");
        var mode = risk.Modes[0];
        Print($"overtime: mode \"{mode.Name}\": {mode.Description} | pouch \"{mode.PouchName}\", {risk.PouchSlots} slots");

        // Inside the safe zone the server refuses, and says why.
        await AskRiskAsync(mode);
        Check(hud.Risk!.AskText.Contains(mode.RiskText, StringComparison.Ordinal), "the confirmation states the mode's risk");
        Print($"overtime: confirmation \"{hud.Risk.AskText}\"");
        Press(hud.Risk.ConfirmButton);
        var refusal = UiText.RiskRefused(RiskReasons.SafeZone);
        await UntilAsync(() => Session.Ui.Flash == refusal, 10, "the safe zone's refusal (" + refusal + ")");
        Check(risk.On is null, "a refused switch changes nothing");
        Print("overtime: in the safe zone: " + Session.Ui.Flash);
        Press(hud.Risk.CloseButton);

        await RiskOnOutsideAsync(mode, shot: true);

        // Kills drop loot; with the mode on it goes to the pouch, and the status stacks.
        var item = await FillPouchAsync(() => risk.Pouch.Count > 0 && StacksOf(statusId) >= 2, "loot in the pouch and two stacks of the status");
        var pouched = risk.Pouch.Where(p => p.ItemId == item).Sum(p => p.Quantity);
        Check(Session.Inventory.Entries.All(e => e.Item != item), "what went to the pouch is not in the bag");
        Print($"overtime: pouch {string.Join(", ", risk.Pouch.Select(p => p.ItemId + " x" + p.Quantity))}; status {statusId} x{StacksOf(statusId)}; marks [{string.Join(", ", hud.EventTexts)}]");
        await ShotAsync("-hud");

        // The pouch as a list, with its count and the line that says what happens to it.
        Press(hud.BagButton);
        await FramesAsync(2);
        Press(hud.Bag!.RiskButton);
        await FramesAsync(3);
        Check(hud.Risk.PouchText.Contains(UiText.RiskPouchRule, StringComparison.Ordinal), "the pouch says it is lost on death and banked in a safe zone");
        Check(hud.Risk.PouchText.Contains(UiText.RiskPouchLine(_main.Bundle!.NameOf(item), risk.Pouch.First(p => p.ItemId == item).Quantity), StringComparison.Ordinal), "the pouch lists the item with its count");
        Check(hud.Risk.PouchText.Contains(UiText.RiskPouchTitle(mode.PouchName, risk.Pouch.Count, risk.PouchSlots), StringComparison.Ordinal), "the pouch's heading counts its slots");
        Print($"overtime: panel \"{hud.Risk.PouchText}\"");
        await ShotAsync("-pouch");
        Press(hud.Risk.CloseButton);

        // Banked by walking into the safe zone.
        await WalkBackAsync(start);
        await UntilAsync(() => risk.Pouch.Count == 0 && Session.Inventory.Entries.Where(e => e.Item == item).Sum(e => e.Quantity) >= pouched, 30, "the pouch banked into the bag");
        Print($"overtime: banked at {Own().Cell}: bag has {_main.Bundle.NameOf(item)} x{Session.Inventory.Entries.Where(e => e.Item == item).Sum(e => e.Quantity)}; flash \"{Session.Ui.Flash}\"");
        Check(risk.On is not null, "the mode stays on in a safe zone until it is switched off");
        Check(StacksOf(statusId) > 0, "the status stays while the mode is on");

        // Switched off in the safe zone (once out of combat and past the cooldown), the status goes: rested.
        var clock = Stopwatch.StartNew();
        while (risk.On is not null)
        {
            Check(clock.Elapsed.TotalSeconds < 40, "the mode was switched off; flash " + Session.Ui.Flash);
            Press(hud.BagButton);
            await FramesAsync(2);
            Press(hud.Bag.RiskButton);
            await FramesAsync(3);
            var off = hud.Risk.ToggleButtonOf(mode.Id)!;
            if (!off.Disabled) Press(off);
            await SecondsAsync(1.5);
            Press(hud.Risk.CloseButton);
        }
        await UntilAsync(() => StacksOf(statusId) == 0, 15, "the status going once off and safe");
        Check(!hud.EventTexts.Contains(UiText.StatusLetter(mode.Name)) || Session.Events.Active.Count > 0, "the mode's mark left the HUD");
        Print($"overtime: off and rested; marks [{string.Join(", ", hud.EventTexts)}]");

        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
        Print("logout: bye logout");
    }

    /// <summary>
    /// <c>--e2e-overtime-death &lt;monster id&gt; [--e2e-overtime-goal x,y]</c>: with the mode on, loot goes to the pouch; then the character attacks the monster the script made deadly and
    /// dies: the pouch is empty, the mode is off, the bag never got the loot, and the words say so.
    /// </summary>
    private async Task OvertimeDeathRunAsync(string deadly)
    {
        await LoginAsync();
        var hud = _main.Hud!;
        var risk = Session.Risk;
        await UntilAsync(() => risk.Modes.Count > 0, 10, "the risk message with the game's modes");
        var mode = risk.Modes[0];
        await RiskOnOutsideAsync(mode, shot: false);
        var item = await FillPouchAsync(() => risk.Pouch.Count > 0, "loot in the pouch");
        Print($"overtime: pouch {string.Join(", ", risk.Pouch.Select(p => p.ItemId + " x" + p.Quantity))}; now for {deadly}");

        var clock = Stopwatch.StartNew();
        // Where the script says the monster's herd stands (a cell of the content's own spawn area), until one is in view.
        GridCell? seen = Value("--e2e-overtime-goal")?.Split(',') is { Length: 2 } goal
            ? new GridCell(int.Parse(goal[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(goal[1], System.Globalization.CultureInfo.InvariantCulture))
            : null;
        while (!Session.Ui.Dead)
        {
            Check(clock.Elapsed.TotalSeconds < 240, $"died to {deadly} within 4 minutes; own {World.Own?.Cell}, flash {Session.Ui.Flash}");
            var monster = World.Entities.Where(e => e.Kind == EntityKinds.Monster && !e.Dead && e.DisplayKey == deadly)
                .OrderBy(e => GridDistanceSquared(e.Cell, Own().Cell)).FirstOrDefault();
            if (monster is null)
            {
                // Not in view: toward the script's cell, or where one was last seen.
                if (seen is { } toward) await TapCellAsync(StepToward(toward));
                else await WalkTowardMapMiddleAsync();
                await SecondsAsync(1.5);
                continue;
            }
            seen = monster.Cell;
            if (!OnScreen(monster))
            {
                await TapCellAsync(StepToward(monster.Cell));
                await SecondsAsync(1);
                continue;
            }
            await TapWorldAsync(new Vector3((float)monster.X, 0.45f, (float)monster.Z));
            await SecondsAsync(1);
        }
        await UntilAsync(() => risk.Pouch.Count == 0 && risk.On is null && risk.Notice == RiskNotices.Lost, 10, "the pouch lost and the mode off");
        Check(Session.Inventory.Entries.All(e => e.Item != item), "the lost loot never reached the bag");
        var words = UiText.RiskNotice(RiskNotices.Lost, null, mode);
        Print($"overtime: died to {deadly}: pouch empty, mode off; the words: \"{words}\"; flash \"{Session.Ui.Flash}\"");
        await FrameAsync();
        Check(hud.PanelButtonShown && hud.PanelText == UiText.YouDied, "the death screen shows");
        hud.PressPanelButton();
        await UntilAsync(() => !Session.Ui.Dead && World.Vitals is { Hp: > 0 }, 10, "respawn");
        await FramesAsync(3);
        Check(risk.Pouch.Count == 0 && risk.On is null, "nothing of the pouch or the mode came back with the respawn");
        Check(Own().Statuses.Count == 0, "no status came back with the respawn");
        Print($"overtime: respawned at {Own().Cell} with an empty pouch");

        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase == ConnectionPhase.LoginScreen, 10, "bye logout");
        Print("logout: bye logout");
    }

    private int StacksOf(string statusId) => Own().Statuses.FirstOrDefault(s => s.Id == statusId).Stacks;

    /// <summary>Opens the bag, then the risk panel from its heading, and presses the mode's switch: the confirmation is up.</summary>
    private async Task AskRiskAsync(RiskModeRecord mode)
    {
        var hud = _main.Hud!;
        Press(hud.BagButton);
        await FramesAsync(2);
        Check(hud.Bag!.RiskButton.Text == mode.Name, "with one mode the bag's button wears its name");
        Press(hud.Bag.RiskButton);
        await FramesAsync(3);
        Check(hud.Risk!.Open && !hud.Bag.Open, "the risk panel takes the bag's place");
        await UntilAsync(() => hud.Risk.ToggleButtonOf(mode.Id) is { Disabled: false }, 40, "the switch being ready (the cooldown)");
        Press(hud.Risk.ToggleButtonOf(mode.Id)!);
        await FramesAsync(3);
        Check(hud.Risk.Asking, "switching on asks once first");
    }

    /// <summary>Walks out of the safe zone and switches the mode on through the confirmation; its mark is on the HUD.</summary>
    private async Task RiskOnOutsideAsync(RiskModeRecord mode, bool shot)
    {
        var hud = _main.Hud!;
        var open = NearestOpenCellOutsideSafeZones(CurrentMap(), Own().Cell);
        await TapCellAsync(open);
        await UntilAsync(() => !Own().IsWalking && Own().Cell.X == open.X && Own().Cell.Y == open.Y, 30, "leaving the safe zone");
        await AskRiskAsync(mode);
        if (shot) await ShotAsync("-confirm");
        Press(hud.Risk!.ConfirmButton);
        await UntilAsync(() => Session.Risk.On?.Id == mode.Id, 10, "the mode on; flash " + Session.Ui.Flash);
        await FramesAsync(3);
        Check(!hud.Risk.Asking, "the confirmation left");
        Check(hud.EventTexts.Any(t => t.StartsWith(UiText.StatusLetter(mode.Name), StringComparison.Ordinal)), "the mode's mark is in the HUD's event row");
        Print($"overtime: on at {Own().Cell}: \"{Session.Ui.Flash}\"; marks [{string.Join(", ", hud.EventTexts)}]");
        Press(hud.Risk.CloseButton);
        await FramesAsync(2);
    }

    /// <summary>Hunts and picks drops up until <paramref name="done"/>; returns the first item that went to the pouch.</summary>
    private async Task<string> FillPouchAsync(Func<bool> done, string what)
    {
        var risk = Session.Risk;
        for (var attempt = 0; attempt < 20 && !done(); attempt++)
        {
            if (risk.Pouch.Count == 0 || FindDrop() is null) await HuntOneAsync(60);
            await SecondsAsync(1);
            for (var pick = 0; pick < 4; pick++)
            {
                var drop = FindDrop();
                if (drop is null) break;
                var before = risk.Version;
                if (!OnScreen(drop))
                {
                    await TapCellAsync(drop.Cell);
                    await SecondsAsync(1);
                }
                await TapWorldAsync(new Vector3((float)drop.X, 0.15f, (float)drop.Z));
                var clock = Stopwatch.StartNew();
                while (clock.Elapsed.TotalSeconds < 8 && risk.Version == before && World.Find(drop.Id) is not null) await FrameAsync();
                await FramesAsync(2);
            }
        }
        Check(done(), what + $"; pouch {risk.Pouch.Count}, statuses [{string.Join(", ", Own().Statuses.Select(s => s.Id + " x" + s.Stacks))}], flash {Session.Ui.Flash}");
        Check(risk.Notice is RiskNotices.Pouched or RiskNotices.On, "the last word about the pouch is a pick-up");
        return risk.Pouch[0].ItemId;
    }

    /// <summary>Walks to <paramref name="cell"/> in steps that stay on screen.</summary>
    private async Task WalkBackAsync(GridCell cell)
    {
        var clock = Stopwatch.StartNew();
        while (!(Own().Cell.X == cell.X && Own().Cell.Y == cell.Y))
        {
            Check(clock.Elapsed.TotalSeconds < 60, $"walked back to {cell}; own {Own().Cell}");
            await TapCellAsync(StepToward(cell));
            await SecondsAsync(1);
        }
    }
}
