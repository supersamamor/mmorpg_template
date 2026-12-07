using Game.Content.ClientExport;
using Game.Content.Loading;
using Game.Content.Validation;
using Game.Server.World;
using Game.Server.World.Calendar;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Effects;
using Game.Server.World.Inventory;
using Game.Server.World.Outfits;
using Game.Server.World.Quests;
using Game.Shared.Definitions;
using Game.Shared.Dialogue;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Calendar;
using Game.Tests.Saving;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.Guards;

/// <summary>
/// T-1017, the four guards as the real content has them, on the real pipeline: Manong Rey's turnstile check on the office floor (the lanyard, the five-second
/// logbook, the visitor vest), Ate Mylene's bag inspection in the basement, Kuya Dodong and the plaza's safe zone, Mang Caloy and his thermos at night; and that
/// every new cross-reference is checked at load.
/// </summary>
public class GuardContentTests
{
    private const string Office = "map.office_floor";
    private const string Plaza = "map.starter_meadow";
    private const string Basement = "map.thistle_hollow";
    private const string Skywalk = "map.skywalk";
    private const string Check = "dialogue.gatekeeper_check";
    private const string Vest = "outfit.visitor_vest";
    private const string Visitor = "status.visitor_pass";
    private const string CompanyId = "item.company_id";
    private static readonly GridCell Lift = new(24, 31);    // where the lift from the plaza arrives
    private static readonly GridCell Lane = new(24, 30);    // one step north: inside the checkpoint
    private static readonly long Night = Cal.Mnl(2026, 12, 7, 23);
    private static readonly long Day = Cal.Mnl(2026, 12, 7, 14);
    private static readonly AppearanceRecord Male = new("male", "skin.fair", "face.male_calm", "hair.male_crop", "haircolor.raven");

    private static Game.Content.Registry.ContentDatabase Db => TestGrids.SampleContent;

    private static List<DialogueShown> Shown(QuestRig rig, EntityId player) => rig.Of<DialogueShown>().Where(e => e.Player == player).ToList();

    /// <summary>A new character out of the lift on 12F, walked one step north into the turnstile lane: the guard's check is on screen.</summary>
    private static (QuestRig Rig, EntityId Player) AtTheTurnstile()
    {
        var rig = new QuestRig();
        var player = rig.Join(Lift, Office);
        rig.Get(player).Appearance = Male;
        rig.Send(new MoveTo(player, Lane));
        rig.TickUntil(() => Shown(rig, player).Count > 0, what: "the turnstile check");
        return (rig, player);
    }

    private static void Choose(QuestRig rig, EntityId player, int index)
    {
        rig.Send(new DialogueChoose(player, index));
        rig.Ticks(3);
    }

