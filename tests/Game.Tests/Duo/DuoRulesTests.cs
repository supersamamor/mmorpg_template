using Game.Server.World.Duo;
using Game.Shared.Definitions;
using Game.Shared.Duo;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Tests.Duo;

/// <summary>The duo numbers the duo tests run on: small, so a test reaches a level, the cap and a cooldown in a few steps. The status and the skill are the sample content's.</summary>
public static class DuoTestKit
{
    public const string Tandem = "status.duo_tandem";
    public const string ReviveSkill = "skill.duo_revive";

    private static DuoOptionDef Option(string id, string name) => new() { Id = id, Name = name };

    public static readonly DuoBalanceDef Rules = new()
    {
        Playstyles = [Option("playstyle.chill", "Chill"), Option("playstyle.grind", "Grind")],
        Shifts = [Option("shift.day", "Day"), Option("shift.night", "Night")],
        Voices = [Option("voice.yes", "Yes"), Option("voice.no", "No")],
        Tags = [Option("dept.a", "A"), Option("dept.b", "B"), Option("dept.c", "C")],
        MaxTags = 2,
        AskTimeoutMs = 30_000,
        RebondCooldownMs = 60_000,
        Range = 5,
        DiscoverPageSize = 2,
        Affinity = new DuoAffinityDef { PerKill = 2, CheckIn = 10, DailyCap = 15 },
        Levels =
        [
            new DuoLevelDef { Affinity = 0, Name = "One" }, new DuoLevelDef { Affinity = 10, Name = "Two" }, new DuoLevelDef { Affinity = 30, Name = "Three" },
            new DuoLevelDef { Affinity = 40, Name = "Four" },
        ],
        ExpStatus = new DuoStatusUnlockDef { Level = 2, StatusId = Tandem },
        Teleport = new DuoTeleportDef { Level = 3, Name = "Ride", CooldownMs = 5_000 },
        Revive = new DuoReviveDef { Level = 4, SkillId = ReviveSkill, CooldownMs = 7_000 },
    };

    /// <summary>The rules as the server reads them: the names of the sample's status and skill, and the skill's range (3 cells).</summary>
    public static readonly DuoContent Content = new(Rules, "Tandem", "Duo Revive", 3);

    public static DuoCardRecord Card(string? playstyle = null, string? shift = null, string? voice = null, bool looking = false, params string[] tags) =>
        new(playstyle, shift, voice, tags, looking);
}

/// <summary>
/// T-1019's pure rules: what the <c>duo</c> section must hold, what a profile card may say (an unknown option is refused), levels and unlocks, and how points become
/// affinity under the daily cap, the game day and a live event's bonus.
/// </summary>
public sealed class DuoRulesTests
{
    private static readonly DuoBalanceDef Rules = DuoTestKit.Rules;

    private static string[] Paths(DuoBalanceDef duo) => DuoRules.Problems(duo).Select(p => p.Path).ToArray();

    // ---- the section ----

    [Fact]
    public void The_test_rules_the_empty_section_and_the_sample_content_have_no_problem()
    {
        Paths(Rules).ShouldBeEmpty();
        Paths(new DuoBalanceDef()).ShouldBeEmpty("a content set without a duo section runs: nothing unlocks, a bond stays level 1");
        Paths(World.TestGrids.SampleContent.Balance.Duo).ShouldBeEmpty();
    }

    [Fact]
    public void Each_bad_number_and_each_bad_option_is_named_by_its_path()
    {
        Paths(Rules with { MaxTags = -1 }).ShouldBe(["duo.max_tags"]);
        Paths(Rules with { AskTimeoutMs = 0 }).ShouldBe(["duo.ask_timeout_ms"]);
        Paths(Rules with { RebondCooldownMs = -1 }).ShouldBe(["duo.rebond_cooldown_ms"]);
        Paths(Rules with { Range = -1 }).ShouldBe(["duo.range"]);
        Paths(Rules with { DiscoverPageSize = 0 }).ShouldBe(["duo.discover_page_size"]);
        Paths(Rules with { DiscoverPageSize = 21 }).ShouldBe(["duo.discover_page_size"]);
        Paths(Rules with { Affinity = new DuoAffinityDef { PerKill = -1, CheckIn = -1, DailyCap = 0 } }).ShouldBe(["duo.affinity.per_kill", "duo.affinity.check_in", "duo.affinity.daily_cap"]);
        Paths(Rules with { Playstyles = [new DuoOptionDef { Id = "shift.day", Name = "Day" }] }).ShouldBe(["duo.playstyles[0].id"], "an option of another list's prefix");
        Paths(Rules with { Tags = [new DuoOptionDef { Id = "dept.A b", Name = "A" }] }).ShouldBe(["duo.tags[0].id"], "only lower-case letters, digits and underscores");
        Paths(Rules with { Voices = [new DuoOptionDef { Id = "voice.yes", Name = "Yes" }, new DuoOptionDef { Id = "voice.yes", Name = "Again" }] }).ShouldBe(["duo.voices[1].id"]);
        Paths(Rules with { Shifts = [new DuoOptionDef { Id = "shift.day", Name = "" }] }).ShouldBe(["duo.shifts[0].name"]);
        Paths(Rules with { Shifts = [new DuoOptionDef { Id = "shift.day", Name = new string('x', DuoRules.MaxNameLength + 1) }] }).ShouldBe(["duo.shifts[0].name"]);
    }

