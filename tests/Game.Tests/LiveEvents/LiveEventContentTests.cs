using Game.Content.Loading;
using Game.Content.Validation;
using Game.Content.Validation.Rules;
using Game.Server.World.LiveEvents;
using Game.Shared.Definitions;
using Game.Shared.LiveEvents;
using Game.Shared.Vocabulary;
using Game.Tests.World;

namespace Game.Tests.LiveEvents;

/// <summary>The live events of the sample content, and what the loader and the validator refuse (T-1015).</summary>
public sealed class LiveEventContentTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "t1015_" + Guid.NewGuid().ToString("N"));
    private static readonly IValidationRule[] Rules = [new LiveEventRule(), new ReferenceRule(), new BalanceRule()];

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
    public void The_night_differential_gives_twenty_percent_exp_job_exp_and_currency_on_the_night_shift()
    {
        var night = TestGrids.SampleContent.LiveEvents.Get("event.night_differential");

        (night.ScheduleId, night.Name).ShouldBe(("schedule.night_shift", "Night Differential"));
        night.Bonuses.Select(b => (b.Kind, b.Percent)).ShouldBe([(BonusKinds.Exp, 20), (BonusKinds.JobExp, 20), (BonusKinds.Currency, 20)]);
        night.StartAnnouncement.ShouldNotBeNullOrWhiteSpace();
        night.EndAnnouncement.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void The_side_hustle_surge_is_on_the_danger_days_and_declares_the_affinity_bonus_nothing_reads_yet()
    {
        var surge = TestGrids.SampleContent.LiveEvents.Get("event.side_hustle_surge");

        (surge.ScheduleId, surge.Name).ShouldBe(("schedule.danger_days", "Side-Hustle Surge"));
        surge.Bonuses.Select(b => (b.Kind, b.Percent)).ShouldBe([(BonusKinds.Affinity, 50)]);
    }

    [Fact]
    public void The_sample_content_has_the_two_events_a_cap_of_one_hundred_and_no_problem()
    {
        var content = TestGrids.SampleContent;

        content.LiveEvents.All.Select(e => e.Id).Order(StringComparer.Ordinal).ShouldBe(["event.night_differential", "event.pamasko_rush", "event.side_hustle_surge"]);   // T-1018: and the December horde's event, which has no bonus
        content.Balance.Events.MaxBonusPercent.ShouldBe(100);
        new BalanceDef().Events.MaxBonusPercent.ShouldBe(0, "the C# default is neutral: no bonus counts until a game says how much may");
        foreach (var liveEvent in content.LiveEvents.All)
        {
            LiveEventRules.Problems(liveEvent).ShouldBeEmpty();
            content.Schedules.TryGet(liveEvent.ScheduleId, out _).ShouldBeTrue(liveEvent.Id);
        }
        var built = LiveEventContent.From(content);
        built.Events.Select(e => e.Id).ShouldBe(["event.night_differential", "event.pamasko_rush", "event.side_hustle_surge"]);   // id order
        built.MaxBonusPercent.ShouldBe(100);
    }

    [Fact]
    public void The_event_only_content_exists_and_is_priced_so_that_no_shop_round_trip_makes_currency()
    {
        var content = TestGrids.SampleContent;

        var meal = content.Items.Get("item.tipid_meal");
        (meal.Kind, meal.BuyPrice, meal.SellPrice).ShouldBe((ItemKind.Consumable, 0L, 0L));   // no shop buys it back
        content.Shops.Get("shop.street_food").Stock.Select(s => (s.ItemId, s.Price)).ShouldBe([("item.tipid_meal", 1L)]);   // the owner's "1-Gold Tipid Meal"
        content.Shops.Get("shop.meadow_goods").Stock.ShouldNotContain(s => s.ItemId == "item.tipid_meal", "sold only by the tray that opens on the danger days");
        content.Items.Get("item.sweldo_iou").SellPrice.ShouldBe(0);   // worth nothing at a shop until Ma'am Cora honors it
        content.Items.Get("item.sweldo_envelope").SellPrice.ShouldBeGreaterThan(0);
        foreach (var id in new[] { "quest.raket_mop_shift", "quest.raket_bug_spray", "quest.raket_pigeon_patrol" })
        {
            var quest = content.Quests.Get(id);
            quest.Repeatable.ShouldBeTrue(id);
            quest.GiverNpcId.ShouldBeNull(id + ": no offer marker on days it is not offered");
            quest.Rewards.OfType<ItemReward>().ShouldContain(r => r.ItemId == "item.sweldo_iou", id);
        }
    }

    [Fact]
    public void Nothing_of_an_event_is_in_the_clients_display_bundle()
    {
        var bundle = System.Text.Encoding.UTF8.GetString(Game.Content.ClientExport.ClientBundleExporter.Export(TestGrids.SampleContent).FileBytes);

        bundle.ShouldNotContain("event.");
        foreach (var liveEvent in TestGrids.SampleContent.LiveEvents.All)
        {
            bundle.ShouldNotContain(liveEvent.Name);
            bundle.ShouldNotContain(liveEvent.StartAnnouncement!);
        }
        bundle.ShouldNotContain("max_bonus_percent");
    }

    // ---- load errors ----------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("schedule_id: schedule.night_shift", "schedule_id: schedule.nope")]
    [InlineData("schedule_id: schedule.night_shift", "schedule_id: item.gel_glob")]   // an id of another namespace is no schedule
    [InlineData("schedule_id: schedule.night_shift\n", "")]                           // and an event without one is on with nothing
    public void An_event_on_a_schedule_that_does_not_exist_is_a_load_error(string from, string to)
    {
        CopyContent();
        Edit("events/night_differential.yaml", from, to);

        var issue = Errors().ShouldHaveSingleItem();

        (issue.Code, issue.File, issue.Path).ShouldBe((ValidationCodes.RefMissing, "events/night_differential.yaml", "schedule_id"));
    }

    [Theory]
    [InlineData("kind: job_exp", "kind: gold", "bonuses[1].kind")]
    [InlineData("kind: job_exp", "kind: exp", "bonuses[1].kind")]
    [InlineData("kind: currency, percent: 20", "kind: currency, percent: 0", "bonuses[2].percent")]
    [InlineData("kind: currency, percent: 20", "kind: currency, percent: -20", "bonuses[2].percent")]
    [InlineData("kind: currency, percent: 20", "kind: currency, percent: 1001", "bonuses[2].percent")]
    [InlineData("name: Night Differential", "name: \"\"", "name")]
    [InlineData("end_announcement: The graveyard shift is over. Night Differential ends.",
        "end_announcement: The graveyard shift is over, and this sentence goes on for much longer than the announcement line can hold.", "end_announcement")]
    public void A_bad_event_is_a_load_error_with_its_file_and_path(string from, string to, string path)
    {
        CopyContent();
        Edit("events/night_differential.yaml", from, to);

        var issue = Errors().ShouldHaveSingleItem();

        (issue.Code, issue.File, issue.Path).ShouldBe((ValidationCodes.EventInvalid, "events/night_differential.yaml", path));
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData("max_bonus_percent: 100", "max_bonus_percent: -1")]
    [InlineData("max_bonus_percent: 100", "max_bonus_percent: 1001")]
    public void A_cap_out_of_range_is_a_load_error_in_balance_yaml(string from, string to)
    {
        CopyContent();
        Edit("balance.yaml", from, to);

        var issue = Errors().ShouldHaveSingleItem();

        (issue.Code, issue.File, issue.Path).ShouldBe((ValidationCodes.BalanceRange, "balance.yaml", "events.max_bonus_percent"));
    }

    [Fact]
    public void A_misspelt_field_does_not_load()
    {
        CopyContent();
        Edit("events/night_differential.yaml", "bonuses:", "bonusses:");

        ContentLoader.Load(_temp).Errors.ShouldContain(e => e.File == "events/night_differential.yaml");
    }

    [Fact]
    public void An_event_file_whose_id_is_not_an_event_id_does_not_load()
    {
        CopyContent();
        Edit("events/night_differential.yaml", "id: event.night_differential", "id: schedule.night_differential");

        ContentLoader.Load(_temp).Errors.ShouldContain(e => e.File == "events/night_differential.yaml");
    }

    [Fact]
    public void A_server_does_not_build_its_content_on_an_event_the_validator_would_refuse()
    {
        Should.Throw<ArgumentException>(() => new LiveEventContent([new LiveEventDef { Id = "event.x", ScheduleId = "schedule.x", Name = "" }], new LiveEventBalanceDef()));
        Should.Throw<ArgumentOutOfRangeException>(() => new LiveEventContent([], new LiveEventBalanceDef { MaxBonusPercent = LiveEventRules.MaxPercent + 1 }));
        LiveEventContent.None.Events.ShouldBeEmpty();
    }
}