    // ---- the content ---------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_four_guards_are_data_placed_on_their_maps()
    {
        (Db.Npcs.Get("npc.gatekeeper").Name, Db.Npcs.Get("npc.gatekeeper").DialogueId).ShouldBe(("Manong Rey", Check));
        (Db.Npcs.Get("npc.bag_inspector").Name, Db.Npcs.Get("npc.patrol_guard").Name, Db.Npcs.Get("npc.night_watchman").Name).ShouldBe(("Ate Mylene", "Kuya Dodong", "Mang Caloy"));
        Db.Npcs.All.Where(n => n.ScheduleId is not null).Select(n => (n.Id, n.ScheduleId)).ShouldBe([("npc.night_watchman", "schedule.night_shift")]);

        var floor = Db.GetGrid(Office);
        floor.Npcs.ShouldContain(n => n.NpcId == "npc.gatekeeper" && n.Cell.Equals(new GridCell(26, 29)));
        var checkpoint = floor.Zones.Single(z => z.Kind == ZoneKinds.Checkpoint);
        (checkpoint.Area, checkpoint.DialogueId, checkpoint.NpcId).ShouldBe((new GridRect(22, 30, 6, 1), Check, "npc.gatekeeper"));
        checkpoint.Area.Contains(Lane.X, Lane.Y).ShouldBeTrue();
        checkpoint.Area.Contains(Lift.X, Lift.Y).ShouldBeFalse("arriving by the lift is not walking in");
        floor.Warps.ShouldAllBe(w => !checkpoint.Area.Contains(w.Cell.X, w.Cell.Y));

        Db.GetGrid(Basement).Npcs.ShouldHaveSingleItem().NpcId.ShouldBe("npc.bag_inspector");
        var plaza = Db.GetGrid(Plaza);
        var safe = plaza.Zones.Single(z => z.Kind == ZoneKinds.Safe).Area;
        foreach (var guard in new[] { "npc.patrol_guard", "npc.night_watchman" })
        {
            var cell = plaza.Npcs.Single(n => n.NpcId == guard).Cell;
            safe.Contains(cell.X, cell.Y).ShouldBeTrue(guard);
        }
        (Db.Maps.Get(Plaza).SafeZoneMonsters, Db.Maps.Get(Plaza).SafeZoneGuardNpcId).ShouldBe((SafeZoneMonsterRules.Slay, "npc.patrol_guard"));
        Db.Maps.All.Where(m => m.Id != Plaza).ShouldAllBe(m => m.SafeZoneMonsters == SafeZoneMonsterRules.Ignore && m.SafeZoneGuardNpcId == null);

        var sticker = Db.Statuses.Get("status.cleared_inspection");
        var raise = sticker.OnApply.ShouldHaveSingleItem().ShouldBeOfType<ModifyStatEffect>().Modifier;
        (raise.Stat, raise.Op, raise.Value).ShouldBe((DerivedStats.Def, ModifierOp.Percent, "5"));
        var pass = Db.Statuses.Get(Visitor);
        (pass.ShownOutfit, pass.OnApply.Count, pass.OnTick.Count, pass.Debuff).ShouldBe((Vest, 0, 0, false));
        Db.Statuses.All.Count(s => s.ShownOutfit is not null).ShouldBe(1);
        Db.Outfits.Get(Vest).Pieces.ShouldHaveSingleItem().Slot.ShouldBe(OutfitSlots.Body);

        var lanyard = Db.Items.Get(CompanyId);
        (lanyard.Kind, lanyard.Equip!.Modifiers.Count, lanyard.BuyPrice, lanyard.SellPrice).ShouldBe((ItemKind.Equip, 0, 0L, 0L));
        lanyard.Equip.Slots.ShouldBe([EquipSlots.Accessory1, EquipSlots.Accessory2]);

        // The thermos: three consumables, each cheaper and smaller than the day shops' pandesal (80 HP for 40) and coffee (40 SP for 60).
        var thermos = Db.Shops.Get("shop.night_thermos").Stock.Select(s => Db.Items.Get(s.ItemId)).ToList();
        thermos.Select(i => (i.Id, i.BuyPrice)).ShouldBe([("item.barako_cup", 25), ("item.boiled_peanuts", 15), ("item.night_crackers", 8)]);
        thermos.ShouldAllBe(i => i.Kind == ItemKind.Consumable && i.BuyPrice < 40 && i.SellPrice < i.BuyPrice);
        Db.Shops.All.Where(s => s.Id != "shop.night_thermos").SelectMany(s => s.Stock).ShouldAllBe(s => thermos.All(i => i.Id != s.ItemId), "sold by Mang Caloy only");
    }

    [Fact]
    public void The_client_bundle_names_no_place_for_the_watchman_and_no_dialogue_of_a_checkpoint()
    {
        var bundle = ClientBundleBuilder.Build(Db);
        var plaza = bundle.Maps.Single(m => m.Id == Plaza);
        plaza.Npcs.Select(n => n.NpcId).ShouldContain("npc.patrol_guard");
        plaza.Npcs.Select(n => n.NpcId).ShouldNotContain("npc.night_watchman", "he is not always there: the minimap would mark an empty cell");
        bundle.Npcs.Select(n => n.Id).ShouldContain("npc.night_watchman", "his name and model are display data like any NPC's");
        bundle.Maps.Single(m => m.Id == Office).Zones.Select(z => z.Kind).ShouldBe([ZoneKinds.Checkpoint, ZoneKinds.Safe], ignoreOrder: true);

        var text = System.Text.Encoding.UTF8.GetString(ClientBundleExporter.Export(Db).FileBytes);
        text.ShouldNotContain(Check);
        text.ShouldNotContain("schedule.night_shift");
        text.ShouldNotContain("safe_zone");
    }

