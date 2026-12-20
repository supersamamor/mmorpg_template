using Game.Client.Core.Bundle;
using Game.Client.Core.Theme;
using Game.Content.ClientExport;
using Game.Server.World.Dialogue;
using Game.Server.World.Inventory;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.Content;

/// <summary>
/// T-1041: the first items for the four equipment slots that had none (<c>head_mid</c>, <c>head_low</c>, <c>garment</c>, <c>footgear</c>), on the real content and
/// the real default theme: what each is (golden rows: a balance change must change them here), where it comes from, that it goes on and comes off through the
/// inventory system with its modifier, and that the client can draw it. Nothing in the engine knows these ids: they are rows of this test only.
/// </summary>
public class EmptySlotGearTests
{
    private const string Glasses = "item.blue_light_glasses";
    private const string Mask = "item.commute_mask";
    private const string Blanket = "item.office_blanket";
    private const string Tsinelas = "item.desk_tsinelas";

    /// <summary>ADR-005 point 6: what the layout check draws for an item's name.</summary>
    private const int LongestName = 24;
    private const int LongestWord = 15;
    private const int LongestDescription = 147;

    /// <summary>Id, slot, the one stat it changes, by how much (flat), buy and sell price, weight.</summary>
    public static TheoryData<string, string, string, double, long, long, int> Pieces => new()
    {
        { Glasses, EquipSlots.HeadMid, "hit", 2, 150, 45, 5 },
        { Mask, EquipSlots.HeadLow, "mdef", 2, 140, 42, 2 },
        { Blanket, EquipSlots.Garment, "def", 2, 220, 66, 25 },
        { Tsinelas, EquipSlots.Footgear, "flee", 2, 130, 39, 8 },
    };

    [Fact]
    public void Every_equipment_slot_has_an_item_that_fits_it()
    {
        var fitted = TestGrids.SampleContent.Items.All.Where(i => i.Equip is not null).SelectMany(i => i.Equip!.Slots).ToHashSet(StringComparer.Ordinal);
        foreach (var slot in EquipSlots.All.Ordered) fitted.ShouldContain(slot);
    }

    [Theory]
    [MemberData(nameof(Pieces))]
    public void Each_piece_is_small_plain_gear_for_one_slot_and_any_job(string id, string slot, string stat, double value, long buy, long sell, int weight)
    {
        var item = TestGrids.SampleContent.Items.Get(id);
        var equip = item.Equip.ShouldNotBeNull();
        item.Kind.ShouldBe(ItemKind.Equip);
        equip.Slots.ShouldBe([slot]);
        (equip.MinBaseLevel, equip.JobIds.Count, equip.CardSlots, equip.Refinable, equip.WeaponType).ShouldBe((0, 0, 0, false, null), "no requirement, no card, no refining: not a new tier");
        var modifier = equip.Modifiers.ShouldHaveSingleItem();
        (modifier.Stat, modifier.Op, double.Parse(modifier.Value, System.Globalization.CultureInfo.InvariantCulture)).ShouldBe((stat, ModifierOp.Flat, value));
        (item.BuyPrice, item.SellPrice, item.Weight, item.Tradeable).ShouldBe((buy, sell, weight, true));
        item.SellPrice.ShouldBe(item.BuyPrice * 3 / 10, "a shop buys at 30%, as for the other gear");
        (item.IconAssetKey, equip.VisualAssetKey, item.GroundAssetKey).ShouldBe(("icon." + id, "model.equip." + id["item.".Length..], "model.prop.loot_bag"));

        item.Name.Length.ShouldBeLessThanOrEqualTo(LongestName, item.Name);
        item.Name.Split(' ', '-').Max(w => w.Length).ShouldBeLessThanOrEqualTo(LongestWord, item.Name);
        item.Description.ShouldNotBeNull().Length.ShouldBeLessThanOrEqualTo(LongestDescription, item.Name);
    }

    [Fact]
    public void Two_are_sold_at_the_convenience_store_and_two_drop_from_monsters_that_stand_on_a_map()
    {
        var db = TestGrids.SampleContent;
        var sold = db.Shops.All.SelectMany(s => s.Stock.Select(row => (Shop: s.Id, row.ItemId, row.Price))).Where(row => Pieces.Any(p => (string)p[0] == row.ItemId)).ToList();
        sold.ShouldBe([("shop.meadow_goods", Glasses, (long?)null), ("shop.meadow_goods", Blanket, (long?)null)], "at the item's own buy_price");

        var dropped = db.Drops.All.SelectMany(t => t.Entries.Select(e => (Table: t.Id, e.ItemId, e.Chance, e.Min, e.Max))).Where(e => Pieces.Any(p => (string)p[0] == e.ItemId)).ToList();
        dropped.ShouldBe([("drop.duskwing_moth", Mask, 0.06, 1, 1), ("drop.dewhare", Tsinelas, 0.06, 1, 1)], ignoreOrder: true);
        foreach (var (table, _, _, _, _) in dropped)
        {
            var monsters = db.Monsters.All.Where(m => m.DropTableIds.Contains(table)).Select(m => m.Id).ToList();
            monsters.ShouldNotBeEmpty(table);
            // The parking basement: an open map of the levels that wear such gear. The skywalk's monsters drop no equipment (SkywalkBalanceTests).
            db.GetGrid("map.thistle_hollow").Spawns.Any(s => monsters.Contains(s.MonsterId)).ShouldBeTrue(table + ": a monster with this table stands in the parking basement");
        }
    }

