using Game.Content.Loading;
using Game.Content.Registry;
using Game.Content.Validation;
using Game.Content.Validation.Rules;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;
using Game.Tests.World;

namespace Game.Tests.Premium;

/// <summary>
/// T-1053 (ADR-008 R7, R8, R10, R15): the premium catalogue is an allow-list checked at load. Outfits and premium currency pass; pesos, anything that is not on the list, and every item that
/// could carry power or reach another player are load errors with the rule they break. The real content has no entry yet and validates clean.
/// </summary>
public class PremiumCatalogueTests
{
    private const string Badge = "item.premium_test_badge";

    /// <summary>An item that passes every item rule: no blocks, no price, bound, found nowhere else.</summary>
    private static readonly ItemDef CleanItem = new() { Id = Badge, Name = "Badge", Kind = ItemKind.Material, Tradeable = false, SellPrice = 0, MaxStack = 1 };

    private static PremiumEntryDef Entry(params PremiumGrantDef[] grants) => new() { Id = "premium.test", Name = "Test", Price = 100, Grants = grants };

    private static IReadOnlyList<ValidationIssue> Validate(PremiumEntryDef entry, params ItemDef[] extraItems)
    {
        var s = TestGrids.SampleContent;
        var items = new Registry<ItemDef>(s.Items.All.Concat(extraItems));
        var db = new ContentDatabase(s.Jobs, s.Skills, items, s.Monsters, s.Statuses, s.Quests, s.Npcs, s.Dialogue, s.Drops, s.Maps, s.ExpTables, s.Formulas, s.Elements, s.Balance,
            s.Appearance, null, s.Grids, s.Refine, s.Shops, s.Outfits, s.Schedules, s.LiveEvents, s.Tracks, s.RiskModes, s.Wars, new Registry<PremiumEntryDef>([entry]));
        return ContentValidator.Validate(db, Path.Combine(TestGrids.RepoRoot(), "content"), new HashSet<string>(), [new PremiumCatalogueRule(), new ReferenceRule()]).Issues
            .Where(i => i.Severity == ValidationSeverity.Error).ToList();
    }

    private static void ShouldRefuse(IReadOnlyList<ValidationIssue> issues, string path, string words) =>
        issues.ShouldContain(i => i.Code == ValidationCodes.PremiumInvalid && i.Path == path && i.Message.Contains(words, StringComparison.Ordinal), string.Join("\n", issues));

    [Fact]
    public void The_real_content_has_no_entry_yet_and_validates_clean()
    {
        TestGrids.SampleContent.Premium.All.ShouldBeEmpty();
        ContentLayout.Folders["premium"].ShouldBe(typeof(PremiumEntryDef));
    }

    [Fact]
    public void An_outfit_premium_currency_and_a_clean_item_are_allowed()
    {
        var issues = Validate(Entry(
            new PremiumGrantDef { Kind = PremiumGrantKinds.Outfit, OutfitId = "outfit.rain_cloak" },
            new PremiumGrantDef { Kind = PremiumGrantKinds.PremiumCurrency, Amount = 10 },
            new PremiumGrantDef { Kind = PremiumGrantKinds.Item, ItemId = Badge }), CleanItem);
        issues.ShouldBeEmpty(string.Join("\n", issues));
    }

    [Theory]
    [InlineData("currency")]       // pesos (R8)
    [InlineData("exp")]
    [InlineData("status")]
    [InlineData("stat_point")]
    public void A_grant_that_is_not_on_the_allow_list_is_a_load_error(string kind) =>
        ShouldRefuse(Validate(Entry(new PremiumGrantDef { Kind = kind, Amount = 5 })), "grants[0].kind", "may grant only outfit, premium_currency, item");

    [Fact]
    public void An_entry_needs_a_name_a_price_and_something_it_gives()
    {
        var issues = Validate(new PremiumEntryDef { Id = "premium.test", Name = " ", Price = 0 });
        ShouldRefuse(issues, "name", "needs a name");
        ShouldRefuse(issues, "price", "a price is 1 to");
        ShouldRefuse(issues, "grants", "grants nothing");
        ShouldRefuse(Validate(new PremiumEntryDef { Id = "premium.test", Name = "x", Price = 100_000_001, Grants = [new() { Kind = PremiumGrantKinds.PremiumCurrency, Amount = 1 }] }), "price", "a price is 1 to");
    }