    // ---- Manong Rey: the turnstile ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_turnstile_asks_whoever_walks_in_from_the_lift_and_waves_a_worn_company_id_through()
    {
        var (rig, player) = AtTheTurnstile();
        var first = Shown(rig, player).ShouldHaveSingleItem();
        (first.DialogueId, first.NodeKey, first.Speaker, first.Npc).ShouldBe((Check, "check", "npc.gatekeeper", rig.Npc("npc.gatekeeper")));
        first.Choices.Select(c => c.Index).ShouldBe([1, 2, 3], "no ID is worn: the lanyard choice is not offered");
        rig.Of<NpcTalked>().ShouldBeEmpty();

        var entry = rig.Put(player, CompanyId);
        rig.Ticks(3);
        Shown(rig, player).Count.ShouldBe(1, "in the bag is not worn");
        rig.Send(new Equip(player, entry, null));
        rig.TickUntil(() => Shown(rig, player).Count == 2, what: "the check shown again once the ID is on");
        Shown(rig, player).Last().Choices.Select(c => c.Index).ShouldBe([0, 1, 2, 3]);

        Choose(rig, player, 0);
        Shown(rig, player).Last().NodeKey.ShouldBe("cleared");
        rig.Of<StatusApplied>().ShouldBeEmpty("an employee gets no vest");
    }

    [Fact]
    public void The_logbook_takes_five_seconds_and_gives_the_visitor_vest_for_ten_minutes_as_looks_only()
    {
        var (rig, player) = AtTheTurnstile();
        var entity = rig.Get(player);
        var before = Enumerable.Range(0, Game.Shared.Stats.StatIndex.Count).Select(i => entity.Stats!.Get(i)).ToList();

        Choose(rig, player, 1);
        var logbook = Shown(rig, player).Last();
        (logbook.NodeKey, logbook.WaitMs).ShouldBe(("logbook", 5000));
        Choose(rig, player, 0);
        rig.Of<DialogueRefused>().ShouldHaveSingleItem().Reason.ShouldBe(DialogueReasons.TooSoon);
        rig.Ticks(30);
        Choose(rig, player, 0);
        rig.Of<DialogueRefused>().Count.ShouldBe(2, "three seconds in, the pen is still tied to the desk");
        rig.Of<StatusApplied>().ShouldBeEmpty();

        rig.Ticks(20);
        Choose(rig, player, 0);
        Shown(rig, player).Last().NodeKey.ShouldBe("vest");
        rig.TickUntil(() => rig.Of<StatusApplied>().Count > 0, what: "the visitor status");
        var applied = rig.Of<StatusApplied>().ShouldHaveSingleItem();
        (applied.Target, applied.StatusId).ShouldBe((player, Visitor));
        var office = rig.InstanceOf(player);
        (applied.EndsAtMs - office.TickNumber * TickRate.IntervalMs).ShouldBeInRange(599_000, 600_000);

        rig.Ticks(2);
        entity.Outfit!.Shown.ShouldBe([new ShownOutfit(OutfitSlots.Body, Vest)]);
        var wardrobe = rig.Progress(player).Wardrobe;
        (wardrobe.Owned.Count, wardrobe.Chosen.Count).ShouldBe((0, 0), "the wardrobe owns and chose nothing: the status shows it");
        Enumerable.Range(0, Game.Shared.Stats.StatIndex.Count).Select(i => entity.Stats!.Get(i)).ShouldBe(before, "an outfit, and this status, change no number");

        // Ten minutes later it comes off by itself.
        while (office.TickNumber * TickRate.IntervalMs < applied.EndsAtMs + 300) office.Tick();
        rig.Of<StatusExpired>().ShouldContain(e => e.Target == player && e.StatusId == Visitor);
        (entity.Outfit is null || entity.Outfit.Shown.Count == 0).ShouldBeTrue("the vest is gone with the status");
    }

    [Fact]
    public void The_vest_shows_over_the_players_own_outfit_even_while_hidden_and_ends_when_it_takes_the_lift()
    {
        var (rig, player) = AtTheTurnstile();
        const string cloak = "outfit.rain_cloak";
        rig.Send(new GrantOutfit(player, cloak));
        rig.Ticks(2);
        foreach (var slot in new[] { OutfitSlots.Head, OutfitSlots.Body, OutfitSlots.Back }) rig.Send(new SetOutfit(player, slot, cloak));
        rig.Ticks(2);
        var own = new[] { new ShownOutfit(OutfitSlots.Head, cloak), new ShownOutfit(OutfitSlots.Body, cloak), new ShownOutfit(OutfitSlots.Back, cloak) };
        rig.Get(player).Outfit!.Shown.ShouldBe(own);

        Choose(rig, player, 1);
        rig.Ticks(50);
        Choose(rig, player, 0);
        rig.TickUntil(() => rig.Of<StatusApplied>().Any(e => e.StatusId == Visitor), what: "the visitor status");
        rig.Ticks(2);
        rig.Get(player).Outfit!.Shown.ShouldBe([own[0], new ShownOutfit(OutfitSlots.Body, Vest), own[2]], "the vest takes the body slot only");

        rig.Send(new HideOutfits(player, true));
        rig.Ticks(2);
        rig.Get(player).Outfit!.Shown.ShouldBe([new ShownOutfit(OutfitSlots.Body, Vest)], "hiding hides the player's own choices, not what a status makes it wear");
        rig.Send(new HideOutfits(player, false));
        rig.Ticks(2);
        rig.Progress(player).Wardrobe.Chosen[OutfitSlots.Body].ShouldBe(cloak, "its own choice was never touched");
        rig.Of<WardrobeChanged>().Count.ShouldBe(5, "three choices and the switch twice: the status changed no wardrobe");

        rig.Send(new MoveTo(player, new GridCell(24, 34)));   // the lift down to the plaza
        rig.TickUntil(() => rig.Get(player).MapId == Plaza, what: "the lift");
        rig.Ticks(3);
        rig.Of<StatusRemoved>().ShouldContain(e => e.Target == player && e.StatusId == Visitor && e.Reason == StatusEndReasons.Warped);
        rig.Get(player).Outfit!.Shown.ShouldBe(own, "back on the plaza it wears what it chose");
    }