    [Fact]
    public void Bought_or_found_the_four_go_on_with_their_modifiers_and_come_off_cleanly()
    {
        var rig = new ShopRig();
        var player = rig.Shopping(currency: 150 + 220);
        rig.Send(new ShopBuy(player, Glasses, 1));
        rig.Send(new ShopBuy(player, Blanket, 1));
        rig.Ticks(2);
        rig.State(player).Currency.ShouldBe(0, "150 and 220: the buy prices");
        rig.Give(player, Mask);       // as a pick-up of the drop would
        rig.Give(player, Tsinelas);
        rig.Send(new DialogueClose(player));
        rig.Ticks(2);

        var stats = rig.Get(player).Stats!;
        var before = Pieces.ToDictionary(p => (string)p[2], p => stats.Get((string)p[2]));
        foreach (var piece in Pieces)
            rig.Send(new Equip(player, rig.State(player).Entries.Single(e => e.ItemId == (string)piece[0]).Id, null));   // no slot named: each fits one
        rig.Ticks(2);

        rig.Of<ItemRefused>().ShouldBeEmpty();
        rig.Of<ItemEquipped>().Select(e => (e.ItemId, e.Slot)).ShouldBe(Pieces.Select(p => ((string)p[0], (string)p[1])));
        foreach (var piece in Pieces)
        {
            rig.State(player).InSlot((string)piece[1])!.ItemId.ShouldBe((string)piece[0]);
            stats.Get((string)piece[2]).ShouldBe(before[(string)piece[2]] + (double)piece[3], 1e-9, (string)piece[2]);
        }
        // What other players are told: every piece has a worn visual, in slot order.
        rig.Get(player).Look!.Worn.ShouldBe([Glasses, Mask, Blanket, Tsinelas]);

        foreach (var piece in Pieces) rig.Send(new Unequip(player, (string)piece[1]));
        rig.Ticks(2);

        rig.Of<ItemUnequipped>().Select(e => e.ItemId).ShouldBe([Glasses, Mask, Blanket, Tsinelas]);
        rig.State(player).Entries.ShouldAllBe(e => e.Slot == null);
        rig.State(player).Entries.Count.ShouldBe(4);
        foreach (var piece in Pieces) stats.Get((string)piece[2]).ShouldBe(before[(string)piece[2]], 1e-9, (string)piece[2]);
        rig.Get(player).Look!.Worn.ShouldBeEmpty();
    }

    [Fact]
    public void The_client_draws_each_on_a_character_of_the_default_theme_without_a_fallback()
    {
        var root = TestGrids.RepoRoot();
        ThemeManifest.TryParse("default", File.ReadAllText(Path.Combine(root, "themes", "default", "asset-manifest.json")), out var manifest, out var error).ShouldBeTrue(error);
        var warnings = new List<string>();
        var catalog = new ThemeCatalog(new[] { manifest! }, path => File.Exists(Path.Combine(root, path)), warnings.Add);
        DisplayBundle.TryRead(ClientBundleExporter.Export(TestGrids.SampleContent).FileBytes, out var bundle, out _).ShouldBe(BundleStatus.Ok);
        var equipment = new EquipmentCatalog(catalog, id => bundle!.Item(id)?.Visual, id => bundle!.Item(id)?.Slots);
        var looks = new AppearanceCatalog(catalog, equipment, bundle!);
        var a = bundle!.Appearance!;

        foreach (var gender in a.Genders)
        {
            var look = looks.Resolve(new AppearanceRecord(gender.Gender, a.DefaultSkinToneId, gender.DefaultFaceId, gender.DefaultHairstyleId, a.DefaultHairColorId), a.StartJobId).ShouldNotBeNull();
            var worn = new List<WornItem>();
            foreach (var piece in Pieces)
            {
                var id = (string)piece[0];
                bundle.Item(id)!.Slots.ShouldBe([(string)piece[1]]);
                catalog.TryFind(bundle.Item(id)!.Icon!, out _, out _).ShouldBeTrue(id + ": its icon");
                var drawn = equipment.Resolve(id, look.Body.Asset!.Rig).ShouldNotBeNull();
                drawn.Fallback.ShouldBeFalse(id);
                drawn.HidesHair.ShouldBeFalse(id);
                // The face pieces ride the head bone; the blanket and the slippers are skinned, so they bend with the body.
                var onHead = (string)piece[1] is EquipSlots.HeadMid or EquipSlots.HeadLow;
                (drawn.Mode, drawn.Bone).ShouldBe(onHead ? (WornMode.Attached, AttachPoints.Head) : (WornMode.Skinned, (string?)null), id);
                worn.Add(new WornItem(drawn, equipment.SlotsOf(id)));
            }
            var dressed = new List<DressPart>();
            DressPlan.Fill(look, worn, dressed);
            dressed.Count(p => p.Role == PartRole.Gear).ShouldBe(4, gender.Gender);
            dressed.Count(p => p.Role == PartRole.Hair).ShouldBe(1, "none of the four hides the hairstyle");
        }
        warnings.ShouldBeEmpty();
    }
}
