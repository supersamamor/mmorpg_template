using Game.Client.Core.Theme;
using Game.Content.Registry;
using Game.Server.World.Dialogue;
using Game.Server.World.Inventory;
using Game.Server.World.Quests;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.Content;

/// <summary>
/// T-1071: the two gear tiers above the level-10 gear, 22-35 and 35-50, on the real content. Per tier one weapon for each weapon type the jobs fight with and
/// a piece for every worn slot; the plain pieces sold at Kuya Rodel's Procurement Catalogue on the office floor, the better ones the rewards of his repeatable
/// requisitions (material turn-ins), three rare ones dropped by the rooftop's elites. The station's five materials are items before their map (#1069) so the
/// 35-50 requisitions can name them. Nothing in the engine knows these ids: they are rows of this test only. Balance: <c>GearTierBalanceTests</c>.
/// </summary>
public class GearTierTests
{
    private static ContentDatabase Db => TestGrids.SampleContent;

    private const string Shop = "shop.procurement_catalog";
    private const string Desk = "npc.procurement_lead";
    private const string Ups = "drop.ups_battery";
    private const string Mainframe = "drop.legacy_mainframe";

    private sealed record Tier(int MinLevel, string[] Sold, string[] Requisitioned, string[] Dropped)
    {
        public IEnumerable<string> All => Sold.Concat(Requisitioned).Concat(Dropped);
    }

    private static readonly Tier First = new(22,
        ["item.twin_box_cutters", "item.rack_rail_blade", "item.printing_calculator", "item.embosser_mace", "item.ergonomic_keyboard", "item.antenna_pike",
            "item.label_gun_crossbow", "item.binder_clip_knuckles", "item.facilities_hard_hat", "item.server_room_fleece", "item.safety_shoes", "item.rack_panel_shield"],
        ["item.cold_aisle_parka", "item.anti_static_drape", "item.safety_goggles", "item.server_room_keycard"],
        ["item.acid_proof_respirator", "item.core_memory_pin"]);

    private static readonly Tier Second = new(35,
        ["item.ticket_punch_daggers", "item.track_gauge_blade", "item.boom_gate_greatsword", "item.station_bell_mace", "item.signal_lamp_staff", "item.overhead_wire_lance",
            "item.fare_scanner_bow", "item.strap_handle_knuckles", "item.conductor_cap", "item.hi_vis_rail_vest", "item.platform_boots", "item.barrier_gate_shield"],
        ["item.night_line_overcoat", "item.commuter_poncho", "item.signal_lens_visor", "item.stored_value_card"],
        ["item.cooling_fan_mask"]);

    private static readonly Tier[] Tiers = [First, Second];

    /// <summary>The station's materials (#1069's owner-approved names), cheapest first.</summary>
    private static readonly string[] StationMaterials = ["item.punched_ticket", "item.door_seal_rubber", "item.rail_grease", "item.pantograph_shoe", "item.signal_lens"];

    /// <summary>The skywalk's eight materials (T-1033), which had no use before.</summary>
    private static readonly string[] SkywalkMaterials = ["item.umbrella_rib", "item.pigeon_feather", "item.mop_head", "item.sooty_filter", "item.trolley_caster",
        "item.tangled_earphones", "item.turnstile_arm", "item.escalator_step"];

    /// <summary>Where each rare piece drops, and how often.</summary>
    private static readonly (string Table, string Item, double Chance)[] RareDrops =
        [(Ups, "item.acid_proof_respirator", 0.03), (Mainframe, "item.core_memory_pin", 0.02), (Mainframe, "item.cooling_fan_mask", 0.03)];

    /// <summary>The worn slots a tier covers: every equipment slot, the two accessory slots counting as one.</summary>
    private static readonly string[] Worn = [EquipSlots.HeadTop, EquipSlots.HeadMid, EquipSlots.HeadLow, EquipSlots.Body, EquipSlots.Garment, EquipSlots.Footgear,
        EquipSlots.Shield, EquipSlots.Accessory1, EquipSlots.Weapon];