    [Fact]
    public async Task The_vest_is_not_saved_a_character_that_comes_back_wears_its_own_look()
    {
        var store = new MemoryCharacterStore();
        var ada = Guid.NewGuid();
        await using (var first = SaveRig.Start(store))
        {
            var id = await first.EnterAsync(ada);
            first.Get(id).Appearance = Male;
            // What the logbook's choice asks combat to run (dialogue.gatekeeper_check, node logbook, choice 0, action 0).
            first.On(id).Events.Publish(new DialogueEffectsRequested(id, DialogueActionKeys.Of(Check, "logbook", 0, 0)));
            first.TickUntil(() => first.Get(id).Outfit is { Shown.Count: 1 }, "the vest");
            first.Get(id).Outfit!.Shown.ShouldBe([new ShownOutfit(OutfitSlots.Body, Vest)]);
            await first.LeaveAsync(id);
        }
        var saved = store.StateOf(ada)!;
        saved.Outfits.ShouldBeEmpty("a status's outfit is never owned");
        saved.OutfitSlots.ShouldBeEmpty("nor chosen");

        await using var second = SaveRig.Start(store);
        var again = await second.EnterAsync(ada);
        second.Ticks(3);
        (second.Get(again).Outfit is null || second.Get(again).Outfit!.Shown.Count == 0).ShouldBeTrue("statuses are not saved, so neither is the look");
        (second.Get(again).Statuses?.Find(Visitor)).ShouldBeNull();
    }

    // ---- Ate Mylene: the bag inspection ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_bag_inspector_gives_cleared_inspection_five_percent_def_for_fifteen_minutes()
    {
        var rig = new QuestRig();
        var player = rig.Join(new GridCell(2, 7), Basement);   // where the ramp from the plaza arrives
        var sheet = rig.Get(player).Stats!;
        sheet.Modifiers.Add("test", DerivedStats.Def, ModifierOp.Flat, 200);   // a DEF large enough for 5% to show
        var before = sheet.Get(DerivedStats.Def);

        rig.Send(new TalkTo(player, rig.Npc("npc.bag_inspector")));
        rig.TickUntil(() => Shown(rig, player).Count > 0, what: "the inspector's greeting");
        Choose(rig, player, 0);
        Shown(rig, player).Last().NodeKey.ShouldBe("cleared");
        rig.TickUntil(() => rig.Of<StatusApplied>().Count > 0, what: "the sticker");

        var applied = rig.Of<StatusApplied>().ShouldHaveSingleItem();
        (applied.Target, applied.StatusId).ShouldBe((player, "status.cleared_inspection"));
        (applied.EndsAtMs - rig.InstanceOf(player).TickNumber * TickRate.IntervalMs).ShouldBeInRange(899_000, 900_000);
        var after = sheet.Get(DerivedStats.Def);
        after.ShouldBeGreaterThan(before);
        (after / before).ShouldBe(1.05, 0.006);

        Choose(rig, player, 0);   // "Goodbye"
        rig.Send(new TalkTo(player, rig.Npc("npc.bag_inspector")));
        rig.Ticks(3);
        Choose(rig, player, 0);
        rig.TickUntil(() => rig.Of<StatusApplied>().Count == 2, what: "a second sticker");
        rig.Of<StatusApplied>().Last().Change.ShouldBe(Game.Shared.Effects.StatusChange.Refreshed, "it does not stack");
        sheet.Get(DerivedStats.Def).ShouldBe(after);
    }