    [Fact]
    public void A_grant_carries_only_its_own_field_and_names_what_exists()
    {
        var issues = Validate(Entry(
            new PremiumGrantDef { Kind = PremiumGrantKinds.Outfit },
            new PremiumGrantDef { Kind = PremiumGrantKinds.Outfit, OutfitId = "outfit.rain_cloak", Amount = 5 },
            new PremiumGrantDef { Kind = PremiumGrantKinds.PremiumCurrency, Amount = 0, ItemId = Badge },
            new PremiumGrantDef { Kind = PremiumGrantKinds.Outfit, OutfitId = "outfit.rain_cloak" },
            new PremiumGrantDef { Kind = PremiumGrantKinds.Outfit, OutfitId = "outfit.no_such_thing" }), CleanItem);
        ShouldRefuse(issues, "grants[0].outfit_id", "without naming it");
        ShouldRefuse(issues, "grants[1].amount", "has an amount on a 'outfit' grant");
        ShouldRefuse(issues, "grants[2].amount", "grants 0 premium currency");
        ShouldRefuse(issues, "grants[2].item_id", "names an item on a 'premium_currency' grant");
        ShouldRefuse(issues, "grants[3].outfit_id", "twice");
        issues.ShouldContain(i => i.Code == ValidationCodes.RefMissing && i.Path == "grants[4].outfit_id");
    }

    [Fact]
    public void An_item_with_power_or_a_road_to_another_player_is_refused_for_each_reason()
    {
        var bad = CleanItem with
        {
            Kind = ItemKind.Equip, Tradeable = true, SellPrice = 40,
            Equip = new ItemEquipDef { Slots = [EquipSlots.Body], CardSlots = 2, Refinable = true, Modifiers = [new ModifierDef { Stat = PrimaryStats.Str, Value = "5" }] },
        };
        var issues = Validate(Entry(new PremiumGrantDef { Kind = PremiumGrantKinds.Item, ItemId = Badge }), bad);
        foreach (var why in new[] { "it is equipment", "it has stat modifiers", "it has card slots", "it can be refined", "it sells for 40 pesos", "it is tradeable" })
            ShouldRefuse(issues, "grants[0].item_id", why);
    }

    [Fact]
    public void A_card_or_an_item_with_effects_is_refused()
    {
        var card = CleanItem with { Kind = ItemKind.Card, Card = new ItemCardDef { Slots = [EquipSlots.Body] } };
        ShouldRefuse(Validate(Entry(new PremiumGrantDef { Kind = PremiumGrantKinds.Item, ItemId = Badge }), card), "grants[0].item_id", "it is a card");
        var potion = CleanItem with
        {
            Kind = ItemKind.Consumable, Consumable = new ItemConsumableDef { Effects = [new HealEffect { Amount = "50" }] },
        };
        ShouldRefuse(Validate(Entry(new PremiumGrantDef { Kind = PremiumGrantKinds.Item, ItemId = Badge }), potion), "grants[0].item_id", "it has effects");
    }

    [Fact]
    public void An_item_that_drops_is_asked_for_or_is_sold_in_a_shop_is_refused()
    {
        var s = TestGrids.SampleContent;
        var dropped = s.Drops.All.SelectMany(d => d.Entries).First().ItemId;
        var shopped = s.Shops.All.SelectMany(d => d.Stock).First().ItemId;
        var asked = s.Quests.All.First(q => q.Id == "quest.req_safety_goggles").Steps[0].Objectives.OfType<CollectObjective>().First().ItemId;
        foreach (var (item, where) in new[] { (dropped, "drop."), (shopped, "shop."), (asked, "quest.req_safety_goggles") })
        {
            var issues = Validate(Entry(new PremiumGrantDef { Kind = PremiumGrantKinds.Item, ItemId = item }));
            issues.ShouldContain(i => i.Code == ValidationCodes.PremiumInvalid && i.Message.Contains("it can also be had from " + where, StringComparison.Ordinal),
                item + "\n" + string.Join("\n", issues));
        }
    }

    [Fact]
    public void A_premium_entry_file_is_loaded_from_its_folder_and_a_peso_price_is_an_unknown_key()
    {
        var root = Path.Combine(Path.GetTempPath(), "t1053_" + Guid.NewGuid().ToString("N"), "content");
        try
        {
            var from = Path.Combine(TestGrids.RepoRoot(), "content");
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(root, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
            Directory.CreateDirectory(Path.Combine(root, "premium"));
            File.WriteAllText(Path.Combine(root, "premium", "rain_cloak.yaml"),
                "id: premium.rain_cloak\nname: Rain Cloak\nprice: 300\ngrants:\n  - { kind: outfit, outfit_id: outfit.rain_cloak }\n");
            var load = ContentLoader.Load(root);
            load.Errors.ShouldBeEmpty(string.Join("\n", load.Errors));
            load.Database!.Premium.Get("premium.rain_cloak").Grants.Single().OutfitId.ShouldBe("outfit.rain_cloak");
            ContentValidator.Validate(load.Database, root, new HashSet<string>(), [new PremiumCatalogueRule(), new ReferenceRule()]).Issues.ShouldBeEmpty();

            File.WriteAllText(Path.Combine(root, "premium", "rain_cloak.yaml"),
                "id: premium.rain_cloak\nname: Rain Cloak\nprice: 300\nsell_price: 5\ngrants:\n  - { kind: outfit, outfit_id: outfit.rain_cloak }\n");
            ContentLoader.Load(root).Errors.ShouldContain(e => e.Message.Contains("sell_price", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(root)!, recursive: true);
        }
    }
}
