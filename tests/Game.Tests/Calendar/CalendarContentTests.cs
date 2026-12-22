using Game.Content.Calendar;
using Game.Content.Loading;
using Game.Content.Validation;
using Game.Content.Validation.Rules;
using Game.Shared.Calendar;
using Game.Shared.Vocabulary;
using Game.Tests.World;

namespace Game.Tests.Calendar;

/// <summary>The machine's time zone data, read once at load (T-1014). These need the platform's IANA data: tzdata on Linux, ICU on Windows.</summary>
public class TimeZoneResolverTests
{
    [Fact]
    public void Manila_is_eight_hours_ahead_with_no_change_in_our_time()
    {
        TimeZoneResolver.TryResolve("Asia/Manila", out var manila, out var error).ShouldBeTrue(error);

        manila.Id.ShouldBe("Asia/Manila");
        for (var year = 2000; year < 2200; year += 7)
        {
            manila.OffsetAt(Cal.Utc(year, 1, 15)).ShouldBe((int)(8 * Cal.Hour));
            manila.OffsetAt(Cal.Utc(year, 7, 15)).ShouldBe((int)(8 * Cal.Hour));
        }
    }

    [Fact]
    public void A_zone_with_daylight_saving_has_its_transitions_to_the_millisecond()
    {
        TimeZoneResolver.TryResolve("Europe/Berlin", out var berlin, out var error).ShouldBeTrue(error);

        // The same two instants the hand-written table of the pure tests uses.
        berlin.OffsetAt(Cal.SpringJump - 1).ShouldBe((int)Cal.Hour);
        berlin.OffsetAt(Cal.SpringJump).ShouldBe((int)(2 * Cal.Hour));
        berlin.OffsetAt(Cal.AutumnFall - 1).ShouldBe((int)(2 * Cal.Hour));
        berlin.OffsetAt(Cal.AutumnFall).ShouldBe((int)Cal.Hour);
        Enumerable.Range(0, berlin.TransitionCount).Select(berlin.TransitionAt).ShouldContain(Cal.SpringJump);
        Enumerable.Range(0, berlin.TransitionCount).Select(berlin.TransitionAt).ShouldContain(Cal.AutumnFall);
        berlin.FirstInstantAtOrAfterLocal(Cal.Utc(2026, 3, 29, 2, 30)).ShouldBe(Cal.SpringJump);
        TimeZoneResolver.TryResolve("Europe/Berlin", out var again, out _).ShouldBeTrue();
        again.ShouldBeSameAs(berlin);   // built once per id
    }

    [Fact]
    public void An_id_in_the_wrong_case_is_refused_whatever_the_platform_makes_of_it()
    {
        // Linux does not know the id; Windows knows it only once the right spelling has been looked up, and then answers with that spelling. Refused either way.
        TimeZoneResolver.TryResolve("Asia/Manila", out _, out _).ShouldBeTrue();

        TimeZoneResolver.TryResolve("asia/manila", out _, out var error).ShouldBeFalse();

        (error.Contains("must be written as 'Asia/Manila'", StringComparison.Ordinal) || error.Contains("not a time zone this machine knows", StringComparison.Ordinal)).ShouldBeTrue(error);
    }

    [Fact]
    public void UTC_needs_no_data()
    {
        TimeZoneResolver.TryResolve("UTC", out var utc, out _).ShouldBeTrue();
        utc.ShouldBeSameAs(TimeZoneTable.Utc);
    }

    [Theory]
    [InlineData("Asia/Manilla", "not a time zone this machine knows")]
    [InlineData("Singapore Standard Time", "not an IANA time zone id")]   // a Windows name: Linux content would not load it
    [InlineData("", "give a time zone")]
    [InlineData(null, "give a time zone")]
    public void An_id_that_would_not_load_everywhere_is_refused_with_the_reason(string? id, string reason)
    {
        if (id == "Singapore Standard Time" && !TimeZoneInfo.TryFindSystemTimeZoneById(id, out _)) reason = "not a time zone this machine knows";   // a system without the Windows names

        TimeZoneResolver.TryResolve(id, out _, out var error).ShouldBeFalse();

        error.ShouldContain(reason);
    }
}