    // ---- Kuya Dodong: the plaza's safe zone -----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_monster_led_into_the_plazas_safe_zone_dies_for_nothing_and_the_roving_guard_is_shown_dealing_with_it()
    {
        var rig = new QuestRig();
        var sink = new RecordingSink();
        var watcher = rig.Join();                      // in the safe zone, beside the guide
        rig.Get(watcher).View = sink;
        rig.Ticks(3);
        var spill = rig.Instance.Entities.First(e => e.Kind == EntityKind.Monster && e.DefinitionId == "monster.gel_slime" && !e.Dead);
        var others = rig.Instance.Entities.Count(e => e.Kind == EntityKind.Monster && !e.Dead);

        spill.Cell = new GridCell(15, 11);   // inside the safe zone (x 8..17, y 7..13), as a chase would bring it
        rig.Ticks(3);

        spill.Dead.ShouldBeTrue();
        var slain = rig.Of<MonsterSlain>().ShouldHaveSingleItem();
        (slain.Monster, slain.MonsterId, slain.Guard).ShouldBe((spill.Id, "monster.gel_slime", (EntityId?)rig.Npc("npc.patrol_guard")));
        rig.Of<MonsterKilled>().ShouldBeEmpty("no kill credit: a quest counts kills by this event");
        rig.Of<ExpGained>().ShouldBeEmpty();
        rig.Of<ItemDropped>().ShouldBeEmpty();
        rig.Of<QuestProgressed>().ShouldBeEmpty();
        rig.Instance.Entities.Count(e => e.Kind == EntityKind.Monster && !e.Dead).ShouldBe(others - 1, "every monster outside the zone is left alone");
        var hit = sink.Deltas.SelectMany(d => d.Hits ?? []).ShouldHaveSingleItem();
        (hit.Attacker, hit.Target, hit.Result).ShouldBe((rig.Npc("npc.patrol_guard"), spill.Id, HitResults.Hit));
    }

    [Fact]
    public void A_map_that_does_not_say_slay_leaves_a_monster_in_its_safe_zone_alone()
    {
        var rig = new QuestRig();
        rig.Ticks(3);
        var skywalk = rig.World.GetInstance(Skywalk);
        var landing = Db.GetGrid(Skywalk).Zones.First(z => z.Kind == ZoneKinds.Safe).Area;
        var monster = skywalk.Entities.First(e => e.Kind == EntityKind.Monster && !e.Dead);
        monster.Cell = Enumerable.Range(landing.X, landing.W).SelectMany(x => Enumerable.Range(landing.Y, landing.H).Select(y => new GridCell(x, y)))
            .First(c => Db.GetGrid(Skywalk).IsWalkable(c.X, c.Y));
        rig.Ticks(5);
        monster.Dead.ShouldBeFalse("safe_zone_monsters is ignore unless a map says otherwise");
        rig.Of<MonsterSlain>().ShouldBeEmpty();
    }

    // ---- Mang Caloy: the night watchman ----------------------------------------------------------------------------------------------------------

    private static QuestRig At(long? utcMs, out WorldTime time)
    {
        time = new WorldTime();
        if (utcMs is { } now) time.Advance(now);
        var rig = new QuestRig(worldTime: time);
        rig.Ticks(3);
        return rig;
    }

    private static List<Entity> Watchmen(QuestRig rig) => rig.Instance.Entities.Where(e => e.Kind == EntityKind.Npc && e.DefinitionId == "npc.night_watchman").ToList();

    [Fact]
    public void The_watchman_is_on_the_plaza_from_ten_to_six_also_on_a_server_started_at_night()
    {
        var night = At(Night, out var time);
        Watchmen(night).ShouldHaveSingleItem().Cell.ShouldBe(new GridCell(9, 12));

        time.Advance(Cal.Mnl(2026, 12, 8, 5, 59, 59));
        night.Ticks(3);
        Watchmen(night).Count.ShouldBe(1);
        time.Advance(Cal.Mnl(2026, 12, 8, 6));
        night.Ticks(3);
        Watchmen(night).ShouldBeEmpty("06:00 is morning");
        time.Advance(Cal.Mnl(2026, 12, 8, 22));
        night.Ticks(3);
        Watchmen(night).Count.ShouldBe(1, "the next night");

        Watchmen(At(Day, out _)).ShouldBeEmpty();
        Watchmen(At(null, out _)).ShouldBeEmpty("a server that does not know the time yet shows nobody who keeps a schedule");
        At(Day, out _).Instance.Entities.Count(e => e.Kind == EntityKind.Npc).ShouldBe(5, "the plaza's other five are always there");
    }