    private static IEnumerable<ItemDef> Weapons(Tier tier) => tier.All.Select(Db.Items.Get).Where(i => i.Equip!.Slots.Contains(EquipSlots.Weapon));

    private static IEnumerable<QuestDef> Requisitions => Db.Quests.All.Where(q => q.Id.StartsWith("quest.req_", StringComparison.Ordinal));

    /// <summary>The weapon types of the jobs' own level-10 weapons: what the jobs fight with (every job but the Trainee, who changes job at 10).</summary>
    private static HashSet<string> JobWeaponTypes() =>
        Db.Items.All.Where(i => i.Equip is { WeaponType: { } t, MinBaseLevel: <= 10 } e && e.JobIds.Count > 0 && t != WeaponTypes.Unarmed)
            .Select(i => i.Equip!.WeaponType!).ToHashSet(StringComparer.Ordinal);

    // ---- what each piece is ----

    [Fact]
    public void Each_tier_has_a_weapon_for_every_weapon_type_the_jobs_fight_with_and_a_piece_for_every_worn_slot()
    {
        var types = JobWeaponTypes();
        types.ShouldBe(["dagger", "sword_1h", "sword_2h", "mace", "staff", "spear", "bow", "knuckle"], ignoreOrder: true);
        foreach (var tier in Tiers)
        {
            var items = tier.All.Select(Db.Items.Get).ToList();
            items.Count.ShouldBe(items.Select(i => i.Id).Distinct().Count());
            Weapons(tier).Select(w => w.Equip!.WeaponType!).ShouldBe(types, ignoreOrder: true, "one weapon per type, tier " + tier.MinLevel);
            items.Select(i => i.Equip!.Slots[0]).Distinct().ShouldBe(Worn, ignoreOrder: true, "tier " + tier.MinLevel);
            foreach (var item in items)
            {
                var e = item.Equip.ShouldNotBeNull(item.Id);
                (item.Kind, e.MinBaseLevel).ShouldBe((ItemKind.Equip, tier.MinLevel), item.Id);
                if (e.Slots.Contains(EquipSlots.Accessory1)) e.Slots.ShouldBe([EquipSlots.Accessory1, EquipSlots.Accessory2], item.Id);
                else e.Slots.Count.ShouldBe(1, item.Id);
                e.Modifiers.ShouldNotBeEmpty(item.Id);
            }
        }
    }

    [Fact]
    public void Every_job_but_the_trainee_has_a_weapon_in_each_tier_and_a_weapon_only_names_jobs_that_wield_its_type()
    {
        foreach (var tier in Tiers)
        {
            foreach (var weapon in Weapons(tier))
            {
                var e = weapon.Equip!;
                e.JobIds.ShouldNotBeEmpty(weapon.Id);
                foreach (var job in e.JobIds) Db.Jobs.Get(job).WeaponTypes.ShouldContain(e.WeaponType!, weapon.Id + " / " + job);
                (e.CardSlots, e.Refinable).ShouldBe((1, true), weapon.Id + ": card slots and refining as the level-10 weapons");
                e.AttackRange.ShouldBe(e.WeaponType == "bow" ? 4 : e.WeaponType == "spear" ? 2 : 1, weapon.Id);
            }
            foreach (var job in Db.Jobs.All.Where(j => j.ParentJobId != null))
                Weapons(tier).Count(w => w.Equip!.JobIds.Contains(job.Id)).ShouldBeGreaterThanOrEqualTo(1, job.Id + " in tier " + tier.MinLevel);
            // Armour fits any job: a two-handed weapon takes the shield slot too (balance.yaml), which is the only limit.
            foreach (var piece in tier.All.Select(Db.Items.Get).Where(i => !i.Equip!.Slots.Contains(EquipSlots.Weapon)))
                piece.Equip!.JobIds.ShouldBeEmpty(piece.Id);
        }
    }