    [Fact]
    public void Levels_start_at_zero_and_rise_and_an_unlock_names_a_level_there_is()
    {
        Paths(Rules with { Levels = [new DuoLevelDef { Affinity = 5, Name = "One" }] }).ShouldContain("duo.levels[0].affinity");
        Paths(Rules with { Levels = [new DuoLevelDef { Affinity = 0, Name = "One" }, new DuoLevelDef { Affinity = 0, Name = "Two" }], ExpStatus = null, Teleport = null, Revive = null })
            .ShouldBe(["duo.levels[1].affinity"]);
        Paths(Rules with { Levels = [new DuoLevelDef { Affinity = 0, Name = "" }], ExpStatus = null, Teleport = null, Revive = null }).ShouldBe(["duo.levels[0].name"]);
        Paths(Rules with { ExpStatus = new DuoStatusUnlockDef { Level = 5, StatusId = DuoTestKit.Tandem } }).ShouldBe(["duo.exp_status.level"]);
        Paths(Rules with { Teleport = new DuoTeleportDef { Level = 0, Name = "", CooldownMs = -1 } }).ShouldBe(["duo.teleport.level", "duo.teleport.name", "duo.teleport.cooldown_ms"]);
        Paths(Rules with { Revive = new DuoReviveDef { Level = 9, SkillId = DuoTestKit.ReviveSkill, CooldownMs = -1 } }).ShouldBe(["duo.revive.level", "duo.revive.cooldown_ms"]);
    }

    // ---- the card ----

    [Fact]
    public void A_card_of_listed_options_is_accepted_and_one_may_say_nothing()
    {
        DuoRules.CheckCard(Rules, DuoTestKit.Card("playstyle.grind", "shift.night", "voice.no", true, "dept.a", "dept.c")).ShouldBeNull();
        DuoRules.CheckCard(Rules, DuoRules.EmptyCard).ShouldBeNull();
    }

    [Theory]
    [InlineData("playstyle.nope", null, null)]      // an option the content does not list
    [InlineData("shift.day", null, null)]           // a real option, of another field
    [InlineData(null, "call me on 0917 555", null)] // free text: there is no field that takes it
    [InlineData(null, null, "voice.sometimes")]
    public void A_card_with_an_unknown_option_is_refused(string? playstyle, string? shift, string? voice) =>
        DuoRules.CheckCard(Rules, DuoTestKit.Card(playstyle, shift, voice)).ShouldBe(DuoReasons.InvalidCard);

    [Fact]
    public void Tags_are_listed_ones_each_once_and_no_more_than_the_card_holds()
    {
        DuoRules.CheckCard(Rules, DuoTestKit.Card(tags: ["dept.zzz"])).ShouldBe(DuoReasons.InvalidCard);
        DuoRules.CheckCard(Rules, DuoTestKit.Card(tags: ["dept.a", "dept.a"])).ShouldBe(DuoReasons.InvalidCard);
        DuoRules.CheckCard(Rules, DuoTestKit.Card(tags: ["dept.a", "dept.b", "dept.c"])).ShouldBe(DuoReasons.InvalidCard, "max_tags is 2");
        DuoRules.CheckCard(Rules, new DuoCardRecord(null, null, null, null!, false)).ShouldBe(DuoReasons.InvalidCard);
        DuoRules.CheckCard(Rules, null).ShouldBe(DuoReasons.InvalidCard);
    }

    [Fact]
    public void A_stored_card_outlives_a_content_change_without_the_options_that_went()
    {
        var stored = DuoTestKit.Card("playstyle.retired", "shift.night", "voice.gone", true, "dept.c", "dept.old", "dept.a", "dept.b");
        var clean = DuoRules.Clean(Rules, stored);
        (clean.Playstyle, clean.Shift, clean.Voice, clean.Looking).ShouldBe((null, "shift.night", null, true));
        clean.Tags.ShouldBe(["dept.a", "dept.b"], "the content's order, and no more than max_tags");
        DuoRules.Clean(Rules, null).ShouldBe(DuoRules.EmptyCard);
        DuoRules.CheckCard(Rules, clean).ShouldBeNull();
    }

    // ---- levels and unlocks ----

