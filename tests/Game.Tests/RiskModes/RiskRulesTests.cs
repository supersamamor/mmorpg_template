using Game.Content.Loading;
using Game.Content.Validation;
using Game.Content.Validation.Rules;
using Game.Server.World.RiskModes;
using Game.Shared.Definitions;
using Game.Shared.RiskModes;
using Game.Shared.Vocabulary;
using Game.Tests.World;

namespace Game.Tests.RiskModes;

/// <summary>The pure rules of risk modes (T-1023), the sample content's Overtime, and what the loader and the validator refuse.</summary>
public sealed class RiskRulesTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "t1023_" + Guid.NewGuid().ToString("N"));
    private static readonly IValidationRule[] Rules = [new RiskModeRule(), new ReferenceRule()];
    private const string File = "risk_modes/overtime.yaml";

    public void Dispose()
    {
        if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
    }

    internal static RiskModeDef Mode(string id = "risk_mode.test", string? status = "status.burnout", int interval = 60, int slots = 3, int cooldown = 30,
        params (string Kind, int Percent)[] bonuses) => new()
    {
        Id = id,
        Name = "Test",
        Description = "More.",
        RiskText = "You may lose it.",
        PouchName = "Pouch",
        Bonuses = bonuses.Select(b => new LiveEventBonusDef { Kind = b.Kind, Percent = b.Percent }).ToArray(),
        StatusId = status,
        StatusIntervalSeconds = status is null ? 0 : interval,
        PouchSlots = slots,
        ToggleCooldownSeconds = cooldown,
    };

    private static string[] Paths(RiskModeDef def) => RiskRules.Problems(def).Select(p => p.Path).ToArray();

    // ---- the definition ---------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_complete_mode_has_no_problem_and_one_without_a_status_needs_no_interval()
    {
        Paths(Mode(bonuses: [(BonusKinds.DropRate, 50), (BonusKinds.Exp, 10), (BonusKinds.JobExp, 10)])).ShouldBeEmpty();
        Paths(Mode(status: null)).ShouldBeEmpty();
    }

    [Fact]
    public void Each_missing_text_and_each_number_out_of_range_is_named()
    {
        Paths(Mode() with { Name = " " }).ShouldBe(["name"]);
        Paths(Mode() with { Description = "" }).ShouldBe(["description"]);
        Paths(Mode() with { RiskText = "" }).ShouldBe(["risk_text"]);
        Paths(Mode() with { PouchName = "" }).ShouldBe(["pouch_name"]);
        Paths(Mode(interval: 0)).ShouldBe(["status_interval_seconds"]);
        Paths(Mode(interval: RiskRules.MaxIntervalSeconds + 1)).ShouldBe(["status_interval_seconds"]);
        Paths(Mode(status: null) with { StatusIntervalSeconds = 5 }).ShouldBe(["status_interval_seconds"]);
        Paths(Mode(slots: 0)).ShouldBe(["pouch_slots"]);
        Paths(Mode(slots: RiskRules.MaxPouchSlots + 1)).ShouldBe(["pouch_slots"]);
        Paths(Mode(cooldown: -1)).ShouldBe(["toggle_cooldown_seconds"]);
        Paths(Mode(cooldown: RiskRules.MaxCooldownSeconds + 1)).ShouldBe(["toggle_cooldown_seconds"]);
    }

    [Fact]
    public void A_bonus_must_be_a_kind_a_character_carries_on_a_kill_once_and_in_range()
    {
        Paths(Mode(bonuses: [("loot", 10)])).ShouldBe(["bonuses[0].kind"]);
        Paths(Mode(bonuses: [(BonusKinds.DropRate, 10), (BonusKinds.DropRate, 20)])).ShouldBe(["bonuses[1].kind"]);
        Paths(Mode(bonuses: [(BonusKinds.DropRate, 0)])).ShouldBe(["bonuses[0].percent"]);
        Paths(Mode(bonuses: [(BonusKinds.DropRate, 1001)])).ShouldBe(["bonuses[0].percent"]);
        // Currency is never pouched (monsters drop none), so a mode could not put it at risk; affinity is a bond's.
        RiskRules.Problems(Mode(bonuses: [(BonusKinds.Currency, 10)])).ShouldHaveSingleItem().Message.ShouldContain("cannot give 'currency'");
        Paths(Mode(bonuses: [(BonusKinds.Affinity, 10)])).ShouldBe(["bonuses[0].kind"]);
        (RiskRules.MayGive(BonusKinds.Exp), RiskRules.MayGive(BonusKinds.JobExp), RiskRules.MayGive(BonusKinds.DropRate)).ShouldBe((true, true, true));
    }

    // ---- the arithmetic ---------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0, 50, 100, 50)]      // alone
    [InlineData(20, 50, 100, 70)]     // with a live event
    [InlineData(70, 50, 100, 100)]    // a live event (40) and a run bonus (30) before it: cut at the cap together
    [InlineData(100, 50, 100, 100)]   // the others are at the cap already: the mode adds nothing
    [InlineData(120, 50, 100, 120)]   // never below what it had
    [InlineData(20, 0, 100, 20)]      // a kind the mode does not give
    [InlineData(0, 50, 30, 30)]       // a low cap
    public void The_modes_percent_joins_the_others_under_the_one_cap(int other, int mode, int cap, int total) =>
        RiskRules.Total(other, mode, cap).ShouldBe(total);

    [Fact]
    public void The_pouch_stacks_an_item_it_has_takes_a_new_one_while_it_has_room_and_refuses_without_changing()
    {
        var pouch = new List<PouchStack>();
        RiskRules.TryAdd(pouch, "item.a", 2, 2).ShouldBeTrue();
        RiskRules.TryAdd(pouch, "item.b", 1, 2).ShouldBeTrue();
        RiskRules.TryAdd(pouch, "item.a", 5, 2).ShouldBeTrue("a stack it has needs no slot");
        RiskRules.TryAdd(pouch, "item.c", 1, 2).ShouldBeFalse("both slots are used");
        RiskRules.TryAdd(pouch, "item.a", 0, 2).ShouldBeFalse();
        RiskRules.TryAdd(pouch, "", 1, 2).ShouldBeFalse();
        RiskRules.TryAdd(pouch, "item.a", int.MaxValue, 2).ShouldBeFalse("it would pass the number range");
        pouch.Select(p => (p.ItemId, p.Quantity)).ShouldBe([("item.a", 7), ("item.b", 1)]);
    }

    // ---- the sample content -----------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Overtime_gives_half_more_drops_stacks_burnout_every_minute_and_has_a_pouch()
    {
        var content = TestGrids.SampleContent;
        var overtime = content.RiskModes.All.ShouldHaveSingleItem();
        (overtime.Id, overtime.Name, overtime.PouchName).ShouldBe(("risk_mode.overtime", "Overtime", "Unbanked OT loot"));
        overtime.Bonuses.Select(b => (b.Kind, b.Percent)).ShouldBe([(BonusKinds.DropRate, 50)]);
        (overtime.StatusId, overtime.StatusIntervalSeconds, overtime.PouchSlots, overtime.ToggleCooldownSeconds).ShouldBe(("status.burnout", 60, 20, 30));
        RiskRules.Problems(overtime).ShouldBeEmpty();
        // ADR-005 point 6: the names within 24 characters, the description within a quest description's 66.
        overtime.Name.Length.ShouldBeLessThanOrEqualTo(24);
        overtime.PouchName.Length.ShouldBeLessThanOrEqualTo(24);
        overtime.Description.Length.ShouldBeLessThanOrEqualTo(66);

        var burnout = content.Statuses.Get("status.burnout");
        (burnout.Name, burnout.Debuff, burnout.MaxStacks, burnout.TickIntervalMs).ShouldBe(("Burnout", true, 10, 0));
        burnout.Description!.Length.ShouldBeLessThanOrEqualTo(68);
        burnout.OnApply.OfType<ModifyStatEffect>().Select(m => (m.Modifier.Stat, m.Modifier.Op)).ShouldBe([("atk", ModifierOp.Percent), ("matk", ModifierOp.Percent), ("def", ModifierOp.Percent)]);
        // Rest is the only cure: no cleanse of the content names its tag.
        var cleansed = content.Skills.All.SelectMany(s => s.Effects).Concat(content.Items.All.SelectMany(i => i.Consumable?.Effects ?? [])).OfType<RemoveStatusEffect>().SelectMany(r => r.Tags);
        cleansed.ShouldNotContain(t => burnout.Tags.Contains(t));

        var built = RiskContent.From(content);
        var mode = built.Find("risk_mode.overtime").ShouldNotBeNull();
        (mode.Percent(BonusKinds.DropRate), mode.Percent(BonusKinds.Exp), mode.Cap, mode.MaxStacks, mode.IntervalMs, mode.CooldownMs).ShouldBe((50, 0, 100, 10, 60_000, 30_000));
        (built.MostSlots, built.Find("risk_mode.none"), built.Find(null)).ShouldBe((20, null, null));
    }

    [Fact]
    public void The_client_bundle_has_the_status_to_show_and_nothing_of_the_mode()
    {
        var bundle = System.Text.Encoding.UTF8.GetString(Game.Content.ClientExport.ClientBundleExporter.Export(TestGrids.SampleContent).FileBytes);
        bundle.ShouldContain("status.burnout");
        bundle.ShouldNotContain("risk_mode.");
        bundle.ShouldNotContain("Unbanked OT loot");
    }

    // ---- what the loader and the validator refuse -------------------------------------------------------------------------------------------------

    private void CopyContent()
    {
        var from = Path.Combine(TestGrids.RepoRoot(), "content");
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(_temp, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            System.IO.File.Copy(file, target);
        }
    }

    private void Edit(string from, string to)
    {
        var path = Path.Combine(_temp, File);
        var text = System.IO.File.ReadAllText(path).Replace("\r\n", "\n");
        text.ShouldContain(from, customMessage: $"test setup: '{from}' not found in {File}");
        var index = text.IndexOf(from, StringComparison.Ordinal);
        System.IO.File.WriteAllText(path, text[..index] + to + text[(index + from.Length)..]);
    }

    private List<ValidationIssue> Errors()
    {
        var load = ContentLoader.Load(_temp);
        load.Errors.ShouldBeEmpty("test setup: the edit must still load: " + string.Join("\n", load.Errors));
        return ContentValidator.Validate(load.Database!, _temp, new HashSet<string>(), Rules).Issues.Where(i => i.Severity == ValidationSeverity.Error).ToList();
    }

    [Theory]
    [InlineData("status_id: status.burnout", "status_id: status.nowhere", ValidationCodes.RefMissing, "status_id")]
    [InlineData("kind: drop_rate, percent: 50", "kind: currency, percent: 50", ValidationCodes.RiskModeInvalid, "bonuses[0].kind")]
    [InlineData("kind: drop_rate, percent: 50", "kind: drop_rate, percent: 0", ValidationCodes.RiskModeInvalid, "bonuses[0].percent")]
    [InlineData("status_interval_seconds: 60", "status_interval_seconds: 0", ValidationCodes.RiskModeInvalid, "status_interval_seconds")]
    [InlineData("pouch_slots: 20", "pouch_slots: 0", ValidationCodes.RiskModeInvalid, "pouch_slots")]
    [InlineData("toggle_cooldown_seconds: 30", "toggle_cooldown_seconds: -5", ValidationCodes.RiskModeInvalid, "toggle_cooldown_seconds")]
    [InlineData("name: Overtime", "name: \"\"", ValidationCodes.RiskModeInvalid, "name")]
    public void A_bad_mode_is_an_error_with_its_file_and_path(string from, string to, string code, string path)
    {
        CopyContent();
        Edit(from, to);

        var error = Errors().ShouldHaveSingleItem();
        error.Path.ShouldBe(path);
        error.Code.ShouldBe(code);
        error.File.Replace('\\', '/').ShouldEndWith(File);
    }

    [Fact]
    public void A_misspelt_field_and_an_id_of_another_namespace_do_not_load()
    {
        CopyContent();
        Edit("pouch_slots: 20", "pouch_slot: 20");
        ContentLoader.Load(_temp).Errors.ShouldContain(e => e.File.Replace('\\', '/').EndsWith(File, StringComparison.Ordinal));

        Edit("pouch_slot: 20", "pouch_slots: 20");
        Edit("id: risk_mode.overtime", "id: event.overtime");
        ContentLoader.Load(_temp).Errors.ShouldContain(e => e.File.Replace('\\', '/').EndsWith(File, StringComparison.Ordinal));
    }
}