    /// <summary>The curve: per weapon type, the level-10 weapons, tier 22-35 and tier 35-50 each hit harder than the one before; armour per slot never gets weaker.</summary>
    [Fact]
    public void A_tier_is_stronger_than_the_gear_below_it_in_every_slot()
    {
        double Flat(ItemDef item, string stat) => item.Equip!.Modifiers.Where(m => m.Stat == stat && m.Op == ModifierOp.Flat)
            .Sum(m => double.Parse(m.Value.Split('+')[0].Trim(), System.Globalization.CultureInfo.InvariantCulture));
        foreach (var type in JobWeaponTypes())
        {
            var level10 = Db.Items.All.Where(i => i.Equip is { MinBaseLevel: <= 10 } e && e.WeaponType == type && e.JobIds.Count > 0).Max(i => i.Equip!.WeaponAtk);
            var t1 = Weapons(First).Single(w => w.Equip!.WeaponType == type).Equip!.WeaponAtk;
            var t2 = Weapons(Second).Single(w => w.Equip!.WeaponType == type).Equip!.WeaponAtk;
            level10.ShouldBeLessThan(t1, type);
            t1.ShouldBeLessThan(t2, type);
        }
        foreach (var slot in Worn.Where(s => s != EquipSlots.Weapon))
        {
            var t1 = First.Sold.Concat(First.Requisitioned).Select(Db.Items.Get).Where(i => i.Equip!.Slots[0] == slot).ToList();
            var t2 = Second.Sold.Concat(Second.Requisitioned).Select(Db.Items.Get).Where(i => i.Equip!.Slots[0] == slot).ToList();
            if (t1.Count == 0 || t2.Count == 0) continue;   // head_low comes from a drop only
            foreach (var stat in new[] { "def", "mdef", "flee", "hit", "max_hp" })
                t2.Max(i => Flat(i, stat)).ShouldBeGreaterThanOrEqualTo(t1.Max(i => Flat(i, stat)), slot + " " + stat);
        }
    }

    [Fact]
    public void Names_and_texts_stay_within_the_layout_limits()
    {
        foreach (var item in Tiers.SelectMany(t => t.All).Concat(StationMaterials).Select(Db.Items.Get))
        {
            item.Name.Length.ShouldBeLessThanOrEqualTo(24, item.Name);
            item.Name.Split(' ', '-').Max(w => w.Length).ShouldBeLessThanOrEqualTo(15, item.Name);
            item.Description.ShouldNotBeNull().Length.ShouldBeLessThanOrEqualTo(147, item.Name);
        }
        Db.Items.All.Select(i => i.Name).ShouldBeUnique("no two items share a display name");
        foreach (var quest in Requisitions)
        {
            quest.Name.Length.ShouldBeLessThanOrEqualTo(24, quest.Name);
            quest.Description!.Length.ShouldBeLessThanOrEqualTo(66, quest.Name);
            foreach (var step in quest.Steps) step.Description!.Length.ShouldBeLessThanOrEqualTo(65, quest.Name);
        }
        Db.Shops.Get(Shop).Name.Length.ShouldBeLessThanOrEqualTo(24);
        foreach (var node in Db.Dialogue.Get(Db.Npcs.Get(Desk).DialogueId!).Nodes.Values)
        {
            node.Text.Length.ShouldBeLessThanOrEqualTo(158, node.Text);
            foreach (var choice in node.Choices) choice.Text.Length.ShouldBeLessThanOrEqualTo(39, choice.Text);
        }
    }

    // ---- where each piece comes from ----