    [Theory]
    [InlineData(0, 1)]
    [InlineData(9, 1)]
    [InlineData(10, 2)]
    [InlineData(29, 2)]
    [InlineData(30, 3)]
    [InlineData(40, 4)]
    [InlineData(4000, 4)]
    public void A_bonds_level_is_the_highest_whose_start_it_reached(long affinity, int level) => DuoRules.LevelOf(Rules, affinity).ShouldBe(level);

    [Fact]
    public void Each_unlock_opens_at_its_level_and_content_without_one_never_opens_it()
    {
        (DuoRules.Unlocked(Rules, DuoUnlocks.ExpStatus, 1), DuoRules.Unlocked(Rules, DuoUnlocks.ExpStatus, 2)).ShouldBe((false, true));
        (DuoRules.Unlocked(Rules, DuoUnlocks.Teleport, 2), DuoRules.Unlocked(Rules, DuoUnlocks.Teleport, 3)).ShouldBe((false, true));
        (DuoRules.Unlocked(Rules, DuoUnlocks.Revive, 3), DuoRules.Unlocked(Rules, DuoUnlocks.Revive, 4)).ShouldBe((false, true));
        DuoRules.Unlocked(Rules with { Teleport = null }, DuoUnlocks.Teleport, 4).ShouldBeFalse();
        DuoRules.Unlocked(Rules, "storage", 4).ShouldBeFalse("nothing else is ever unlocked: no shared storage, no gear");
        DuoRules.LevelOf(new DuoBalanceDef(), 500).ShouldBe(1);
        DuoRules.MaxAffinity(Rules).ShouldBe(40);
    }

    // ---- affinity ----

    [Fact]
    public void Points_count_up_to_the_daily_cap_and_start_again_on_another_game_day()
    {
        var state = new DuoAffinity();
        DuoRules.Earn(Rules, state, 100, 2, 0).ShouldBe(2);
        DuoRules.Earn(Rules, state, 100, 12, 0).ShouldBe(12);
        (state.Affinity, state.Day, state.DayPoints).ShouldBe((14, 100, 14));
        DuoRules.Earn(Rules, state, 100, 2, 0).ShouldBe(1, "one point of room under the cap of 15");
        DuoRules.Earn(Rules, state, 100, 2, 0).ShouldBe(0, "the day is full");
        (state.Affinity, state.DayPoints).ShouldBe((15, 15));

        DuoRules.Earn(Rules, state, 103, 2, 0).ShouldBe(2, "the daily reset, however many days passed");
        (state.Affinity, state.Day, state.DayPoints).ShouldBe((17, 103, 2));
        DuoRules.Earn(Rules, state, 103, -5, 0).ShouldBe(0);
    }

    [Fact]
    public void An_events_bonus_is_on_top_of_the_points_and_the_cap_counts_the_points()
    {
        var state = new DuoAffinity();
        DuoRules.Earn(Rules, state, 7, 2, 50).ShouldBe(3, "2 + floor(2 * 50 / 100)");
        DuoRules.Earn(Rules, state, 7, 13, 50).ShouldBe(19, "13 + floor(6.5)");
        (state.Affinity, state.DayPoints).ShouldBe((22, 15), "the day's 15 points gave 22 with the bonus on");
        DuoRules.Earn(Rules, state, 7, 2, 50).ShouldBe(0);
        DuoRules.Earn(Rules, new DuoAffinity(), 7, 2, -30).ShouldBe(2, "a bonus is never a penalty");
    }

    [Fact]
    public void Affinity_stops_at_the_last_levels_start()
    {
        var state = new DuoAffinity { Affinity = 38 };
        DuoRules.Earn(Rules, state, 1, 10, 100).ShouldBe(2);
        (state.Affinity, state.DayPoints).ShouldBe((40, 10));
        DuoRules.Earn(new DuoBalanceDef(), new DuoAffinity(), 1, 5, 0).ShouldBe(0, "without levels there is nothing to earn");
    }

    [Fact]
    public void The_check_in_counts_once_a_game_day_under_the_same_cap()
    {
        var state = new DuoAffinity();
        state.CheckInDay.ShouldBe(DuoRules.NoDay);
        DuoRules.CheckIn(Rules, state, 0, 0, out var first).ShouldBeTrue("day 0 (no calendar yet) is a day like any other: a new bond has never checked in");
        first.ShouldBe(10);
        DuoRules.CheckIn(Rules, state, 0, 0, out var again).ShouldBeFalse();
        again.ShouldBe(0);
        (state.Affinity, state.DayPoints, state.CheckInDay).ShouldBe((10, 10, 0));

        DuoRules.Earn(Rules, state, 1, 12, 0).ShouldBe(12);
        DuoRules.CheckIn(Rules, state, 1, 50, out var capped).ShouldBeTrue("the first of the new day, though only three points have room");
        capped.ShouldBe(4, "3 + floor(1.5)");
        (state.DayPoints, state.CheckInDay).ShouldBe((15, 1));
    }
}