    [Fact]
    public void His_thermos_sells_only_while_he_is_there()
    {
        var rig = At(Night, out var time);
        var player = rig.Join();
        rig.Send(new TalkTo(player, Watchmen(rig).Single().Id));
        rig.TickUntil(() => Shown(rig, player).Count > 0, what: "the watchman's greeting");
        Choose(rig, player, 0);
        var shop = rig.Of<ShopOpened>().ShouldHaveSingleItem();
        shop.ShopId.ShouldBe("shop.night_thermos");
        shop.Stock.ShouldBe([new ShopStockRecord("item.barako_cup", 25), new ShopStockRecord("item.boiled_peanuts", 15), new ShopStockRecord("item.night_crackers", 8)]);
        rig.Get(player).OpenShopId.ShouldBe("shop.night_thermos");

        time.Advance(Cal.Mnl(2026, 12, 8, 6));
        rig.Ticks(4);
        Watchmen(rig).ShouldBeEmpty();
        rig.Of<DialogueEnded>().Last(e => e.Player == player).Reason.ShouldBe(DialogueEndReasons.NpcGone);
        (rig.Get(player).OpenService, rig.Get(player).OpenShopId).ShouldBe(((string?)null, (string?)null), "the shop closed with him");

        rig.Send(new ShopBuy(player, "item.barako_cup", 1));
        rig.Ticks(3);
        rig.Of<ItemRefused>().ShouldContain(e => e.Player == player && e.Intent == MessageTypes.ShopBuy, "nothing is sold by day");
        rig.Count(player, "item.barako_cup").ShouldBe(0);
    }

    // ---- every new cross-reference is checked at load --------------------------------------------------------------------------------------------

    public static TheoryData<string, string, string, string, string, string> BadContent => new()
    {
        { "a status shows an unknown outfit", "statuses/visitor_pass.yaml", "shown_outfit: outfit.visitor_vest", "shown_outfit: outfit.visitor_west", ValidationCodes.RefMissing, "shown_outfit" },
        { "a status shows something that is no outfit", "statuses/visitor_pass.yaml", "shown_outfit: outfit.visitor_vest", "shown_outfit: item.company_id", ValidationCodes.RefMissing, "shown_outfit" },
        { "an npc keeps an unknown schedule", "npcs/night_watchman.yaml", "schedule_id: schedule.night_shift", "schedule_id: schedule.night_shifts", ValidationCodes.RefMissing, "schedule_id" },
        { "has_equipped names an unknown item", "dialogue/gatekeeper_check.yaml", "item_id: item.company_id", "item_id: item.company_idd", ValidationCodes.RefMissing, "nodes.check.choices[0].conditions[0].item_id" },
        { "has_equipped names no slot of the game", "dialogue/gatekeeper_check.yaml", "item_id: item.company_id", "slot: finger", ValidationCodes.VocabUnknown, "nodes.check.choices[0].conditions[0].slot" },
        { "has_equipped names neither item nor slot", "dialogue/gatekeeper_check.yaml", "item_id: item.company_id", "slot: \"\"", ValidationCodes.DialogueInvalid, "nodes.check.choices[0].conditions[0]" },
        { "a wait longer than a minute", "dialogue/gatekeeper_check.yaml", "min_ms: 5000", "min_ms: 60001", ValidationCodes.DialogueInvalid, "nodes.logbook.min_ms" },
        { "a negative wait", "dialogue/gatekeeper_check.yaml", "min_ms: 5000", "min_ms: -1", ValidationCodes.DialogueInvalid, "nodes.logbook.min_ms" },
        { "an unknown safe zone rule", "maps/starter_meadow.yaml", "safe_zone_monsters: slay", "safe_zone_monsters: smite", ValidationCodes.VocabUnknown, "safe_zone_monsters" },
        { "a guard that is no npc", "maps/starter_meadow.yaml", "safe_zone_guard_npc_id: npc.patrol_guard", "safe_zone_guard_npc_id: npc.patrol_gard", ValidationCodes.RefMissing, "safe_zone_guard_npc_id" },
        { "a guard that stands on another map", "maps/starter_meadow.yaml", "safe_zone_guard_npc_id: npc.patrol_guard", "safe_zone_guard_npc_id: npc.gatekeeper", ValidationCodes.MapRuleInvalid, "safe_zone_guard_npc_id" },
        { "a guard without the rule", "maps/starter_meadow.yaml", "safe_zone_monsters: slay", "safe_zone_monsters: ignore", ValidationCodes.MapRuleInvalid, "safe_zone_guard_npc_id" },
        { "slay on a map without a safe zone", "maps/thistle_hollow.yaml", "grid_file: thistle_hollow.grid.json", "safe_zone_monsters: slay\ngrid_file: thistle_hollow.grid.json", ValidationCodes.MapRuleInvalid, "safe_zone_monsters" },
    };