    [Fact]
    public void Every_piece_comes_from_the_catalogue_a_requisition_or_an_elite()
    {
        var shop = Db.Shops.Get(Shop);
        shop.Stock.Select(r => r.ItemId).ShouldBe(First.Sold.Concat(Second.Sold));
        shop.Stock.ShouldAllBe(r => r.Price == null, "at the item's own buy_price");
        Db.Shops.All.Where(s => s.Id != Shop).SelectMany(s => s.Stock).ShouldNotContain(r => Tiers.SelectMany(t => t.All).Contains(r.ItemId), "only the catalogue sells the tiers");

        foreach (var tier in Tiers)
        {
            foreach (var id in tier.Sold) Db.Items.Get(id).BuyPrice.ShouldBeGreaterThan(0, id);
            foreach (var id in tier.Requisitioned.Concat(tier.Dropped)) Db.Items.Get(id).BuyPrice.ShouldBe(0, id + ": in no shop");
            foreach (var id in tier.Requisitioned)
            {
                var quest = Requisitions.Single(q => q.Rewards.OfType<ItemReward>().Any(r => r.ItemId == id));
                quest.Id.ShouldBe("quest.req_" + id["item.".Length..]);
                (quest.Repeatable, quest.GiverNpcId, quest.Prerequisites.MinBaseLevel).ShouldBe((true, Desk, tier.MinLevel), quest.Id);
                quest.Rewards.ShouldHaveSingleItem().ShouldBeOfType<ItemReward>().Count.ShouldBe(1);
                var step = quest.Steps.ShouldHaveSingleItem();
                step.Objectives.OfType<CollectObjective>().ShouldAllBe(c => c.Consume, quest.Id + ": the materials are handed in");
                step.Objectives.Last().ShouldBeOfType<TalkObjective>().NpcId.ShouldBe(Desk);
            }
        }
        Requisitions.Count().ShouldBe(First.Requisitioned.Length + Second.Requisitioned.Length);

        foreach (var (table, item, chance) in RareDrops)
        {
            var entry = Db.Drops.Get(table).Entries.Single(e => e.ItemId == item);
            (entry.Chance, entry.Min, entry.Max).ShouldBe((chance, 1, 1), item);
            Db.Drops.All.Where(t => t.Id != table).SelectMany(t => t.Entries).ShouldNotContain(e => e.ItemId == item, item + " drops only there");
            var monster = Db.Monsters.All.Single(m => m.DropTableIds.Contains(table));
            Db.GetGrid("map.tower_rooftop").Spawns.ShouldContain(s => s.MonsterId == monster.Id, monster.Id + " stands on the rooftop");
        }
        RareDrops.Select(d => d.Item).ShouldBe(First.Dropped.Concat(Second.Dropped), ignoreOrder: true);
    }

    [Fact]
    public void The_procurement_desk_on_the_office_floor_offers_the_catalogue_and_the_requisitions()
    {
        Db.GetGrid("map.office_floor").Npcs.ShouldContain(n => n.NpcId == Desk);
        var dialogue = Db.Dialogue.Get(Db.Npcs.Get(Desk).DialogueId!);
        var opens = dialogue.Nodes.Values.SelectMany(n => n.Choices).SelectMany(c => c.Actions).OfType<OpenServiceAction>().ToList();
        opens.ShouldHaveSingleItem().ShopId.ShouldBe(Shop);
        var started = dialogue.Nodes.Values.SelectMany(n => n.Choices).SelectMany(c => c.Actions).OfType<StartQuestAction>().Select(a => a.QuestId).ToList();
        started.ShouldBe(new[] { "quest.procurement_regularization" }.Concat(Requisitions.Select(q => q.Id)), ignoreOrder: true);
    }

