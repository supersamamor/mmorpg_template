using System;
using System.Collections.Generic;
using Game.Client.Core.Bundle;

namespace Game.Client.Core.Skills;

/// <summary>Where a job the player could move to stands (T-1031).</summary>
public enum JobChoiceState
{
    /// <summary>The server's <c>skills</c> message lists it: the player may change to it now.</summary>
    Open,

    /// <summary>
    /// The bundle says it follows the player's job, and the server does not list it. The client is not told which requirement fails (the bundle carries none and
    /// the message only the open jobs), so the row says no more than "not available yet".
    /// </summary>
    Closed,
}

/// <summary>One line of the skill panel's job list (T-1031).</summary>
/// <param name="JobId">The job.</param>
/// <param name="Name">Its display name (the bundle's; the id for a job the bundle does not have).</param>
/// <param name="Description">Its short description from the bundle, or null.</param>
/// <param name="Icon">Its icon's asset key from the bundle, or null.</param>
/// <param name="State">Whether the server lets the player change to it now.</param>
public sealed record JobChoice(string JobId, string Name, string? Description, string? Icon, JobChoiceState State);

/// <summary>
/// The skill panel's job list (T-1031, ARCHITECTURE §7.4): every job the player could move to from the current one, as many as the data has. The jobs the server
/// says are open come first, then the rest of the current job's children in the bundle; each group keeps the bundle's order. Nothing here decides anything: "open"
/// is the server's word (<see cref="SkillBook.ChangeableJobs"/>), and the server checks the <c>change_job</c> again.
/// </summary>
public static class JobChoices
{
    /// <summary>Fills <paramref name="into"/> (cleared first) for a player whose job is <paramref name="currentJob"/> and whom the server lets change to <paramref name="open"/>.</summary>
    public static void Build(DisplayBundle bundle, string currentJob, IReadOnlyList<string> open, List<JobChoice> into)
    {
        into.Clear();
        var children = bundle.ChildJobs(currentJob);
        foreach (var job in children)
            if (Contains(open, job.Id)) into.Add(new JobChoice(job.Id, job.Name, job.Description, job.Icon, JobChoiceState.Open));
        // A job the server opens that the bundle does not list under the current one (an older bundle): still offered, after the others, in the server's order.
        foreach (var id in open)
        {
            if (Find(into, id) is not null) continue;
            var job = bundle.Job(id);
            into.Add(new JobChoice(id, job?.Name ?? bundle.NameOf(id), job?.Description, job?.Icon, JobChoiceState.Open));
        }
        foreach (var job in children)
            if (!Contains(open, job.Id)) into.Add(new JobChoice(job.Id, job.Name, job.Description, job.Icon, JobChoiceState.Closed));
    }

    /// <summary>How many of <paramref name="choices"/> are open.</summary>
    public static int OpenCount(IReadOnlyList<JobChoice> choices)
    {
        var count = 0;
        for (var i = 0; i < choices.Count; i++)
            if (choices[i].State == JobChoiceState.Open) count++;
        return count;
    }

    /// <summary>The line for <paramref name="jobId"/> in <paramref name="choices"/>, or null.</summary>
    public static JobChoice? Find(IReadOnlyList<JobChoice> choices, string? jobId)
    {
        if (jobId is null) return null;
        for (var i = 0; i < choices.Count; i++)
            if (string.Equals(choices[i].JobId, jobId, StringComparison.Ordinal)) return choices[i];
        return null;
    }

    private static bool Contains(IReadOnlyList<string> ids, string id)
    {
        for (var i = 0; i < ids.Count; i++)
            if (string.Equals(ids[i], id, StringComparison.Ordinal)) return true;
        return false;
    }
}

/// <summary>What the skill panel shows under the job list (T-1031).</summary>
public enum JobPromptStep
{
    /// <summary>No job is selected.</summary>
    None,

    /// <summary>An open job is selected: the panel offers "Change job".</summary>
    Offer,

    /// <summary>"Change job" was pressed: the panel names the job and asks once more.</summary>
    Confirm,

    /// <summary>A job that is not open is selected: the panel says so and offers nothing.</summary>
    Unavailable,
}

/// <summary>
/// The selection and the confirmation step of a job change (T-1031): a tap on a row selects the job, "Change job" asks once more naming it, and only the
/// confirmation gives the id to send. Changing job is a big step for a new player and the client knows no way back, so it never goes out on one tap. It follows
/// the list: a selected job that left the list is forgotten, and a confirmation whose job is no longer open is taken back. <see cref="Version"/> moves on every
/// change, so the panel redraws only then.
/// </summary>
public sealed class JobChangePrompt
{
    /// <summary>The selected job, or null.</summary>
    public string? Selected { get; private set; }

    /// <summary>True while the panel asks "really?" for <see cref="Selected"/>.</summary>
    public bool Confirming { get; private set; }

    /// <summary>Counts changes.</summary>
    public int Version { get; private set; }

    /// <summary>What the panel shows for the selection, given the list as it is now.</summary>
    public JobPromptStep Step(IReadOnlyList<JobChoice> choices) => JobChoices.Find(choices, Selected) switch
    {
        null => JobPromptStep.None,
        { State: JobChoiceState.Open } => Confirming ? JobPromptStep.Confirm : JobPromptStep.Offer,
        _ => JobPromptStep.Unavailable,
    };

    /// <summary>A tap on a job's row: selects it (a tap on the selected row clears the selection). Any tap ends a confirmation.</summary>
    public void Select(string jobId)
    {
        Selected = string.Equals(Selected, jobId, StringComparison.Ordinal) ? null : jobId;
        Confirming = false;
        Version++;
    }

    /// <summary>Clears the selection (the panel opened, or a skill was selected instead).</summary>
    public void Clear()
    {
        if (Selected is null && !Confirming) return;
        Selected = null;
        Confirming = false;
        Version++;
    }

    /// <summary>"Change job" was pressed: asks once more when the selected job is open. False (and nothing changes) otherwise.</summary>
    public bool Ask(IReadOnlyList<JobChoice> choices)
    {
        if (Confirming || JobChoices.Find(choices, Selected) is not { State: JobChoiceState.Open }) return false;
        Confirming = true;
        Version++;
        return true;
    }

    /// <summary>Cancel was pressed: back to the offer; the job stays selected.</summary>
    public void Cancel()
    {
        if (!Confirming) return;
        Confirming = false;
        Version++;
    }

    /// <summary>
    /// The confirmation was pressed: the job to send as <c>change_job</c>, or null when nothing was being confirmed or the job is no longer open. The question
    /// closes either way; the job stays selected until the server's new list arrives (a refusal leaves it in the list, to try again).
    /// </summary>
    public string? Confirm(IReadOnlyList<JobChoice> choices)
    {
        if (!Confirming) return null;
        Confirming = false;
        Version++;
        return JobChoices.Find(choices, Selected) is { State: JobChoiceState.Open } choice ? choice.JobId : null;
    }

    /// <summary>The list changed: forgets a selected job that left it, and takes back a confirmation whose job is no longer open.</summary>
    public void Sync(IReadOnlyList<JobChoice> choices)
    {
        if (Selected is null) return;
        var choice = JobChoices.Find(choices, Selected);
        if (choice is null)
        {
            Selected = null;
            Confirming = false;
            Version++;
        }
        else if (Confirming && choice.State != JobChoiceState.Open)
        {
            Confirming = false;
            Version++;
        }
    }
}