    [Theory]
    [MemberData(nameof(BadContent))]
    public void A_wrong_reference_or_value_is_an_error_at_load_with_its_file_and_path(string what, string file, string from, string to, string code, string path)
    {
        using var temp = new GuardTempContent();
        temp.Edit(file, from, to);
        var issue = temp.Validate().Issues.Where(i => i.Severity == ValidationSeverity.Error && i.Code == code && i.Path == path).ToList();
        issue.Count.ShouldBe(1, what);
        issue[0].File.ShouldBe(file, what);
    }

    public static TheoryData<string, string, string, string> BadGrids => new()
    {
        { "unknown dialogue", "office", ValidationCodes.RefMissing, "zones[0].dialogue_id" },
        { "unknown npc", "office", ValidationCodes.RefMissing, "zones[0].npc_id" },
        { "npc of another map", "office", ValidationCodes.GridZoneInvalid, "zones[0].npc_id" },
        { "no dialogue", "office", ValidationCodes.GridZoneInvalid, "zones[0].dialogue_id" },
        { "no npc", "office", ValidationCodes.GridZoneInvalid, "zones[0].npc_id" },
        { "safe zone with a dialogue", "office", ValidationCodes.GridZoneInvalid, "zones[1].dialogue_id" },
        { "spawn in the safe zone", "plaza", ValidationCodes.MapRuleInvalid, "safe_zone_monsters" },
    };

    [Theory]
    [MemberData(nameof(BadGrids))]
    public void A_checkpoint_or_a_slay_rule_that_cannot_work_on_its_grid_is_an_error_at_load(string what, string map, string code, string path)
    {
        using var temp = new GuardTempContent();
        temp.EditGrid(map == "office" ? "office_floor.grid.json" : "starter_meadow.grid.json", grid => what switch
        {
            "unknown dialogue" => grid with { Zones = Zone(grid, 0, z => z with { DialogueId = "dialogue.gatekeeper_chek" }) },
            "unknown npc" => grid with { Zones = Zone(grid, 0, z => z with { NpcId = "npc.gatekeper" }) },
            "npc of another map" => grid with { Zones = Zone(grid, 0, z => z with { NpcId = "npc.guide" }) },
            "no dialogue" => grid with { Zones = Zone(grid, 0, z => z with { DialogueId = null }) },
            "no npc" => grid with { Zones = Zone(grid, 0, z => z with { NpcId = null }) },
            "safe zone with a dialogue" => grid with { Zones = Zone(grid, 1, z => z with { DialogueId = Check }) },
            "spawn in the safe zone" => grid with { Zones = Zone(grid, 0, z => z with { Area = new GridRect(8, 7, 10, 12) }) },   // down to row 18: into the Coffee Spills' field
            _ => throw new ArgumentOutOfRangeException(nameof(what)),
        });
        var hits = temp.Validate().Issues.Where(i => i.Severity == ValidationSeverity.Error && i.Code == code && i.Path == path).ToList();
        hits.Count.ShouldBe(1, what);
    }

    private static GridZone[] Zone(MapGridFile grid, int index, Func<GridZone, GridZone> change) => grid.Zones.Select((z, i) => i == index ? change(z) : z).ToArray();

    [Theory]
    [InlineData("statuses/visitor_pass.yaml", "shown_outfit:", "shown_outfitt:")]
    [InlineData("npcs/night_watchman.yaml", "schedule_id:", "schedule:")]
    [InlineData("maps/starter_meadow.yaml", "safe_zone_monsters:", "safe_zone_monster:")]
    [InlineData("dialogue/gatekeeper_check.yaml", "min_ms: 5000", "min_seconds: 5")]
    [InlineData("dialogue/gatekeeper_check.yaml", "type: has_equipped", "type: is_wearing")]
    public void A_misspelt_field_or_condition_type_does_not_load(string file, string from, string to)
    {
        using var temp = new GuardTempContent();
        temp.Edit(file, from, to);
        var load = ContentLoader.Load(temp.Root);
        load.Database.ShouldBeNull();
        load.Errors.ShouldContain(e => e.File == file);
    }