    [Fact]
    public void The_station_materials_drop_on_their_map_and_the_skywalk_materials_have_a_use()
    {
        var prices = StationMaterials.Select(id => Db.Items.Get(id)).Select(i => (i.Kind, i.BuyPrice, i.SellPrice)).ToList();
        prices.ShouldAllBe(p => p.Kind == ItemKind.Material && p.BuyPrice == 0 && p.SellPrice > 0);
        prices.Select(p => p.SellPrice).ShouldBeInOrder();
        prices[0].SellPrice.ShouldBeGreaterThan(Db.Items.Get("item.burnt_capacitor").SellPrice, "worth more than the rooftop's dearest");
        // T-1069: they drop on their map now, and only there: from the station's own monsters' tables.
        var dropping = Db.Drops.All.Where(t => t.Entries.Any(e => StationMaterials.Contains(e.ItemId))).Select(t => t.Id).ToHashSet();
        var station = Db.GetGrid("map.central_station").Spawns.Select(s => Db.Monsters.Get(s.MonsterId).DropTableIds[0]).ToHashSet();
        dropping.ShouldBe(station, ignoreOrder: true);
        foreach (var material in StationMaterials) Db.Drops.All.ShouldContain(t => t.Entries.Any(e => e.ItemId == material), material);

        IEnumerable<string> Asked(IEnumerable<string> rewards) => Requisitions.Where(q => q.Rewards.OfType<ItemReward>().Any(r => rewards.Contains(r.ItemId)))
            .SelectMany(q => q.Steps).SelectMany(s => s.Objectives).OfType<CollectObjective>().Select(c => c.ItemId);
        foreach (var material in StationMaterials) Asked(Second.Requisitioned).ShouldContain(material);
        foreach (var material in SkywalkMaterials) Asked(First.Requisitioned).ShouldContain(material, material + " finally has a use");
        Asked(First.Requisitioned).ShouldNotContain(m => StationMaterials.Contains(m), "the first tier can be finished today");
    }

    // ---- no money from nothing ----

    /// <summary>
    /// No arbitrage. A shop piece sells back for 30% of its price, as all gear. A requisition pays one piece and no pesos or EXP, and the piece sells for less
    /// than its materials would (so turning in never beats selling the materials). A rare drop has no buy price, so no shop is the cheaper way to it.
    /// </summary>
    [Fact]
    public void Nothing_bought_or_turned_in_sells_for_more_than_it_cost()
    {
        foreach (var id in Tiers.SelectMany(t => t.Sold))
        {
            var item = Db.Items.Get(id);
            item.SellPrice.ShouldBe(item.BuyPrice * 3 / 10, id);
        }
        foreach (var quest in Requisitions)
        {
            quest.Rewards.ShouldAllBe(r => r is ItemReward, quest.Id + ": no EXP, no pesos");
            var reward = quest.Rewards.OfType<ItemReward>().Single();
            var materials = quest.Steps.SelectMany(s => s.Objectives).OfType<CollectObjective>().Sum(c => Db.Items.Get(c.ItemId).SellPrice * c.Count);
            (Db.Items.Get(reward.ItemId).SellPrice * reward.Count).ShouldBeLessThan(materials / 2, quest.Id + ": the piece is worth under half its materials' price");
        }
        // The better piece of a tier sells for less than the shop piece of its slot costs, so buying in the catalogue never pays a requisition back.
        foreach (var tier in Tiers)
            foreach (var id in tier.Requisitioned.Concat(tier.Dropped))
            {
                var piece = Db.Items.Get(id);
                var sold = tier.Sold.Select(Db.Items.Get).Where(i => i.Equip!.Slots[0] == piece.Equip!.Slots[0]).ToList();
                foreach (var plain in sold) piece.SellPrice.ShouldBeLessThan(plain.BuyPrice, id);
            }
    }

    // ---- icons and looks ----

