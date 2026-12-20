using System.Text;
using Game.Content.Validation;
using Game.Server.Net;
using Game.Server.World;
using Game.Server.World.Aoi;
using Game.Server.World.Vending;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Guards;
using Game.Tests.World;

namespace Game.Tests.Vending;

/// <summary>T-1024 on the wire (the four intents, the two answers, the sign on an entity, and what is malformed) and in the content (the skill, the plaza's zone, and a zone that cannot work).</summary>
public class StallWireAndContentTests
{
    private static string Json(ClientMessage m) => Encoding.UTF8.GetString(ProtocolJson.ToBytes(m));

    private static string Json(ServerMessage m) => Encoding.UTF8.GetString(ProtocolJson.ToBytes(m));

    private static ClientMessage Client(string json) => ProtocolJson.ReadClient(Encoding.UTF8.GetBytes(json)).Message.ShouldNotBeNull(json);

    private static ServerMessage Server(string json) => ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(json)).Message.ShouldNotBeNull(json);

    // ---- the wire ------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_four_intents_are_written_and_read_back_and_none_carries_a_price_to_pay()
    {
        var open = """{"type":"stall_open","stall":{"sign":"gear","items":[[17,3,250],[21,1,9000]]}}""";
        Json(new StallOpenMessage(StallSigns.Gear, [new StallOfferRecord(17, 3, 250), new StallOfferRecord(21, 1, 9000)])).ShouldBe(open);
        var read = Client(open).ShouldBeOfType<StallOpenMessage>();
        read.Sign.ShouldBe(StallSigns.Gear);
        read.Items.ShouldBe([new StallOfferRecord(17, 3, 250), new StallOfferRecord(21, 1, 9000)]);

        Json(new StallCloseMessage()).ShouldBe("""{"type":"stall_close"}""");
        Client("""{"type":"stall_close"}""").ShouldBeOfType<StallCloseMessage>();

        Json(new StallViewMessage(42)).ShouldBe("""{"type":"stall_view","target":42}""");
        Client("""{"type":"stall_view","target":42}""").ShouldBe(new StallViewMessage(42));

        var buy = """{"type":"stall_buy","stall":{"target":42,"id":7,"entry":17,"quantity":2}}""";
        Json(new StallBuyMessage(42, 7, 17, 2)).ShouldBe(buy);
        Client(buy).ShouldBe(new StallBuyMessage(42, 7, 17, 2));
        buy.ShouldNotContain("price");   // the server charges its listing's price
        Client("""{"type":"stall_buy","stall":{"target":42,"id":7,"entry":17,"quantity":2,"price":1,"total":1}}""").ShouldBe(new StallBuyMessage(42, 7, 17, 2), "a price a client adds is not even read");
    }

    [Theory]
    [InlineData("""{"type":"stall_open"}""")]
    [InlineData("""{"type":"stall_open","stall":7}""")]
    [InlineData("""{"type":"stall_open","stall":{"items":[[1,1,1]]}}""")]
    [InlineData("""{"type":"stall_open","stall":{"sign":"","items":[[1,1,1]]}}""")]
    [InlineData("""{"type":"stall_open","stall":{"sign":"general"}}""")]
    [InlineData("""{"type":"stall_open","stall":{"sign":"general","items":[[1,1]]}}""")]
    [InlineData("""{"type":"stall_open","stall":{"sign":"general","items":[[1,1,1,1]]}}""")]
    [InlineData("""{"type":"stall_open","stall":{"sign":"general","items":[[1,"1",1]]}}""")]
    [InlineData("""{"type":"stall_open","stall":{"sign":"general","items":[[1,1.5,1]]}}""")]
    [InlineData("""{"type":"stall_open","stall":{"sign":"general","items":[{"entry":1}]}}""")]
    [InlineData("""{"type":"stall_view"}""")]
    [InlineData("""{"type":"stall_view","target":"42"}""")]
    [InlineData("""{"type":"stall_buy"}""")]
    [InlineData("""{"type":"stall_buy","stall":{"target":42,"id":7,"entry":17}}""")]
    [InlineData("""{"type":"stall_buy","stall":{"target":42,"id":7,"quantity":1}}""")]
    [InlineData("""{"type":"stall_buy","stall":{"target":42,"id":7,"entry":17,"quantity":"2"}}""")]
    [InlineData("""{"type":"stall_buy","target":42,"entry":17,"quantity":2}""")]
    public void A_stall_intent_of_the_wrong_shape_is_malformed(string json) =>
        ProtocolJson.ReadClient(Encoding.UTF8.GetBytes(json)).Error.ShouldBe(ByeReasons.Malformed);

    [Fact]
    public void A_stall_open_takes_no_more_lines_than_the_parser_allows()
    {
        string Lines(int n) => """{"type":"stall_open","stall":{"sign":"general","items":[""" + string.Join(",", Enumerable.Range(1, n).Select(i => $"[{i},1,1]")) + "]}}";
        Client(Lines(StallOpenMessage.MostItems)).ShouldBeOfType<StallOpenMessage>().Items.Count.ShouldBe(StallOpenMessage.MostItems);
        ProtocolJson.ReadClient(Encoding.UTF8.GetBytes(Lines(StallOpenMessage.MostItems + 1))).Error.ShouldBe(ByeReasons.Malformed);
    }

    [Fact]
    public void The_owners_stall_and_a_buyers_view_are_written_and_read_back()
    {
        var rules = new StallRulesRecord(10, 12, 1_000_000, 5_000_000, 100, 5, 28_800);
        var own = new StallMessage(true, 7, StallSigns.Gear, [new StallItemRecord(17, "item.iron_blade", 1, 900, ["item.gelcap_card"], 4, "Ada"), new StallItemRecord(21, "item.healing_draught", 3, 25)],
            855, rules, StallNotices.Sold, null, 855);
        var json = Json(own);
        json.ShouldBe("""{"type":"stall","stall":{"open":true,"id":7,"sign":"gear","proceeds":855,"notice":"sold","amount":855,"rules":{"min_level":10,"max_listings":12,"max_price":1000000,"max_value":5000000,"fee":100,"tax_percent":5,"offline_seconds":28800},"items":[{"entry":17,"item":"item.iron_blade","quantity":1,"price":900,"cards":["item.gelcap_card"],"refine":4,"crafter":"Ada"},{"entry":21,"item":"item.healing_draught","quantity":3,"price":25}]}}""");
        var back = Server(json).ShouldBeOfType<StallMessage>();
        (back.Open, back.Stall, back.Sign, back.Proceeds, back.Rules, back.Notice, back.Reason, back.Amount).ShouldBe((true, 7, StallSigns.Gear, 855, rules, StallNotices.Sold, null, 855));
        back.Items.Count.ShouldBe(2);
        (back.Items[0].Entry, back.Items[0].Item, back.Items[0].Quantity, back.Items[0].Price, back.Items[0].Refine, back.Items[0].Crafter).ShouldBe((17, "item.iron_blade", 1, 900, 4, "Ada"));
        back.Items[0].Cards.ShouldBe(["item.gelcap_card"]);
        back.Items[1].ShouldBe(new StallItemRecord(21, "item.healing_draught", 3, 25));

        var closed = Json(new StallMessage(false, 0, null, [], 0, rules, StallNotices.Closed, StallEnds.Expired, 95));
        closed.ShouldStartWith("""{"type":"stall","stall":{"open":false,"proceeds":0,"notice":"closed","reason":"expired","amount":95,"rules":""");
        var gone = Server(closed).ShouldBeOfType<StallMessage>();
        (gone.Open, gone.Stall, gone.Sign, gone.Items.Count, gone.Reason).ShouldBe((false, 0, null, 0, StallEnds.Expired));

        var shown = new StallShownMessage(42, "Ada", 7, StallSigns.General, [new StallItemRecord(21, "item.healing_draught", 3, 25)]);
        var view = Json(shown);
        view.ShouldBe("""{"type":"stall_shown","stall":{"target":42,"name":"Ada","id":7,"sign":"general","open":true,"items":[{"entry":21,"item":"item.healing_draught","quantity":3,"price":25}]}}""");
        view.ShouldNotContain("proceeds");
        var seen = Server(view).ShouldBeOfType<StallShownMessage>();
        (seen.Target, seen.Name, seen.Stall, seen.Sign, seen.Open).ShouldBe((42, "Ada", 7, StallSigns.General, true));
        seen.Items.ShouldHaveSingleItem().ShouldBe(new StallItemRecord(21, "item.healing_draught", 3, 25));
    }

    [Theory]
    [InlineData("""{"type":"stall"}""")]
    [InlineData("""{"type":"stall","stall":7}""")]
    [InlineData("""{"type":"stall","stall":{"open":false,"proceeds":0,"items":[]}}""")]                                  // no rules
    [InlineData("""{"type":"stall","stall":{"open":true,"rules":{},"items":[{"entry":1,"quantity":1,"price":1}]}}""")]   // an item without its id
    [InlineData("""{"type":"stall_shown"}""")]
    [InlineData("""{"type":"stall_shown","stall":{"name":"Ada","id":7,"sign":"general","items":[]}}""")]
    [InlineData("""{"type":"stall_shown","stall":{"target":42,"id":7,"sign":"general","items":[]}}""")]
    public void A_stall_answer_of_the_wrong_shape_is_malformed(string json) =>
        ProtocolJson.ReadServer(Encoding.UTF8.GetBytes(json)).Error.ShouldBe(ByeReasons.Malformed);

    [Fact]
    public void An_entity_with_an_open_stall_carries_its_sign_and_a_change_says_when_it_opens_or_closes()
    {
        var vendor = new EntityRecord(42, EntityKinds.Player, "job.accounts_payable", new GridCell(12, 13), Directions.S, null, 0, 1, Stall: StallSigns.Supplies);
        var plain = vendor with { Stall = null };
        var snapshot = Json(new SnapshotMessage(1, "map.starter_meadow", 42, [vendor, plain]));
        snapshot.ShouldContain("""{"id":42,"kind":"player","display_key":"job.accounts_payable","cell":[12,13],"facing":"s","hp":1,"stall":"supplies"}""");
        snapshot.ShouldContain("""{"id":42,"kind":"player","display_key":"job.accounts_payable","cell":[12,13],"facing":"s","hp":1}""", customMessage: "left out when there is none");
        var read = Server(snapshot).ShouldBeOfType<SnapshotMessage>();
        read.Entities.Select(e => e.Stall).ShouldBe([StallSigns.Supplies, null]);

        var delta = Json(new DeltaMessage(2, [], [new ChangeRecord(42, ChangedFields.Stall, default, null, null, 0, null, Stall: StallSigns.Gear), new ChangeRecord(43, ChangedFields.Stall, default, null, null, 0, null)], []));
        delta.ShouldContain("""{"id":42,"stall":"gear"}""");
        delta.ShouldContain("""{"id":43,"stall":null}""");
        var changes = Server(delta).ShouldBeOfType<DeltaMessage>().Changed;
        changes.Select(c => (c.Fields, c.Stall)).ShouldBe([(ChangedFields.Stall, StallSigns.Gear), (ChangedFields.Stall, null)]);
        ((int)ViewFields.Stall).ShouldBe((int)ChangedFields.Stall, "the gateway casts one to the other");
    }

    [Fact]
    public void The_wire_records_carry_display_data_and_the_servers_rules_only()
    {
        var limits = new VendingBalanceDef { MinBaseLevel = 3, MaxListings = 4, MaxUnitPrice = 50, MaxStallValue = 60, OpenFee = 7, TaxPercent = 8, Range = 2, OfflineLimitSeconds = 9 };
        StallWire.Rules(limits).ShouldBe(new StallRulesRecord(3, 4, 50, 60, 7, 8, 9));
        var entry = new Game.Shared.Items.InventoryEntry(17, "item.iron_blade", 1) { Refine = 2, Crafter = Guid.NewGuid() };
        var open = new StallSnapshot(true, 5, StallSigns.Gear, [new StallLine(entry, 1, 40)], 123, limits);
        var own = StallWire.Own(open, null, StallNotices.Sold, null, 38);
        (own.Open, own.Stall, own.Sign, own.Proceeds, own.Notice, own.Amount).ShouldBe((true, 5, StallSigns.Gear, 123, StallNotices.Sold, 38));
        own.Items.ShouldHaveSingleItem().ShouldBe(new StallItemRecord(17, "item.iron_blade", 1, 40, null, 2, null), "an id nobody resolves shows no name; the id itself is never sent");
        var closed = StallWire.Own(new StallSnapshot(false, 5, StallSigns.Gear, [], 9, limits), null);
        (closed.Open, closed.Stall, closed.Sign, closed.Proceeds).ShouldBe((false, 0, null, 9));
    }

    // ---- the content ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_game_has_the_skill_on_accounts_payable_and_a_stall_zone_inside_the_plazas_safe_zone()
    {
        var db = TestGrids.SampleContent;
        var skill = db.Skills.Get("skill.plaza_vending_stall");
        var effect = skill.Effects.ShouldHaveSingleItem().ShouldBeOfType<OpenServiceEffect>();
        effect.Service.ShouldBe(ServiceIds.Vending);
        ServiceIds.BySkill.Contains(ServiceIds.Vending).ShouldBeTrue();
        skill.Name.Length.ShouldBeLessThanOrEqualTo(14, "ADR-005 point 6: a skill name");
        skill.Name.Split(' ').ShouldAllBe(word => word.Length <= 9);
        skill.Description!.Length.ShouldBeLessThanOrEqualTo(85);
        db.Jobs.Get("job.accounts_payable").Skills.ShouldContain(s => s.SkillId == skill.Id && s.MaxLevel == 1);
        db.Jobs.All.Count(j => j.Skills.Any(s => s.SkillId == skill.Id)).ShouldBe(1, "one job's kit");

        var plaza = db.GetGrid(db.Balance.NewCharacter.StartMapId);
        var stall = plaza.Zones.Single(z => z.Kind == ZoneKinds.Stall).Area;
        stall.ShouldBe(new GridRect(10, 13, 6, 1));
        var safe = plaza.Zones.Single(z => z.Kind == ZoneKinds.Safe).Area;
        for (var x = stall.X; x < stall.X + stall.W; x++)
        {
            safe.Contains(x, stall.Y).ShouldBeTrue("a stall cannot be attacked");
            plaza.IsWalkable(x, stall.Y).ShouldBeTrue();
            plaza.Npcs.ShouldNotContain(n => n.Cell.X == x && n.Cell.Y == stall.Y, "no NPC stands in the stalls' row");
            plaza.Warps.ShouldNotContain(w => w.Cell.X == x && w.Cell.Y == stall.Y);
        }
        db.Grids.Values.Where(g => g.MapId != plaza.MapId).SelectMany(g => g.Zones).ShouldNotContain(z => z.Kind == ZoneKinds.Stall, "v1: the plaza only");
        var v = db.Balance.Vending;
        (v.MinBaseLevel, v.MaxListings, v.MaxUnitPrice, v.MaxStallValue, v.OpenFee, v.TaxPercent, v.Range, v.OfflineLimitSeconds).ShouldBe((10, 12, 1_000_000, 5_000_000, 100, 5, 3, 28_800));
        v.MinBaseLevel.ShouldBeLessThanOrEqualTo(db.Jobs.Get("job.accounts_payable").Requirements.MinBaseLevel, "whoever has the skill may use it");
    }

    public static TheoryData<string, string> BadZones => new()
    {
        { "outside the safe zone", "zones[1].area" },
        { "half outside the safe zone", "zones[1].area" },
        { "with a dialogue", "zones[1].dialogue_id" },
    };

    [Theory]
    [MemberData(nameof(BadZones))]
    public void A_stall_zone_that_is_not_inside_a_safe_zone_or_carries_a_dialogue_is_an_error_at_load(string what, string path)
    {
        using var temp = new GuardTempContent();
        temp.EditGrid("starter_meadow.grid.json", grid =>
        {
            var index = grid.Zones.ToList().FindIndex(z => z.Kind == ZoneKinds.Stall);
            index.ShouldBe(1, "the paths below name it");
            return grid with
            {
                Zones = grid.Zones.Select((z, i) => i != index ? z : what switch
                {
                    "outside the safe zone" => z with { Area = new GridRect(30, 20, 3, 1) },
                    "half outside the safe zone" => z with { Area = new GridRect(16, 13, 4, 1) },
                    _ => z with { DialogueId = "dialogue.gatekeeper_check" },
                }).ToArray(),
            };
        });
        var hits = temp.Validate().Issues.Where(i => i.Severity == ValidationSeverity.Error && i.Code == ValidationCodes.GridZoneInvalid && i.Path == path).ToList();
        hits.Count.ShouldBe(1, what);
        hits[0].File.ShouldEndWith("starter_meadow.grid.json");
    }

    [Fact]
    public void A_stall_zone_is_found_by_cell_and_only_a_stall_zone_counts()
    {
        var plaza = TestGrids.SampleContent.GetGrid("map.starter_meadow");
        Game.Server.World.Inventory.InventorySystem.InStallZone(plaza, new GridCell(10, 13)).ShouldBeTrue();
        Game.Server.World.Inventory.InventorySystem.InStallZone(plaza, new GridCell(15, 13)).ShouldBeTrue();
        Game.Server.World.Inventory.InventorySystem.InStallZone(plaza, new GridCell(16, 13)).ShouldBeFalse("the safe zone, but not the stalls' row");
        Game.Server.World.Inventory.InventorySystem.InStallZone(plaza, new GridCell(12, 12)).ShouldBeFalse();
        Game.Server.World.Inventory.InventorySystem.InStallZone(TestGrids.SampleContent.GetGrid("map.office_floor"), new GridCell(24, 31)).ShouldBeFalse();
    }
}
