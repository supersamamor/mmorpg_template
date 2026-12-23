using System.Diagnostics;
using Game.Client.Core;
using Game.Client.Core.Skills;
using Godot;

namespace Game.Client.Scene;

// T-1031: the job list of the skill panel (run-e2e.ps1 -Run jobs), on a content copy where levels alone open every job that follows the starter job. Which jobs
// there are, how many and what they are called come from the bundle and the server's skills message; no job id, name or count is in this code.
public sealed partial class AutoRun
{
    /// <summary>
    /// A new character sees every job that follows its own in the list, none open; after the fights the server opens them all, and the list shows every one open,
    /// in the bundle's order, each reachable by scrolling. Then the last job of the list is chosen: its row, Change job, Cancel, Change job again and the
    /// confirmation, which alone sends <c>change_job</c>.
    /// </summary>
    private async Task JobsRunAsync()
    {
        await LoginAsync();
        var hud = _main.Hud!;
        var book = Session.Skills;
        await UntilAsync(() => book.Known, 10, "the own skills after the snapshot");
        var firstJob = book.JobId;
        var children = _main.Bundle!.ChildJobs(firstJob);
        Check(children.Count > 0, "the bundle has jobs that follow the starter job");
        Check(book.ChangeableJobs.Count == 0, "a new character: no job to change to");

        // Before the fights: every job is listed, none is open, and a closed row offers nothing.
        Press(hud.SkillsButton);
        await FramesAsync(4);
        var panel = hud.Skills!;
        var rows = panel.JobRows;
        Check(panel.Open && rows.Count == children.Count && rows.All(r => !r.Open), $"the list has a row for each of the {children.Count} jobs, none open ({rows.Count} rows)");
        Check(!panel.JobButtons.Jump.Visible, "with no job open there is no jump to the list");
        Press(rows[0].Button);
        await FramesAsync(3);
        Check(panel.StatusText.Contains(UiText.JobUnavailable(_main.Bundle.NameOf(rows[0].Job)), StringComparison.Ordinal), "a closed job says it is not available yet");
        Check(!panel.JobButtons.Change.Visible && !panel.JobButtons.Confirm.IsVisibleInTree(), "and offers no change");
        await ShotAsync("-jobs-closed");
        Press(hud.SkillsButton);
        await FramesAsync(3);

        var open = NearestOpenCellOutsideSafeZones(CurrentMap(), Own().Cell);
        await TapCellAsync(open);
        await UntilAsync(() => !Own().IsWalking && Own().Cell.X == open.X && Own().Cell.Y == open.Y, 30, "leaving the safe zone");
        var clock = Stopwatch.StartNew();
        while (book.ChangeableJobs.Count < children.Count && clock.Elapsed.TotalSeconds < 300)
        {
            var monster = NearestMonster();
            if (monster is null)
            {
                await WalkTowardMapMiddleAsync();
                continue;
            }
            if (!OnScreen(monster))
            {
                await TapCellAsync(StepToward(monster.Cell));
                await SecondsAsync(1);
                continue;
            }
            await TapWorldAsync(new Vector3((float)monster.X, 0.45f, (float)monster.Z));
            var fight = Stopwatch.StartNew();
            while (fight.Elapsed.TotalSeconds < 20 && World.Find(monster.Id) is { Dead: false }) await FrameAsync();
            await SecondsAsync(0.4);
        }
        Check(book.ChangeableJobs.Count == children.Count, $"the server opens every job after the fights ({book.ChangeableJobs.Count} of {children.Count}; {Exp()})");
        Print($"jobs: {Exp()}; the server opens {book.ChangeableJobs.Count} jobs");

        // Every job is in the list, open, in the bundle's order; the jump button brings the list into view; every row can be scrolled to.
        Press(hud.SkillsButton);
        await FramesAsync(4);
        rows = panel.JobRows;
        Check(rows.Count == children.Count && rows.All(r => r.Open), $"every one of the {children.Count} jobs has an open row ({rows.Count(r => r.Open)} open of {rows.Count})");
        Check(rows.Select(r => r.Job).SequenceEqual(children.Select(c => c.Id)), "the rows are in the bundle's order");
        for (var i = 0; i < rows.Count; i++)
        {
            var name = _main.Bundle.NameOf(rows[i].Job);
            var words = panel.JobRowWords(i);   // T-1046: the rows are painted; the panel says what each shows
            Check(words.Contains(name, StringComparison.Ordinal) && words.Contains(UiText.JobOpen, StringComparison.Ordinal), $"the row of {name} names it and says it is open ('{words}')");
        }
        Check(panel.JobButtons.Jump.Visible && panel.JobButtons.Jump.Text == UiText.JobsOpen(children.Count), "the jump button says how many jobs are open");
        Press(panel.JobButtons.Jump);
        await FramesAsync(3);
        Check(panel.JobRowInView(0), "the jump button scrolls to the job list");
        Check(hud.FindProblems().Count == 0, "the panel with the whole job list fits: " + string.Join(", ", hud.FindProblems().Take(3)));
        Print($"jobs: {rows.Count} rows, all open: {string.Join(", ", rows.Select(r => _main.Bundle.NameOf(r.Job)))}; {hud.NodeCount} UI nodes with the panel open");
        await ShotAsync("-jobs-open");
        for (var i = 0; i < rows.Count; i++)
        {
            panel.ShowJobRow(i);
            await FramesAsync(2);
            Check(panel.JobRowInView(i) && hud.Blocks(rows[i].Button.GetGlobalRect().Intersection(panel.PanelRect).GetCenter()), $"row {i + 1} can be scrolled into view and takes its touch");
        }
        await ShotAsync("-jobs-end");

        // Choose the last job of the list: nothing is sent before the confirmation.
        var job = rows[^1].Job;
        await ChangeJobThroughPanelAsync(panel, job, "-jobs-confirm");
        await FramesAsync(3);
        Check(Own().DisplayKey == job, "the character is seen with the new job");
        var next = _main.Bundle.ChildJobs(job).Count;
        Check(panel.JobRows.Count == next, $"the list now shows the jobs that follow the new job ({next})");
        Print($"jobs: first job {_main.Bundle.NameOf(firstJob)}, now {_main.Bundle.NameOf(book.JobId)}; {panel.StatusText}");
        await ShotAsync("-jobs-changed");
    }