    [Fact]
    public void Every_new_item_has_its_icon_drawing_and_a_placeholder_and_every_worn_piece_an_existing_look()
    {
        var root = TestGrids.RepoRoot();
        ThemeManifest.TryParse("default", File.ReadAllText(Path.Combine(root, "themes", "default", "asset-manifest.json")), out var manifest, out var error).ShouldBeTrue(error);
        var catalog = new ThemeCatalog(new[] { manifest! }, path => File.Exists(Path.Combine(root, path)), _ => { });
        foreach (var id in Tiers.SelectMany(t => t.All).Concat(StationMaterials))
        {
            var item = Db.Items.Get(id);
            var name = id["item.".Length..];
            item.IconAssetKey.ShouldBe("icon." + id);
            catalog.TryFind(item.IconAssetKey!, out _, out _).ShouldBeTrue(id + ": a placeholder in default");
            File.Exists(Path.Combine(root, "tools", "themegen", "icons", "item", name + ".svg")).ShouldBeTrue(id + ": a drawing for the office theme");
            item.GroundAssetKey.ShouldBe("model.prop.loot_bag");
            if (item.Equip is not { } e) continue;
            if (e.Slots.Contains(EquipSlots.Accessory1))
            {
                e.VisualAssetKey.ShouldBeNull(id + ": accessories are not drawn on a character (D-1040)");
                continue;
            }
            var model = e.VisualAssetKey.ShouldNotBeNull(id);
            catalog.TryFind(model, out _, out _).ShouldBeTrue(id + ": " + model);
            if (model == "model.equip." + name)
            {
                // A piece D-1072 drew for the generator has a key of its own since T-1036; its placeholder sits where a lower piece of the same slot and,
                // for a weapon, the same type sits.
                manifest!.TryGet(model, out var own).ShouldBeTrue(id);
                var lower = Db.Items.All.Where(o => o.Equip is { MinBaseLevel: < 22 } oe && oe.Slots[0] == e.Slots[0] && oe.WeaponType == e.WeaponType && oe.VisualAssetKey is not null).ToList();
                lower.ShouldNotBeEmpty(id + ": a lower piece of the same slot and type");
                bool SameAttach(ItemDef o) => manifest.TryGet(o.Equip!.VisualAssetKey!, out var other) && other.Attach == own.Attach;
                lower.Any(SameAttach).ShouldBeTrue(id + " sits on " + own.Attach);
                continue;
            }
            // Built by hand (D-1072: garments, body pieces, footgear) and not yet made: the look of an existing piece of the same slot and, for a weapon, the same type.
            var owner = Db.Items.All.Where(o => o.Equip?.VisualAssetKey == model && o.Equip.MinBaseLevel < 22).ToList();
            owner.ShouldNotBeEmpty(id + " reuses an existing piece's look");
            owner.ShouldAllBe(o => o.Equip!.Slots[0] == e.Slots[0] && o.Equip.WeaponType == e.WeaponType, id);
        }
    }

    // ---- on the server ----

    /// <summary>The level and job rules of the inventory system, on the real items: a tier piece needs its level, a weapon its jobs.</summary>
    [Theory]
    [InlineData("item.rack_rail_blade", "job.warden", 21, ItemReasons.LevelTooLow)]
    [InlineData("item.rack_rail_blade", "job.warden", 22, null)]
    [InlineData("item.rack_rail_blade", "job.sales_marketing", 22, ItemReasons.WrongJob)]
    [InlineData("item.embosser_mace", "job.accounts_payable", 22, null)]
    [InlineData("item.ergonomic_keyboard", "job.company_nurse", 22, null)]
    [InlineData("item.ergonomic_keyboard", "job.warden", 30, ItemReasons.WrongJob)]
    [InlineData("item.track_gauge_blade", "job.warden", 34, ItemReasons.LevelTooLow)]
    [InlineData("item.track_gauge_blade", "job.warden", 35, null)]
    [InlineData("item.fare_scanner_bow", "job.quality_assurance", 35, null)]
    [InlineData("item.night_line_overcoat", "job.wanderer", 34, ItemReasons.LevelTooLow)]
    [InlineData("item.night_line_overcoat", "job.wanderer", 35, null)]
    [InlineData("item.server_room_keycard", "job.billing_collection", 22, null)]
    public void A_piece_goes_on_only_at_its_level_and_a_weapon_only_for_its_jobs(string item, string job, int level, string? refused)
    {
        var rig = new ShopRig();
        var player = rig.AddPlayer();
        rig.Ticks(2);
        rig.Get(player).DefinitionId = job;
        rig.Get(player).Stats!.Base.BaseLevel = level;
        var entry = rig.Give(player, item);
        rig.Send(new Equip(player, entry, null));
        rig.Ticks(2);
        if (refused != null)
        {
            rig.LastRefusal("equip").ShouldBe(refused);
            rig.State(player).Entries.Single().Slot.ShouldBeNull();
        }
        else
        {
            rig.Of<ItemRefused>().ShouldBeEmpty();
            rig.State(player).Entries.Single().Slot.ShouldBe(Db.Items.Get(item).Equip!.Slots[0]);
        }
    }