/// <summary>
/// Schedules and calendar settings as content (T-1014): the sample set loads and means what the owner asked for, and each mistake is a load error with its file
/// and path. Each failing case copies the content to a temporary folder and breaks one thing with a text edit.
/// </summary>
public sealed class CalendarContentTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "t1014_" + Guid.NewGuid().ToString("N"));
    private static readonly IValidationRule[] Rules = [new CalendarRule(), new ReferenceRule()];

    public void Dispose()
    {
        if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
    }

    private void CopyContent()
    {
        var from = Path.Combine(TestGrids.RepoRoot(), "content");
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(_temp, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private void Edit(string relativeFile, string from, string to)
    {
        var path = Path.Combine(_temp, relativeFile);
        var text = File.ReadAllText(path).Replace("\r\n", "\n");
        text.ShouldContain(from, customMessage: $"test setup: '{from}' not found in {relativeFile}");
        var index = text.IndexOf(from, StringComparison.Ordinal);
        File.WriteAllText(path, text[..index] + to + text[(index + from.Length)..]);
    }

    private List<ValidationIssue> Errors()
    {
        var load = ContentLoader.Load(_temp);
        load.Errors.ShouldBeEmpty("test setup: the edit must still load: " + string.Join("\n", load.Errors));
        return ContentValidator.Validate(load.Database!, _temp, new HashSet<string>(), Rules).Issues.Where(i => i.Severity == ValidationSeverity.Error).ToList();
    }

    // ---- the sample content ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_sample_calendar_is_Manila_with_a_noon_reset_and_weeks_from_monday()
    {
        var settings = TestGrids.SampleContent.Balance.Calendar;

        (settings.Timezone, settings.DailyReset, settings.WeekStarts, settings.CheckIntervalMs).ShouldBe(("Asia/Manila", "12:00", Weekdays.Mon, 1000));
        var calendar = CalendarCompiler.Compile(TestGrids.SampleContent);
        var dec7 = CalendarMath.DayNumber(2026, 12, 7);
        calendar.GameDay(Cal.Mnl(2026, 12, 7, 11, 59, 59, 999)).ShouldBe(dec7 - 1);
        calendar.GameDay(Cal.Mnl(2026, 12, 7, 12)).ShouldBe(dec7);
        calendar.GameWeek(Cal.Mnl(2026, 12, 7, 12)).ShouldBe(calendar.GameWeek(Cal.Mnl(2026, 12, 7, 11, 59, 59, 999)) + 1);   // a Monday
        calendar.LocalAt(Cal.Utc(2026, 12, 7, 16)).Day.ShouldBe(8);
    }

    [Fact]
    public void The_sample_schedules_are_the_owners_night_lean_days_payday_and_december()
    {
        var content = TestGrids.SampleContent;
        var calendar = CalendarCompiler.Compile(content);

        content.Schedules.All.Select(s => s.Id).Order(StringComparer.Ordinal)
            .ShouldBe(["schedule.danger_days", "schedule.december", "schedule.night_shift", "schedule.payday", "schedule.takeover_bid"]);
        // T-1026: the guild war's hour: Saturday and Sunday, 8 PM to 9 PM (12 December 2026 is a Saturday).
        Enumerable.Range(7, 7).Where(d => calendar.IsActive("schedule.takeover_bid", Cal.Mnl(2026, 12, d, 20, 30))).ShouldBe([12, 13]);
        calendar.IsActive("schedule.takeover_bid", Cal.Mnl(2026, 12, 12, 19, 59, 59, 999)).ShouldBeFalse();
        calendar.IsActive("schedule.takeover_bid", Cal.Mnl(2026, 12, 12, 20)).ShouldBeTrue();
        calendar.IsActive("schedule.takeover_bid", Cal.Mnl(2026, 12, 12, 21)).ShouldBeFalse();
        content.Schedules.All.ShouldAllBe(s => !string.IsNullOrWhiteSpace(s.Name));
        // "10:00 PM-6:00 AM server time"
        calendar.IsActive("schedule.night_shift", Cal.Mnl(2026, 12, 7, 21, 59, 59, 999)).ShouldBeFalse();
        calendar.IsActive("schedule.night_shift", Cal.Mnl(2026, 12, 7, 22)).ShouldBeTrue();
        calendar.IsActive("schedule.night_shift", Cal.Mnl(2026, 12, 8, 5, 59, 59, 999)).ShouldBeTrue();
        calendar.IsActive("schedule.night_shift", Cal.Mnl(2026, 12, 8, 6)).ShouldBeFalse();
        // "12th-14th & 27th-29th of each month"
        Enumerable.Range(1, 31).Where(d => calendar.IsActive("schedule.danger_days", Cal.Mnl(2026, 12, d, 9))).ShouldBe([12, 13, 14, 27, 28, 29]);
        // "the 15th & 30th", and February's last day
        Enumerable.Range(1, 31).Where(d => calendar.IsActive("schedule.payday", Cal.Mnl(2026, 12, d, 9))).ShouldBe([15, 30]);
        Enumerable.Range(1, 28).Where(d => calendar.IsActive("schedule.payday", Cal.Mnl(2027, 2, d, 9))).ShouldBe([15, 28]);
        // December
        calendar.IsActive("schedule.december", Cal.Mnl(2026, 11, 30, 23, 59)).ShouldBeFalse();
        calendar.IsActive("schedule.december", Cal.Mnl(2026, 12, 1)).ShouldBeTrue();
        calendar.IsActive("schedule.december", Cal.Mnl(2027, 1, 1)).ShouldBeFalse();
    }

    [Fact]
    public void Nothing_of_a_schedule_is_in_the_clients_display_bundle()
    {
        var bundle = System.Text.Encoding.UTF8.GetString(Game.Content.ClientExport.ClientBundleExporter.Export(TestGrids.SampleContent).FileBytes);

        bundle.ShouldNotContain("schedule.");
        bundle.ShouldNotContain("Asia/Manila");
        foreach (var schedule in TestGrids.SampleContent.Schedules.All) bundle.ShouldNotContain(schedule.Name!);
    }

    // ---- load errors ----------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("schedules/night_shift.yaml", "from: \"22:00\"", "from: \"22h\"", "windows[0].time.from")]
    [InlineData("schedules/night_shift.yaml", "to: \"06:00\"", "to: \"24:00\"", "windows[0].time.to")]
    [InlineData("schedules/night_shift.yaml", "to: \"06:00\"", "to: \"22:00\"", "windows[0].time")]
    [InlineData("schedules/payday.yaml", "[15, 30]", "[15, 32]", "windows[0].days_of_month[1]")]
    [InlineData("schedules/payday.yaml", "[15, 30]", "[15, 15]", "windows[0].days_of_month[1]")]
    [InlineData("schedules/december.yaml", "months: [12]", "months: [13]", "windows[0].months[0]")]
    [InlineData("schedules/december.yaml", "months: [12]", "weekdays: [mon, funday]", "windows[0].weekdays[1]")]
    [InlineData("schedules/december.yaml", "months: [12]", "dates: { from: \"12-01\", to: \"12-32\" }", "windows[0].dates.to")]
    [InlineData("schedules/december.yaml", "months: [12]", "dates: { from: \"1 Dec\", to: \"12-31\" }", "windows[0].dates.from")]
    [InlineData("schedules/december.yaml", "windows:\n  - months: [12]", "windows: []", "windows")]
    [InlineData("schedules/december.yaml", "- months: [12]", "- {}", "windows[0]")]
    public void A_bad_schedule_is_a_load_error_with_its_file_and_path(string file, string from, string to, string path)
    {
        CopyContent();
        Edit(file, from, to);

        var issue = Errors().ShouldHaveSingleItem();

        (issue.Code, issue.File, issue.Path).ShouldBe((ValidationCodes.ScheduleInvalid, file, path));
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData("timezone: Asia/Manila", "timezone: Asia/Manilla", "calendar.timezone")]
    [InlineData("timezone: Asia/Manila", "timezone: asia/manila", "calendar.timezone")]
    [InlineData("timezone: Asia/Manila", "timezone: \"\"", "calendar.timezone")]
    [InlineData("daily_reset: \"12:00\"", "daily_reset: noon", "calendar.daily_reset")]
    [InlineData("daily_reset: \"12:00\"", "daily_reset: \"24:00\"", "calendar.daily_reset")]
    [InlineData("week_starts: mon", "week_starts: monday", "calendar.week_starts")]
    [InlineData("check_interval_ms: 1000", "check_interval_ms: 5", "calendar.check_interval_ms")]
    public void A_bad_calendar_setting_is_a_load_error_in_balance_yaml(string from, string to, string path)
    {
        CopyContent();
        Edit("balance.yaml", from, to);

        var issue = Errors().ShouldHaveSingleItem();

        (issue.Code, issue.File, issue.Path).ShouldBe((ValidationCodes.CalendarInvalid, "balance.yaml", path));
    }

    [Fact]
    public void A_server_does_not_build_its_content_on_a_time_zone_it_cannot_resolve()
    {
        CopyContent();
        Edit("balance.yaml", "timezone: Asia/Manila", "timezone: Mars/Olympus_Mons");
        var load = ContentLoader.Load(_temp);

        Should.Throw<ArgumentException>(() => CalendarCompiler.Compile(load.Database!)).Message.ShouldContain("calendar.timezone");
        Should.Throw<ArgumentException>(() => Game.Server.World.Reload.ServerContent.Build(load.Database!));
    }

    [Theory]
    [InlineData("windows:", "windowz:", ContentErrorCodes.UnknownKey)]
    [InlineData("id: schedule.december", "id: event.december", ContentErrorCodes.IdWrongPrefix)]
    [InlineData("- months: [12]", "- months: [12]\n    day_of_month: [1]", ContentErrorCodes.UnknownKey)]
    public void A_misspelt_field_or_a_wrong_namespace_is_refused_by_the_loader(string from, string to, string code)
    {
        CopyContent();
        Edit("schedules/december.yaml", from, to);

        var error = ContentLoader.Load(_temp).Errors.ShouldHaveSingleItem();

        (error.Code, error.File).ShouldBe((code, "schedules/december.yaml"));
    }

    [Theory]
    [InlineData("schedule_active", "schedule_id: schedule.nope")]
    [InlineData("schedule_inactive", "schedule_id: schedule.nope")]
    [InlineData("schedule_active", "schedule_id: item.gel_glob")]     // an id of another namespace is no schedule
    [InlineData("schedule_active", null)]                            // and a condition without one names nothing
    public void A_condition_on_a_schedule_that_does_not_exist_is_a_load_error(string type, string? idLine)
    {
        CopyContent();
        Edit("dialogue/guide_intro.yaml", "          - type: quest_state\n            quest_id: quest.first_hunt\n            state: available",
            "          - type: quest_state\n            quest_id: quest.first_hunt\n            state: available\n" +
            $"          - type: {type}" + (idLine is null ? "" : "\n            " + idLine));

        var issue = Errors().ShouldHaveSingleItem();

        (issue.Code, issue.File, issue.Path).ShouldBe((ValidationCodes.RefMissing, "dialogue/guide_intro.yaml", "nodes.greet.choices[0].conditions[1].schedule_id"));
        issue.Message.ShouldContain("unknown schedule");
    }

    [Fact]
    public void A_condition_on_a_schedule_that_exists_loads()
    {
        CopyContent();
        Edit("dialogue/guide_intro.yaml", "          - type: quest_state\n            quest_id: quest.first_hunt\n            state: available",
            "          - type: quest_state\n            quest_id: quest.first_hunt\n            state: available\n          - type: schedule_inactive\n            schedule_id: schedule.night_shift");

        Errors().ShouldBeEmpty();
    }
}