    /// <summary>
    /// T-1031: a job change as a player makes it in the open skill panel: a tap on the job's row, Change job, Cancel (nothing sent), Change job again, and the
    /// confirmation, after which the server's <c>skills</c> message names the new job. <paramref name="shot"/> is the picture's suffix for the question.
    /// </summary>
    private async Task ChangeJobThroughPanelAsync(SkillPanel panel, string job, string shot)
    {
        var book = Session.Skills;
        var before = book.JobId;
        var name = _main.Bundle!.NameOf(job);
        var index = -1;
        var rows = panel.JobRows;
        for (var i = 0; i < rows.Count; i++)
            if (rows[i].Job == job) index = i;
        Check(index >= 0 && rows[index].Open, $"the job list has an open row for {name}");
        panel.ShowJobRow(index);
        await FramesAsync(2);
        Press(rows[index].Button);
        await FramesAsync(3);
        var buttons = panel.JobButtons;
        Check(buttons.Change.Visible && !buttons.Confirm.IsVisibleInTree() && panel.StatusText.Contains(UiText.JobOffer(name), StringComparison.Ordinal), "a tap on an open job's row offers Change job");
        Press(buttons.Change);
        await FramesAsync(3);
        Check(buttons.Confirm.IsVisibleInTree() && buttons.Cancel.IsVisibleInTree() && !buttons.Change.Visible, "Change job asks once more");
        Check(panel.StatusText.Contains(UiText.ChangeJobQuestion(name, _main.Bundle.NameOf(before)), StringComparison.Ordinal), "and the question names the job and the one left");
        Press(buttons.Cancel);
        await SecondsAsync(0.5);
        Check(book.JobId == before && buttons.Change.Visible && !buttons.Confirm.IsVisibleInTree(), "Cancel goes back to the offer and nothing was sent");
        Press(buttons.Change);
        await FramesAsync(3);
        await ShotAsync(shot);
        Press(buttons.Confirm);
        await UntilAsync(() => book.JobId == job, 10, "the new job");
        Print($"jobs: changed from {_main.Bundle.NameOf(before)} to {name} through its row, Change job and the confirmation");
    }
}