    [Fact]
    public void The_new_texts_fit_the_layout_limits_of_the_setting()
    {
        // ADR-005 point 6: a name of at most 24 characters with no word over 15 letters, a dialogue line 158, a choice 39, a status description 68, an outfit's 71, an item's 147.
        string[] npcs = ["npc.gatekeeper", "npc.bag_inspector", "npc.patrol_guard", "npc.night_watchman"];
        string[] items = ["item.company_id", "item.barako_cup", "item.boiled_peanuts", "item.night_crackers"];
        string[] statuses = ["status.cleared_inspection", Visitor];
        var names = npcs.SelectMany(id => new[] { Db.Npcs.Get(id).Name, Db.Npcs.Get(id).Title! }).Concat(items.Select(id => Db.Items.Get(id).Name))
            .Concat(statuses.Select(id => Db.Statuses.Get(id).Name)).Append(Db.Outfits.Get(Vest).Name).Append(Db.Shops.Get("shop.night_thermos").Name);
        foreach (var name in names)
        {
            name.Length.ShouldBeLessThanOrEqualTo(24, name);
            name.Split(' ').Max(w => w.Count(char.IsLetter)).ShouldBeLessThanOrEqualTo(15, name);
        }
        foreach (var id in items) Db.Items.Get(id).Description!.Length.ShouldBeLessThanOrEqualTo(147, id);
        foreach (var id in statuses) Db.Statuses.Get(id).Description!.Length.ShouldBeLessThanOrEqualTo(68, id);
        Db.Outfits.Get(Vest).Description!.Length.ShouldBeLessThanOrEqualTo(71);
        foreach (var id in new[] { Check, "dialogue.bag_inspector_intro", "dialogue.patrol_guard_intro", "dialogue.night_watchman_intro", "dialogue.receptionist_intro" })
            foreach (var (key, node) in Db.Dialogue.Get(id).Nodes)
            {
                node.Text.Length.ShouldBeLessThanOrEqualTo(158, id + " " + key);
                foreach (var choice in node.Choices) choice.Text.Length.ShouldBeLessThanOrEqualTo(39, id + " " + key + ": " + choice.Text);
            }
    }

    [Fact]
    public void The_front_desk_hands_out_the_company_id_the_turnstile_checks()
    {
        var rig = new QuestRig();
        var player = rig.Join(new GridCell(21, 27), Office);   // beside the front desk, north of the turnstile lane
        rig.Send(new TalkTo(player, rig.Npc("npc.receptionist")));
        rig.TickUntil(() => Shown(rig, player).Count > 0, what: "Ate Joy");
        var greet = Db.Dialogue.Get("dialogue.receptionist_intro").Nodes["greet"];
        var index = greet.Choices.Select((c, i) => (c, i)).Single(c => c.c.Actions.OfType<GiveItemAction>().Any(g => g.ItemId == CompanyId)).i;
        Shown(rig, player).Last().Choices.Select(c => c.Index).ShouldContain(index);
        Choose(rig, player, index);
        rig.Ticks(2);
        rig.Count(player, CompanyId).ShouldBe(1);
        Shown(rig, player).Last().NodeKey.ShouldBe("id_issued");
    }
}

/// <summary>A copy of the repository's content in a temporary folder, to break one thing in and validate (T-1017).</summary>
internal sealed class GuardTempContent : IDisposable
{
    public readonly string Root = Path.Combine(Path.GetTempPath(), "t1017_" + Guid.NewGuid().ToString("N"), "content");

    public GuardTempContent()
    {
        var from = Path.Combine(TestGrids.RepoRoot(), "content");
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(Root, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    public void Edit(string relative, string from, string to)
    {
        var path = Path.Combine(Root, relative);
        var text = File.ReadAllText(path).Replace("\r\n", "\n");
        text.ShouldContain(from);
        var at = text.IndexOf(from, StringComparison.Ordinal);
        File.WriteAllText(path, text[..at] + to + text[(at + from.Length)..]);
    }

    public void EditGrid(string name, Func<MapGridFile, MapGridFile> change)
    {
        var path = Path.Combine(Root, "maps", name);
        File.WriteAllText(path, GridFileJson.Write(change(GridFileJson.Read(File.ReadAllText(path)))));
    }

    public ValidationReport Validate()
    {
        var load = ContentLoader.Load(Root);
        load.Errors.ShouldBeEmpty(string.Join("\n", load.Errors));
        var keys = AssetManifest.LoadKeys(AssetManifest.PathFor(Path.Combine(TestGrids.RepoRoot(), "themes"), "default"));
        return ContentValidator.Validate(load.Database!, Root, keys);
    }

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(Root)!, recursive: true);
}