    /// <summary>
    /// A level 22 character on the office floor: Kuya Rodel shows the catalogue and the requisitions (the first tier's four only, below 35), sells a hard hat at
    /// its price, takes a requisition, signs the parka out for the materials in the bag (and takes them), and offers the same requisition again.
    /// </summary>
    [Fact]
    public void At_level_22_a_character_buys_from_the_catalogue_and_turns_a_requisition_in_twice()
    {
        var rig = new QuestRig();
        var player = rig.Join();
        var state = rig.Progress(player);
        var table = Db.ExpTables.Get(Db.Balance.Progression.BaseExpTableId);
        rig.Owe(player, table.Exp.Take(21).Sum(), 0);
        rig.TickUntil(() => state.BaseLevel >= 22, 20, "base level 22");
        state.BaseLevel.ShouldBe(22);
        OfficeFloor.GoUp(rig, player);

        var greet = rig.Talk(player, Desk, OfficeFloor.WalkTicks);
        greet.Choices.Select(c => c.Text).ShouldContain("Show me the supply catalogue.");
        greet.Choices.Select(c => c.Text).ShouldContain("Any requisitions open?");
        rig.Choose(player, "supply catalogue");
        rig.TickUntil(() => rig.Of<ShopOpened>().Any(o => o.Player == player), 10, "the catalogue");
        rig.Of<ShopOpened>().Last().ShopId.ShouldBe(Shop);
        var hat = Db.Items.Get("item.facilities_hard_hat");
        rig.Bag(player).Currency = hat.BuyPrice;
        rig.Send(new ShopBuy(player, hat.Id, 1));
        rig.Ticks(2);
        (rig.Count(player, hat.Id), rig.Bag(player).Currency).ShouldBe((1, 0L));
        rig.Close(player);

        rig.Talk(player, Desk);
        rig.Choose(player, "requisitions");
        var offered = rig.Of<DialogueShown>().Last(e => e.Player == player).Choices.Select(c => c.Text).ToList();
        offered.ShouldBe(First.Requisitioned.Select(id => "Requisition: " + Db.Items.Get(id).Name).Append("Not today."));

        const string Quest = "quest.req_cold_aisle_parka";
        var materials = Db.Quests.Get(Quest).Steps[0].Objectives.OfType<CollectObjective>().ToList();
        for (var round = 1; round <= 2; round++)
        {
            if (round == 2)
            {
                rig.Talk(player, Desk);
                rig.Choose(player, "requisitions");
            }
            rig.Choose(player, "Cold Aisle Parka");
            rig.Close(player);
            rig.TickUntil(() => state.ActiveQuests.ContainsKey(Quest), 10, "the requisition");
            foreach (var m in materials) rig.Put(player, m.ItemId, m.Count + 1);
            rig.Ticks();
            // The bag holds them; the counters as the bag's change events would have set them (as QuestTests does), so the talk is the turn-in.
            for (var i = 0; i < materials.Count; i++) state.ActiveQuests[Quest].Counters[i] = materials[i].Count;
            rig.Talk(player, Desk);
            rig.TickUntil(() => rig.Of<QuestCompleted>().Count(c => c.QuestId == Quest) == round, 10, "turn-in " + round);
            rig.Ticks(2);
            rig.Close(player);
            rig.Count(player, "item.cold_aisle_parka").ShouldBe(round);
            foreach (var m in materials) rig.Count(player, m.ItemId).ShouldBe(round, m.ItemId + ": the counted ones were taken, the spare stayed");
        }
        rig.Bag(player).Currency.ShouldBe(0, "a requisition pays no pesos");

        var parka = rig.Bag(player).Entries.First(e => e.ItemId == "item.cold_aisle_parka").Id;
        rig.Send(new Equip(player, parka, null));
        rig.Ticks(2);
        rig.Bag(player).Entries.First(e => e.Id == parka).Slot.ShouldBe(EquipSlots.Body);
    }
}
