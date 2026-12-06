using System.Text;
using System.Text.Json.Nodes;
using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
using Game.Client.Core.Skills;
using Game.Content.ClientExport;
using Game.Shared.Protocol;
using Game.Shared.Random;
using Game.Tests.World;
using ClientSession = Game.Client.Core.ClientSession;

namespace Game.Tests.Client;

/// <summary>
/// T-1031 in the client: the skill panel's job list (any number of jobs, the open ones first, each group in the bundle's order, the state in words) and the
/// confirmation step of a job change. The rules are tested on bundles made for the test, so they hold for whatever jobs a game has; two tests read the sample content.
/// </summary>
public class JobListClientTests
{
    private const string Start = "job.test_start";
    private const string LongName = "Billing, Collection and Extraordinarily Long Receivables Reconciliation";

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
    }

    private static readonly byte[] SampleBytes = ClientBundleExporter.Export(TestGrids.SampleContent).FileBytes;

    /// <summary>The sample bundle with its jobs replaced: a starter job and <paramref name="children"/> under it, in this order, each with a description and an icon key.</summary>
    private static DisplayBundle BundleWith(params (string Id, string Name)[] children)
    {
        var root = JsonNode.Parse(SampleBytes)!.AsObject();
        var jobs = new JsonArray { new JsonObject { ["id"] = Start, ["name"] = "Starter" } };
        foreach (var (id, name) in children)
            jobs.Add(new JsonObject { ["id"] = id, ["name"] = name, ["description"] = "About " + name + ".", ["parent"] = Start, ["icon"] = "icon." + id });
        root["jobs"] = jobs;
        DisplayBundle.TryRead(Encoding.UTF8.GetBytes(root.ToJsonString()), out var bundle, out _).ShouldBe(BundleStatus.Ok);
        return bundle!;
    }

    private static (string Id, string Name)[] Children(int count) =>
        Enumerable.Range(0, count).Select(i => ("job.test_" + (char)('a' + i), "Job " + (char)('A' + i))).ToArray();

    private static SkillBook BookWith(DisplayBundle bundle, params string[] open)
    {
        var book = new SkillBook(bundle);
        book.Apply(new SkillsMessage(Start, 0, [], [], open), 0);
        return book;
    }

    // ---- the bundle ----

    [Fact]
    public void The_bundle_gives_each_job_its_icon_key_and_the_jobs_that_follow_it_in_its_own_order()
    {
        var bundle = ClientBundleFixture.Bundle();
        var listed = JsonNode.Parse(SampleBytes)!["jobs"]!.AsArray();
        var start = listed.Select(j => j!["id"]!.GetValue<string>()).Single(id => bundle.Job(id)!.Parent is null);
        var expected = listed.Where(j => j!["parent"]?.GetValue<string>() == start).Select(j => j!["id"]!.GetValue<string>()).ToList();
        expected.Count.ShouldBeGreaterThan(4);   // the fixed row of four buttons hid the rest (T-1011)
        bundle.ChildJobs(start).Select(j => j.Id).ShouldBe(expected);
        foreach (var job in bundle.ChildJobs(start)) job.Icon.ShouldBe(listed.Single(j => j!["id"]!.GetValue<string>() == job.Id)!["icon"]!.GetValue<string>());
        bundle.ChildJobs(expected[0]).ShouldBeEmpty();
        bundle.ChildJobs(null).ShouldBeEmpty();
        bundle.ChildJobs("job.nowhere").ShouldBeEmpty();
    }

    [Fact]
    public void A_new_character_of_the_sample_content_sees_every_following_job_listed_and_none_open()
    {
        var bundle = ClientBundleFixture.Bundle();
        var start = bundle.JobIds.Single(id => bundle.Job(id)!.Parent is null);
        var book = new SkillBook(bundle);
        book.Apply(new SkillsMessage(start, 0, [], [], []), 0);
        book.JobList.Select(c => c.JobId).ShouldBe(bundle.ChildJobs(start).Select(j => j.Id));
        book.JobList.ShouldAllBe(c => c.State == JobChoiceState.Closed && c.Name.Length > 0 && c.Description != null && c.Icon != null);
        JobChoices.OpenCount(book.JobList).ShouldBe(0);
    }

    // ---- the list ----

    [Fact]
    public void Open_jobs_come_first_then_the_others_and_each_group_keeps_the_bundles_order()
    {
        var book = BookWith(BundleWith(Children(5)), "job.test_d", "job.test_b");   // the server's own order does not matter
        book.JobList.Select(c => (c.JobId, c.State)).ShouldBe(
        [
            ("job.test_b", JobChoiceState.Open), ("job.test_d", JobChoiceState.Open),
            ("job.test_a", JobChoiceState.Closed), ("job.test_c", JobChoiceState.Closed), ("job.test_e", JobChoiceState.Closed),
        ]);
        JobChoices.OpenCount(book.JobList).ShouldBe(2);
        var row = book.JobList[0];
        (row.Name, row.Description, row.Icon).ShouldBe(("Job B", "About Job B.", "icon.job.test_b"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(13)]
    [InlineData(40)]
    public void The_list_has_a_row_for_every_job_however_many_there_are(int count)
    {
        var children = Children(count);
        var none = BookWith(BundleWith(children));
        none.JobList.Count.ShouldBe(count);
        none.JobList.ShouldAllBe(c => c.State == JobChoiceState.Closed);

        var all = BookWith(BundleWith(children), children.Select(c => c.Id).Reverse().ToArray());
        all.JobList.Select(c => c.JobId).ShouldBe(children.Select(c => c.Id));
        all.JobList.ShouldAllBe(c => c.State == JobChoiceState.Open);
        JobChoices.OpenCount(all.JobList).ShouldBe(count);
        all.ChangeableJobs.Count.ShouldBe(count);
    }

    [Fact]
    public void A_job_that_leads_nowhere_has_an_empty_list()
    {
        var bundle = BundleWith(Children(3));
        var book = new SkillBook(bundle);
        book.JobList.ShouldBeEmpty();   // before the server's first list
        book.Apply(new SkillsMessage("job.test_b", 0, [], [], []), 0);
        book.JobList.ShouldBeEmpty();
    }

    [Fact]
    public void A_job_the_server_opens_is_offered_even_when_the_bundle_does_not_list_it_under_the_current_job()
    {
        var book = BookWith(BundleWith(Children(2)), "job.unknown_to_bundle", "job.test_b", Start);
        book.JobList.Select(c => (c.JobId, c.Name, c.State)).ShouldBe(
        [
            ("job.test_b", "Job B", JobChoiceState.Open),
            ("job.unknown_to_bundle", "job.unknown_to_bundle", JobChoiceState.Open),   // no name in the bundle: the id, as everywhere else
            (Start, "Starter", JobChoiceState.Open),
            ("job.test_a", "Job A", JobChoiceState.Closed),
        ]);
        book.JobList[1].Description.ShouldBeNull();
        book.JobList[1].Icon.ShouldBeNull();
    }

    [Fact]
    public void The_list_follows_the_servers_message_and_its_version_never_moves_for_a_cooldown()
    {
        var bundle = BundleWith(Children(3));
        var book = BookWith(bundle);
        var version = book.JobListVersion;
        book.ApplyCooldown(new CooldownMessage("skill.second_wind", 3000), 0);
        book.Update(1);
        book.Update(2);
        book.JobListVersion.ShouldBe(version);   // the book's Version moves every cooldown frame; the job rows must not redraw then

        book.Apply(new SkillsMessage(Start, 0, [], [], ["job.test_c"]), 3);
        book.JobListVersion.ShouldBeGreaterThan(version);
        book.JobList[0].ShouldBe(new JobChoice("job.test_c", "Job C", "About Job C.", "icon.job.test_c", JobChoiceState.Open));

        book.Apply(new SkillsMessage("job.test_c", 0, [], [], []), 4);   // the change happened: the new job leads nowhere
        book.JobList.ShouldBeEmpty();
        book.Reset();
        book.JobList.ShouldBeEmpty();
    }

    // ---- the words ----

    [Fact]
    public void A_row_says_its_state_in_words_and_keeps_a_long_name_whole()
    {
        var book = BookWith(BundleWith((Id: "job.test_long", Name: LongName), (Id: "job.test_short", Name: "QA")), "job.test_long");
        var open = book.JobList[0];
        var closed = book.JobList[1];
        var openRow = UiText.JobRow(open.Name, true, open.Description, selected: false);
        var closedRow = UiText.JobRow(closed.Name, false, closed.Description, selected: false);
        openRow.ShouldBe(LongName + "   (" + UiText.JobOpen + ")\nAbout " + LongName + ".");   // nothing cut: the row's button wraps it
        closedRow.ShouldBe("QA   (" + UiText.JobClosed + ")\nAbout QA.");
        UiText.JobOpen.ShouldNotBe(UiText.JobClosed);   // the state is told in words, never by the row's tint alone
        UiText.JobRow("QA", true, null, selected: true).ShouldBe(UiText.Chosen("QA") + "   (" + UiText.JobOpen + ")");   // the selected row is marked in words too
        UiText.JobRow("QA", false, string.Empty, selected: false).ShouldNotContain("\n");
        UiText.JobsOpen(13).ShouldBe("Jobs open: 13");
    }

    [Fact]
    public void The_question_names_the_job_and_the_one_left_and_the_hints_name_the_job()
    {
        var question = UiText.ChangeJobQuestion(LongName, "Trainee");
        question.ShouldContain(LongName);
        question.ShouldContain("Trainee");
        UiText.JobOffer(LongName).ShouldContain(LongName);
        UiText.JobOffer(LongName).ShouldContain(UiText.ChangeJob);
        UiText.JobUnavailable(LongName).ShouldContain(LongName);
        UiText.JobUnavailable(LongName).ShouldNotContain("level");   // the client is not told what is missing, so it does not guess
    }

    // ---- the confirmation step ----

    [Fact]
    public void A_job_change_takes_a_selection_a_request_and_a_confirmation()
    {
        var list = BookWith(BundleWith(Children(3)), "job.test_b").JobList;
        var prompt = new JobChangePrompt();
        prompt.Step(list).ShouldBe(JobPromptStep.None);
        prompt.Ask(list).ShouldBeFalse();   // nothing selected
        prompt.Confirm(list).ShouldBeNull();

        prompt.Select("job.test_b");
        prompt.Step(list).ShouldBe(JobPromptStep.Offer);
        prompt.Confirm(list).ShouldBeNull();   // never on one tap: the question was not asked yet
        prompt.Ask(list).ShouldBeTrue();
        prompt.Step(list).ShouldBe(JobPromptStep.Confirm);
        prompt.Ask(list).ShouldBeFalse();   // already asking

        prompt.Cancel();
        (prompt.Step(list), prompt.Selected).ShouldBe((JobPromptStep.Offer, "job.test_b"));
        prompt.Confirm(list).ShouldBeNull();   // cancelled: nothing to confirm

        prompt.Ask(list).ShouldBeTrue();
        prompt.Confirm(list).ShouldBe("job.test_b");
        prompt.Step(list).ShouldBe(JobPromptStep.Offer);   // the question closes; the server's new list decides what shows next
        prompt.Confirm(list).ShouldBeNull();   // a second press sends nothing more
    }

    [Fact]
    public void A_closed_job_can_be_selected_but_never_asked_for()
    {
        var list = BookWith(BundleWith(Children(3)), "job.test_b").JobList;
        var prompt = new JobChangePrompt();
        prompt.Select("job.test_a");
        prompt.Step(list).ShouldBe(JobPromptStep.Unavailable);
        prompt.Ask(list).ShouldBeFalse();
        prompt.Confirming.ShouldBeFalse();
        prompt.Confirm(list).ShouldBeNull();
    }

    [Fact]
    public void Another_tap_ends_a_question_and_a_tap_on_the_selected_row_clears_it()
    {
        var list = BookWith(BundleWith(Children(3)), "job.test_b", "job.test_c").JobList;
        var prompt = new JobChangePrompt();
        prompt.Select("job.test_b");
        prompt.Ask(list);
        prompt.Select("job.test_c");   // another row while the question shows: the question was about the other job
        (prompt.Selected, prompt.Step(list)).ShouldBe(("job.test_c", JobPromptStep.Offer));
        prompt.Confirm(list).ShouldBeNull();

        prompt.Ask(list);
        prompt.Select("job.test_c");   // the selected row again
        (prompt.Selected, prompt.Confirming, prompt.Step(list)).ShouldBe((null, false, JobPromptStep.None));

        prompt.Select("job.test_b");
        prompt.Ask(list);
        prompt.Clear();   // the panel was opened again, or a skill was selected
        (prompt.Selected, prompt.Confirming).ShouldBe((null, false));
    }

    [Fact]
    public void The_prompt_follows_the_list_when_the_server_changes_it()
    {
        var bundle = BundleWith(Children(3));
        var book = BookWith(bundle, "job.test_b");
        var prompt = new JobChangePrompt();
        prompt.Select("job.test_b");
        prompt.Ask(book.JobList);

        book.Apply(new SkillsMessage(Start, 0, [], [], []), 1);   // the server closed it while the question showed
        prompt.Sync(book.JobList);
        (prompt.Selected, prompt.Confirming, prompt.Step(book.JobList)).ShouldBe(("job.test_b", false, JobPromptStep.Unavailable));
        prompt.Confirm(book.JobList).ShouldBeNull();

        book.Apply(new SkillsMessage(Start, 0, [], [], ["job.test_b"]), 2);
        prompt.Sync(book.JobList);
        prompt.Ask(book.JobList).ShouldBeTrue();
        book.Apply(new SkillsMessage("job.test_b", 0, [], [], []), 3);   // the change happened: the job left the list
        prompt.Sync(book.JobList);
        (prompt.Selected, prompt.Confirming, prompt.Step(book.JobList)).ShouldBe((null, false, JobPromptStep.None));
    }

    [Fact]
    public void A_confirmation_for_a_job_that_closed_meanwhile_gives_nothing_to_send()
    {
        var bundle = BundleWith(Children(2));
        var book = BookWith(bundle, "job.test_a");
        var prompt = new JobChangePrompt();
        prompt.Select("job.test_a");
        prompt.Ask(book.JobList);
        book.Apply(new SkillsMessage(Start, 0, [], [], []), 1);
        prompt.Confirm(book.JobList).ShouldBeNull();   // even before the panel's next refresh
        prompt.Confirming.ShouldBeFalse();
    }

    [Fact]
    public void The_prompts_version_moves_only_when_something_changed()
    {
        var list = BookWith(BundleWith(Children(2)), "job.test_a").JobList;
        var prompt = new JobChangePrompt();
        var version = prompt.Version;
        prompt.Clear();
        prompt.Cancel();
        prompt.Sync(list);
        prompt.Ask(list);
        prompt.Confirm(list);
        prompt.Version.ShouldBe(version);   // nothing selected: nothing to redraw

        prompt.Select("job.test_a");
        prompt.Version.ShouldBeGreaterThan(version);
        version = prompt.Version;
        prompt.Sync(list);
        prompt.Cancel();
        prompt.Version.ShouldBe(version);
        prompt.Ask(list);
        prompt.Version.ShouldBeGreaterThan(version);
    }

    // ---- what goes out ----

    [Fact]
    public void Only_the_confirmation_sends_change_job_and_it_names_the_selected_job()
    {
        var bundle = BundleWith(Children(13));
        var socket = new Socket();
        var session = new ClientSession(new ClientConfig { AllowCleartext = true }, bundle, socket, new Pcg32Random(1));
        session.Login("Ada", 0);
        socket.Events.Enqueue(new SocketEvent(SocketEventKind.Opened));
        socket.Events.Enqueue(new SocketEvent(SocketEventKind.Message, new WelcomeMessage(1, 1, "map.starter_meadow", 10, null, "token")));
        socket.Events.Enqueue(new SocketEvent(SocketEventKind.Message, new SkillsMessage(Start, 0, [], [], Children(13).Select(c => c.Id).ToList())));
        session.Update(0, 0);
        socket.Sent.Clear();

        var list = session.Skills.JobList;
        list.Count.ShouldBe(13);
        var last = list[^1].JobId;   // the thirteenth job is as reachable as the first
        var prompt = new JobChangePrompt();
        void Press()
        {
            if (prompt.Confirm(list) is { } job) session.ChangeJob(job);   // what the panel's confirmation button does
        }

        prompt.Select(last);
        Press();
        prompt.Ask(list);
        prompt.Cancel();
        Press();
        socket.Sent.ShouldBeEmpty();

        prompt.Ask(list);
        Press();
        Press();
        socket.Sent.Single().ShouldBe("{\"type\":\"change_job\",\"job\":\"" + last + "\"}");
    }
}
