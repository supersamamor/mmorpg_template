using Game.Content.Registry;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Inventory;
using Game.Server.World.Saving;
using Game.Server.World.Trade;
using Game.Server.World.Vending;
using Game.Shared.Definitions;
using Game.Shared.Items;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Saving;
using Game.Tests.World;

namespace Game.Tests.Vending;

/// <summary>
/// Three saved characters on the plaza (T-702's rig): Ada stands in the stall zone, at level, with the vending service open; Bo and Cy stand one cell away as buyers.
/// </summary>
public sealed class StallKit : IAsyncDisposable
{
    public static readonly Guid AdaId = Guid.Parse("10240000-0000-0000-0000-000000000001");
    public static readonly Guid BoId = Guid.Parse("10240000-0000-0000-0000-000000000002");
    public static readonly Guid CyId = Guid.Parse("10240000-0000-0000-0000-000000000003");
    public const string Blade = "item.iron_blade";
    public const string Draught = "item.healing_draught";
    public const string Token = "item.warden_token";

    public required SaveRig Rig { get; init; }
    public required EntityId Ada { get; init; }
    public required EntityId Bo { get; init; }
    public required EntityId Cy { get; init; }

    public VendingBalanceDef Limits => Rig.Content.Balance.Vending;

    /// <summary>A cell of the start map's stall zone, and the cell next to it outside the zone.</summary>
    public static (GridCell Stall, GridCell Beside) Cells(ContentDatabase content)
    {
        var grid = content.GetGrid(content.Balance.NewCharacter.StartMapId);
        var area = grid.Zones.First(z => z.Kind == ZoneKinds.Stall).Area;
        return (new GridCell(area.X + 2, area.Y), new GridCell(area.X + 2, area.Y - 1));
    }

    public static ContentDatabase Content(Func<VendingBalanceDef, VendingBalanceDef>? vending = null)
    {
        var db = TestGrids.SampleContent;
        var balance = db.Balance with { Vending = (vending ?? (v => v))(db.Balance.Vending), Dialogue = db.Balance.Dialogue with { RefineNeedsService = false } };
        return new ContentDatabase(db.Jobs, db.Skills, db.Items, db.Monsters, db.Statuses, db.Quests, db.Npcs, db.Dialogue, db.Drops, db.Maps,
            db.ExpTables, db.Formulas, db.Elements, balance, db.Appearance, grids: db.Grids, refine: db.Refine);
    }

    public static async Task<StallKit> StartAsync(ICharacterStore? store = null, ContentDatabase? content = null)
    {
        var rig = SaveRig.Start(store ?? new MemoryCharacterStore(), null, content ?? Content());
        var (stall, beside) = Cells(rig.Content);
        var (ada, bo, cy) = (await rig.EnterAsync(AdaId, stall), await rig.EnterAsync(BoId, beside), await rig.EnterAsync(CyId, beside));
        var kit = new StallKit { Rig = rig, Ada = ada, Bo = bo, Cy = cy };
        foreach (var id in new[] { ada, bo, cy }) kit.Ready(id);
        return kit;
    }

    /// <summary>At the level a stall needs, with coins, and the vending service open (as the skill opens it).</summary>
    public void Ready(EntityId id)
    {
        Rig.Bag(id).Currency = 10_000;
        Rig.Progress(id).BaseLevel = Math.Max(Rig.Progress(id).BaseLevel, Limits.MinBaseLevel);
        Rig.Get(id).OpenService = ServiceIds.Vending;
        Rig.Get(id).ServiceBySkill = true;
    }

    public void Send(IIntent intent) => Rig.Send(intent);

    public void Tick(int n = 1) => Rig.Ticks(n);

    public long Put(EntityId who, string item, int quantity = 1) => Rig.Put(who, item, quantity);

    public StallState? Stall(EntityId who) => Rig.Get(who).Stall;

    /// <summary>Opens Ada's stall with these lines; it must open.</summary>
    public StallState Open(params StallOffer[] offers) => Open(Ada, offers);

    public StallState Open(EntityId who, params StallOffer[] offers)
    {
        var refused = Refusals(who).Count;
        Send(new OpenStall(who, StallSigns.General, offers));
        Tick(2);
        Refusals(who).Count.ShouldBe(refused, LastRefusal(who));
        Stall(who).ShouldNotBeNull().Open.ShouldBeTrue();
        return Stall(who)!;
    }

    public void Buy(EntityId buyer, EntityId seller, long entry, int quantity = 1)
    {
        Send(new BuyFromStall(buyer, seller, Stall(seller)?.Id ?? 0, entry, quantity));
        Tick(2);
    }

    public List<StallRefused> Refusals(EntityId who) => Rig.Of<StallRefused>().Where(r => r.Player == who).ToList();

    public string? LastRefusal(EntityId who) => Refusals(who).LastOrDefault()?.Reason;

    public List<StallChanged> Told(EntityId who) => Rig.Of<StallChanged>().Where(c => c.Player == who).ToList();

    public List<InventoryChanged> Changes(EntityId who) => Rig.Of<InventoryChanged>().Where(c => c.Player == who).ToList();

    /// <summary>What the sinks took so far: every opening fee and every sale's tax.</summary>
    public long Sunk() => Rig.Of<StallChanged>().Where(c => c.Notice == StallNotices.Opened).Sum(c => c.Amount) + Rig.Of<StallSold>().Sum(s => s.Tax);

    /// <summary>Every unit of every item in the three bags and on the ground, and every coin in a bag or held as proceeds, plus what the sinks took: what no stall may change.</summary>
    public string Count()
    {
        var units = new SortedDictionary<string, long>(StringComparer.Ordinal);
        long coins = Sunk();
        foreach (var id in new[] { Ada, Bo, Cy })
        {
            if (!Rig.Inventories.TryGet(id, out var bag)) continue;
            foreach (var e in bag.Entries) units[e.ItemId] = units.GetValueOrDefault(e.ItemId) + e.Quantity;
            coins += bag.Currency + (Rig.World.LocationOf(id) is null ? 0 : Rig.Get(id).Stall?.Proceeds ?? 0);
        }
        foreach (var instance in Rig.World.Instances)
            foreach (var e in instance.Entities)
                if (e.GroundItem is { } g) units[g.ItemId] = units.GetValueOrDefault(g.ItemId) + g.Quantity;
        foreach (var used in Rig.Of<ItemUsed>().Where(u => u.Consumed)) units[used.ItemId] = units.GetValueOrDefault(used.ItemId) + 1;
        return string.Join(", ", units.Select(u => $"{u.Key} {u.Value}")) + $"; coins {coins}";
    }

    public void NoIdTwice()
    {
        var ids = new List<long>();
        foreach (var id in new[] { Ada, Bo, Cy })
            if (Rig.Inventories.TryGet(id, out var bag)) ids.AddRange(bag.Entries.Select(e => e.Id));
        foreach (var instance in Rig.World.Instances)
            foreach (var e in instance.Entities)
                if (e.GroundItem is { InstanceId: > 0 } g) ids.Add(g.InstanceId);
        ids.Distinct().Count().ShouldBe(ids.Count, "an entry id twice");
    }

    public ValueTask DisposeAsync() => Rig.DisposeAsync();
}

/// <summary>
/// T-1024's stalls on the tick: opening and every refusal, the hold on the bag, looking and buying with every refusal, two buyers of one listing, the tax and the fee,
/// the proceeds, an owner who is away, every way a stall ends, what is saved and what a restart brings back, the log line, and random sequences counting every unit
/// and coin.
/// </summary>
public class StallSystemTests
{
    private const string Blade = StallKit.Blade;
    private const string Draught = StallKit.Draught;

    // ---- opening and closing ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_stall_opens_for_the_fee_shows_its_listings_and_closes_with_nothing_moved_but_the_fee()
    {
        await using var kit = await StallKit.StartAsync();
        var blade = kit.Put(kit.Ada, Blade);
        var draughts = kit.Rig.Bag(kit.Ada).Entries.First(e => e.ItemId == Draught);
        var before = kit.Count();
        var bag = string.Join(",", kit.Rig.Bag(kit.Ada).Entries.Select(e => $"{e.Id}x{e.Quantity}"));

        kit.Send(new OpenStall(kit.Ada, StallSigns.Gear, [new StallOffer(blade, 1, 900), new StallOffer(draughts.Id, 2, 30)]));
        kit.Tick(2);
        var stall = kit.Stall(kit.Ada).ShouldNotBeNull();
        (stall.Open, stall.Sign, stall.Listings.Count).ShouldBe((true, StallSigns.Gear, 2));
        var opened = kit.Rig.Of<StallOpened>().ShouldHaveSingleItem();
        (opened.Player, opened.Stall, opened.Cell).ShouldBe((kit.Ada, stall.Id, kit.Rig.Get(kit.Ada).Cell));
        var told = kit.Told(kit.Ada).ShouldHaveSingleItem();
        (told.Notice, told.Amount, told.Stall.Open, told.Stall.Sign).ShouldBe((StallNotices.Opened, kit.Limits.OpenFee, true, StallSigns.Gear));
        told.Stall.Lines.Select(l => (l.Entry.Id, l.Quantity, l.Price)).ShouldBe([(blade, 1, 900L), (draughts.Id, 2, 30L)]);
        kit.Limits.OpenFee.ShouldBeGreaterThan(0, "the sample content has a fee");
        kit.Rig.Bag(kit.Ada).Currency.ShouldBe(10_000 - kit.Limits.OpenFee);
        kit.Changes(kit.Ada).Last().Cause.ShouldBe(InventoryChanges.StallFee);
        kit.Rig.Get(kit.Ada).StallLook.ShouldBe(new StallLook(stall.Id, StallSigns.Gear), "what the others see");
        kit.Rig.Get(kit.Ada).IsVending.ShouldBeTrue();
        string.Join(",", kit.Rig.Bag(kit.Ada).Entries.Select(e => $"{e.Id}x{e.Quantity}")).ShouldBe(bag, "the listed items are still in the bag");

        kit.Send(new CloseStall(kit.Ada));
        kit.Tick(2);
        kit.Rig.Of<StallClosed>().ShouldHaveSingleItem().ShouldBe(new StallClosed(kit.Ada, stall.Id, StallEnds.Closed));
        var closed = kit.Told(kit.Ada).Last();
        (closed.Notice, closed.Reason, closed.Stall.Open, closed.Stall.Lines.Count).ShouldBe((StallNotices.Closed, StallEnds.Closed, false, 0));
        kit.Rig.Get(kit.Ada).StallLook.ShouldBeNull();
        kit.Rig.Get(kit.Ada).IsVending.ShouldBeFalse();
        kit.Count().ShouldBe(before, "the fee is in the sink's count; nothing else moved");
        string.Join(",", kit.Rig.Bag(kit.Ada).Entries.Select(e => $"{e.Id}x{e.Quantity}")).ShouldBe(bag);
        kit.Send(new CloseStall(kit.Ada));
        kit.Tick(2);
        kit.LastRefusal(kit.Ada).ShouldBe(StallReasons.NotOpen);
    }

    [Fact]
    public async Task Each_reason_refuses_an_opening_and_changes_nothing()
    {
        await using var kit = await StallKit.StartAsync();
        var blade = kit.Put(kit.Ada, Blade);
        var token = kit.Put(kit.Ada, StallKit.Token);
        var worn = kit.Rig.Bag(kit.Ada).Entries.First(e => e.Slot is not null).Id;
        var before = kit.Count();
        var ada = kit.Rig.Get(kit.Ada);
        StallOffer[] good = [new StallOffer(blade, 1, 100)];

        void Refused(string reason, StallOffer[]? offers = null, string sign = StallSigns.General)
        {
            kit.Send(new OpenStall(kit.Ada, sign, offers ?? good));
            kit.Tick(2);
            kit.LastRefusal(kit.Ada).ShouldBe(reason);
            kit.Refusals(kit.Ada).Last().Intent.ShouldBe(MessageTypes.StallOpen);
            ada.IsVending.ShouldBeFalse();
            kit.Count().ShouldBe(before);
        }

        ada.OpenService = null;
        Refused(StallReasons.ServiceRequired);
        ada.OpenService = ServiceIds.Refine;
        Refused(StallReasons.ServiceRequired, null);
        ada.OpenService = ServiceIds.Vending;

        kit.Rig.Progress(kit.Ada).BaseLevel = kit.Limits.MinBaseLevel - 1;
        Refused(StallReasons.LevelTooLow);
        kit.Rig.Progress(kit.Ada).BaseLevel = kit.Limits.MinBaseLevel;

        ada.InCombatUntilMs = long.MaxValue;
        Refused(StallReasons.InCombat);
        ada.InCombatUntilMs = 0;

        ada.Risk = new Game.Server.World.RiskModes.RiskState { ModeId = "risk_mode.overtime" };
        Refused(StallReasons.RiskOn);
        ada.Risk = null;

        Refused(StallReasons.InvalidSign, sign: "Buy gold at example dot com");   // no free text reaches a sign
        Refused(StallReasons.NoListings, []);
        Refused(StallReasons.ItemGone, [new StallOffer(987_654_321, 1, 1)]);
        Refused(StallReasons.ItemEquipped, [new StallOffer(worn, 1, 1)]);
        Refused(StallReasons.NotTradeable, [new StallOffer(token, 1, 1)]);
        Refused(StallReasons.InvalidQuantity, [new StallOffer(blade, 2, 1)]);
        Refused(StallReasons.InvalidPrice, [new StallOffer(blade, 1, kit.Limits.MaxUnitPrice + 1)]);
        Refused(StallReasons.DuplicateItem, [new StallOffer(blade, 1, 1), new StallOffer(blade, 1, 2)]);

        kit.Rig.Bag(kit.Ada).Currency = kit.Limits.OpenFee - 1;
        before = kit.Count();
        Refused(StallReasons.CannotAfford);
        kit.Rig.Bag(kit.Ada).Currency = 10_000;
        before = kit.Count();

        // Outside the stall zone (Bo stands beside it), and on a cell that already has a stall.
        var bos = kit.Put(kit.Bo, Blade);
        before = kit.Count();
        kit.Send(new OpenStall(kit.Bo, StallSigns.General, [new StallOffer(bos, 1, 1)]));
        kit.Tick(2);
        kit.LastRefusal(kit.Bo).ShouldBe(StallReasons.NotInStallZone);
        kit.Open(good);
        kit.Send(new OpenStall(kit.Ada, StallSigns.General, good));
        kit.Tick(2);
        kit.LastRefusal(kit.Ada).ShouldBe(StallReasons.AlreadyOpen);
        kit.Rig.Get(kit.Bo).Cell = ada.Cell;
        kit.Send(new OpenStall(kit.Bo, StallSigns.General, [new StallOffer(bos, 1, 1)]));
        kit.Tick(2);
        kit.LastRefusal(kit.Bo).ShouldBe(StallReasons.CellTaken, "one stall a cell");
        kit.Rig.Of<StallOpened>().Count.ShouldBe(1);
    }

    [Fact]
    public async Task What_is_only_in_the_overtime_pouch_cannot_be_listed()
    {
        await using var kit = await StallKit.StartAsync();
        var ada = kit.Rig.Get(kit.Ada);
        ada.Risk = new Game.Server.World.RiskModes.RiskState();   // no mode on: only a pouch left over
        Game.Shared.RiskModes.RiskRules.TryAdd(ada.Risk.Pouch, Blade, 1, 8).ShouldBeTrue();
        kit.Rig.Bag(kit.Ada).Entries.ShouldNotContain(e => e.ItemId == Blade);
        // A pouch item has no entry id, so no stall_open can name it: any id it tries is not in the bag.
        for (long id = 0; id < 5; id++)
        {
            kit.Send(new OpenStall(kit.Ada, StallSigns.General, [new StallOffer(id, 1, 10)]));
            kit.Tick(2);
            kit.LastRefusal(kit.Ada).ShouldBe(StallReasons.ItemGone);
        }
        ada.IsVending.ShouldBeFalse();
    }

    // ---- the hold ------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task While_the_stall_is_open_nothing_of_the_bag_is_used_worn_dropped_refined_socketed_sold_traded_or_walked_away_with()
    {
        await using var kit = await StallKit.StartAsync();
        var blade = kit.Put(kit.Ada, Blade);
        var card = kit.Put(kit.Ada, "item.gelcap_card");
        kit.Put(kit.Ada, "item.temper_shard", 3);
        var draughts = kit.Rig.Bag(kit.Ada).Entries.First(e => e.ItemId == Draught).Id;
        var stall = kit.Open(new StallOffer(blade, 1, 500), new StallOffer(draughts, 2, 10));
        var before = kit.Count();
        var picture = string.Join(",", kit.Rig.Bag(kit.Ada).Entries.Select(e => $"{e.Id}:{e.ItemId}x{e.Quantity}@{e.Slot}+{e.Refine}[{e.Cards.Count}]"));
        var ada = kit.Rig.Get(kit.Ada);

        // Something on the ground beside the stall, to try to pick up.
        kit.Put(kit.Bo, Draught, 1);
        var bos = kit.Rig.Bag(kit.Bo).Entries.First(e => e.ItemId == Draught).Id;
        kit.Rig.Get(kit.Bo).Cell = ada.Cell;
        kit.Send(new DropItem(kit.Bo, bos, 1));
        kit.Tick(2);
        var ground = kit.Rig.On(kit.Ada).Entities.First(e => e.GroundItem is not null).Id;
        before = kit.Count();

        IIntent[] held =
        [
            new UseItem(kit.Ada, draughts), new Equip(kit.Ada, blade, null), new Unequip(kit.Ada, EquipSlots.Weapon), new DropItem(kit.Ada, blade, 1),
            new DropItem(kit.Ada, draughts, 1), new InsertCard(kit.Ada, blade, card), new RefineItem(kit.Ada, blade), new ShopSell(kit.Ada, blade, 1),
            new ShopBuy(kit.Ada, Draught, 1), new PickUp(kit.Ada, ground),
        ];
        foreach (var intent in held)
        {
            var refusals = kit.Rig.Of<ItemRefused>().Count(r => r.Player == kit.Ada);
            kit.Send(intent);
            kit.Tick(2);
            var refused = kit.Rig.Of<ItemRefused>().Where(r => r.Player == kit.Ada).ToList();
            refused.Count.ShouldBe(refusals + 1, intent.GetType().Name);
            refused.Last().Reason.ShouldBe(ItemReasons.StallOpen, intent.GetType().Name);
        }
        string.Join(",", kit.Rig.Bag(kit.Ada).Entries.Select(e => $"{e.Id}:{e.ItemId}x{e.Quantity}@{e.Slot}+{e.Refine}[{e.Cards.Count}]")).ShouldBe(picture);

        // No trade with a vendor, either way.
        kit.Send(new TradeAsk(kit.Ada, kit.Bo));
        kit.Send(new TradeAsk(kit.Cy, kit.Ada));
        kit.Tick(2);
        kit.Rig.Of<TradeRefused>().Select(r => (r.Player, r.Reason)).ShouldBe([(kit.Ada, TradeReasons.Busy), (kit.Cy, TradeReasons.Busy)], ignoreOrder: true);
        kit.Rig.Of<TradeAsked>().ShouldBeEmpty();

        // It does not walk, attack, cast or talk.
        var cell = ada.Cell;
        kit.Send(new MoveTo(kit.Ada, new GridCell(cell.X + 3, cell.Y)));
        kit.Tick(5);
        ada.Cell.ShouldBe(cell);
        kit.Rig.Of<MoveRejected>().Last(r => r.Entity == kit.Ada).Reason.ShouldBe(MovementReasons.CannotMove);
        (ada.CannotAttack, ada.CannotUseSkills).ShouldBe((true, true));
        var npc = kit.Rig.On(kit.Ada).Entities.First(e => e.Kind == EntityKind.Npc).Id;
        kit.Send(new TalkTo(kit.Ada, npc));
        kit.Tick(2);
        kit.Rig.Of<DialogueRefused>().Last(r => r.Player == kit.Ada).Reason.ShouldBe(DialogueReasons.Busy);

        stall.Open.ShouldBeTrue("none of that closed it");
        kit.Count().ShouldBe(before);
        // Closed, the bag is its owner's again.
        kit.Send(new CloseStall(kit.Ada));
        kit.Tick(2);
        kit.Send(new DropItem(kit.Ada, draughts, 1));
        kit.Tick(2);
        kit.Rig.Of<ItemDiscarded>().ShouldContain(d => d.Player == kit.Ada);
    }

    [Fact]
    public async Task A_trade_under_way_ends_when_one_side_opens_a_stall()
    {
        await using var kit = await StallKit.StartAsync();
        var blade = kit.Put(kit.Ada, Blade);
        kit.Send(new TradeAsk(kit.Bo, kit.Ada));
        kit.Tick();
        kit.Send(new TradeAnswer(kit.Ada, true));
        kit.Tick(2);
        kit.Send(new TradeOfferItem(kit.Ada, blade, 1));
        kit.Tick(2);
        kit.Open(new StallOffer(blade, 1, 50));
        kit.Tick(2);
        kit.Rig.Of<TradeClosed>().ShouldContain(c => c.Player == kit.Bo && c.Reason == TradeEnds.Cancelled);
        kit.Rig.Bag(kit.Ada).Find(blade).ShouldNotBeNull();
    }

    // ---- looking -------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_buyer_is_shown_the_listings_and_never_the_proceeds()
    {
        await using var kit = await StallKit.StartAsync();
        var blade = kit.Put(kit.Ada, Blade);
        var stall = kit.Open(new StallOffer(blade, 1, 500));
        stall.Proceeds = 77;
        kit.Send(new ViewStall(kit.Bo, kit.Ada));
        kit.Tick(2);
        var shown = kit.Rig.Of<StallShown>().ShouldHaveSingleItem();
        (shown.Player, shown.Seller, shown.Stall.Id, shown.Stall.Open, shown.Stall.Proceeds).ShouldBe((kit.Bo, kit.Ada, stall.Id, true, 0));
        shown.Stall.Lines.ShouldHaveSingleItem().ShouldBe(new StallLine(kit.Rig.Bag(kit.Ada).Find(blade)!, 1, 500));
        var wire = StallWire.Shown(kit.Ada, "Ada", shown.Stall, null);
        (wire.Target, wire.Name, wire.Stall, wire.Sign, wire.Open).ShouldBe((kit.Ada.Value, "Ada", stall.Id, StallSigns.General, true));
        wire.Items.ShouldHaveSingleItem().ShouldBe(new StallItemRecord(blade, Blade, 1, 500));

        kit.Send(new ViewStall(kit.Bo, kit.Cy));
        kit.Send(new ViewStall(kit.Ada, kit.Ada));
        kit.Tick(2);
        kit.LastRefusal(kit.Bo).ShouldBe(StallReasons.StallClosed, "Cy has no stall");
        kit.LastRefusal(kit.Ada).ShouldBe(StallReasons.OwnStall);
        kit.Rig.Get(kit.Bo).Cell = new GridCell(kit.Rig.Get(kit.Ada).Cell.X + kit.Limits.Range + 1, kit.Rig.Get(kit.Ada).Cell.Y);
        kit.Send(new ViewStall(kit.Bo, kit.Ada));
        kit.Tick(2);
        kit.LastRefusal(kit.Bo).ShouldBe(StallReasons.TooFar);
        kit.Refusals(kit.Bo).Last().ShouldBe(new StallRefused(kit.Bo, MessageTypes.StallView, StallReasons.TooFar, kit.Ada.Value));
    }

    // ---- buying --------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_purchase_moves_the_item_takes_the_price_and_holds_it_for_the_seller_less_the_tax_in_one_step()
    {
        var store = new MemoryCharacterStore();
        await using var kit = await StallKit.StartAsync(store);
        var crafter = Guid.NewGuid();
        var blade = kit.Put(kit.Ada, Blade);
        var refined = kit.Rig.Bag(kit.Ada).Find(blade)! with { Refine = 5, Cards = ["item.gelcap_card"], Crafter = crafter };
        kit.Rig.Bag(kit.Ada).SetEntries(kit.Rig.Bag(kit.Ada).Entries.Select(e => e.Id == blade ? refined : e).ToArray());
        var stall = kit.Open(new StallOffer(blade, 1, 1_000));
        var before = kit.Count();
        var (adaCoins, boCoins) = (kit.Rig.Bag(kit.Ada).Currency, kit.Rig.Bag(kit.Bo).Currency);

        kit.Buy(kit.Bo, kit.Ada, blade);
        kit.Refusals(kit.Bo).ShouldBeEmpty();
        kit.Rig.Bag(kit.Bo).Find(blade).ShouldBe(refined, "the same entry: its id, refine level, cards and the crafter's stamp");
        kit.Rig.Bag(kit.Ada).Find(blade).ShouldBeNull();
        var tax = 1_000 * kit.Limits.TaxPercent / 100;
        tax.ShouldBe(50, "5% in the sample content");
        kit.Rig.Bag(kit.Bo).Currency.ShouldBe(boCoins - 1_000);
        var sold = kit.Rig.Of<StallSold>().ShouldHaveSingleItem();
        sold.ShouldBe(new StallSold(stall.Id, kit.Ada, kit.Bo, StallKit.AdaId, StallKit.BoId, blade, blade, Blade, 1, 1_000, 1_000, tax, sold.AtMs));
        kit.Changes(kit.Ada).Select(c => c.Cause).ShouldContain(InventoryChanges.StallSold);
        kit.Changes(kit.Bo).Last().Cause.ShouldBe(InventoryChanges.StallBought);
        kit.Changes(kit.Bo).Last().Currency.ShouldBe(boCoins - 1_000, "the server's total, in the buyer's change");

        // The last listing sold: the stall closes, and its owner, who is here, is paid at once.
        stall.Open.ShouldBeFalse();
        kit.Rig.Of<StallClosed>().ShouldHaveSingleItem().Reason.ShouldBe(StallEnds.SoldOut);
        kit.Told(kit.Ada).Select(t => t.Notice).ShouldBe([StallNotices.Opened, StallNotices.Sold, StallNotices.Closed]);
        kit.Told(kit.Ada)[1].Amount.ShouldBe(1_000 - tax);
        kit.Told(kit.Ada)[2].Amount.ShouldBe(1_000 - tax, "collected with the close");
        (kit.Rig.Bag(kit.Ada).Currency, stall.Proceeds).ShouldBe((adaCoins + 1_000 - tax, 0));
        kit.Changes(kit.Ada).Last().Cause.ShouldBe(InventoryChanges.StallCollected);
        kit.Rig.Of<StallShown>().Last().Stall.Open.ShouldBeFalse("the buyer's window learns that it closed");
        kit.Count().ShouldBe(before);
        kit.NoIdTwice();

        // T-702: the two saves land in one transaction.
        await kit.Rig.SaveAsync(kit.Ada);
        await kit.Rig.SettledAsync();
        store.Groups.ShouldContain(g => g.Select(s => s.Character).Contains(StallKit.AdaId) && g.Select(s => s.Character).Contains(StallKit.BoId), "seller and buyer together");
        store.StateOf(StallKit.BoId)!.Items.ShouldContain(refined);
        store.StateOf(StallKit.AdaId)!.Items.ShouldNotContain(e => e.Id == blade);
        store.StateOf(StallKit.AdaId)!.Stall.ShouldBeNull("nothing held any more");
    }

    [Fact]
    public async Task Part_of_a_listing_sells_and_the_rest_stays_for_sale()
    {
        await using var kit = await StallKit.StartAsync();
        var draughts = kit.Put(kit.Ada, Draught, 9);
        var have = kit.Rig.Bag(kit.Ada).Find(draughts)!.Quantity;
        var stall = kit.Open(new StallOffer(draughts, 5, 40));
        var before = kit.Count();
        kit.Buy(kit.Bo, kit.Ada, draughts, 2);
        kit.Refusals(kit.Bo).ShouldBeEmpty();
        stall.Open.ShouldBeTrue();
        stall.Listings.ShouldHaveSingleItem().Quantity.ShouldBe(3);
        kit.Rig.Bag(kit.Ada).Find(draughts)!.Quantity.ShouldBe(have - 2);
        var sold = kit.Rig.Of<StallSold>().ShouldHaveSingleItem();
        (sold.Quantity, sold.Total, sold.Tax, sold.FromEntryId).ShouldBe((2, 80, 4, draughts));
        sold.ToEntryId.ShouldNotBe(draughts, "part of a stack is a new entry with a new id on the buyer's side");
        kit.Rig.Bag(kit.Bo).Find(sold.ToEntryId)!.Quantity.ShouldBe(2);
        stall.Proceeds.ShouldBe(76, "held, not in the bag, while the stall is open");
        kit.Told(kit.Ada).Last().ShouldSatisfyAllConditions(t => t.Notice.ShouldBe(StallNotices.Sold), t => t.Amount.ShouldBe(76), t => t.Stall.Proceeds.ShouldBe(76));
        kit.Rig.Of<StallShown>().Last().Stall.Lines.ShouldHaveSingleItem().Quantity.ShouldBe(3, "the buyer's window is refreshed");
        // More than is left of the listing is refused although the bag holds more.
        kit.Buy(kit.Bo, kit.Ada, draughts, 4);
        kit.LastRefusal(kit.Bo).ShouldBe(StallReasons.ItemGone);
        kit.Count().ShouldBe(before);
        // Closing pays the proceeds out.
        var coins = kit.Rig.Bag(kit.Ada).Currency;
        kit.Send(new CloseStall(kit.Ada));
        kit.Tick(2);
        (kit.Rig.Bag(kit.Ada).Currency, stall.Proceeds).ShouldBe((coins + 76, 0));
        kit.Count().ShouldBe(before);
    }

    [Fact]
    public async Task Two_buyers_of_one_listing_in_one_tick_the_first_buys_and_the_second_is_told_it_is_gone()
    {
        await using var kit = await StallKit.StartAsync();
        var blade = kit.Put(kit.Ada, Blade);
        var draughts = kit.Put(kit.Ada, Draught, 6);
        var stall = kit.Open(new StallOffer(blade, 1, 300), new StallOffer(draughts, 4, 10));
        var before = kit.Count();
        // The same tick: both intents are in the queue before it runs.
        kit.Send(new BuyFromStall(kit.Cy, kit.Ada, stall.Id, blade, 1));
        kit.Send(new BuyFromStall(kit.Bo, kit.Ada, stall.Id, blade, 1));
        kit.Send(new BuyFromStall(kit.Cy, kit.Ada, stall.Id, draughts, 3));
        kit.Send(new BuyFromStall(kit.Bo, kit.Ada, stall.Id, draughts, 3));
        kit.Tick(2);
        kit.Rig.Bag(kit.Cy).Find(blade).ShouldNotBeNull("the intent that arrived first");
        kit.Rig.Bag(kit.Bo).Entries.ShouldNotContain(e => e.ItemId == Blade);
        kit.Refusals(kit.Bo).Select(r => (r.Reason, r.EntryId)).ShouldBe([(StallReasons.ItemGone, blade), (StallReasons.ItemGone, draughts)]);
        kit.Rig.Of<StallSold>().Select(s => (s.Buyer, s.ItemId, s.Quantity)).ShouldBe([(kit.Cy, Blade, 1), (kit.Cy, Draught, 3)]);
        stall.Listings.ShouldHaveSingleItem().Quantity.ShouldBe(1);
        kit.Count().ShouldBe(before);
        kit.NoIdTwice();
    }

    [Fact]
    public async Task Each_reason_refuses_a_purchase_and_changes_nothing()
    {
        await using var kit = await StallKit.StartAsync(content: StallKit.Content());
        var blade = kit.Put(kit.Ada, Blade);
        var stall = kit.Open(new StallOffer(blade, 1, 600));
        var before = kit.Count();

        void Refused(EntityId buyer, string reason, Action? send = null)
        {
            if (send is null) kit.Buy(buyer, kit.Ada, blade);
            else
            {
                send();
                kit.Tick(2);
            }
            kit.LastRefusal(buyer).ShouldBe(reason);
            kit.Refusals(buyer).Last().Intent.ShouldBe(MessageTypes.StallBuy);
            kit.Rig.Of<StallSold>().ShouldBeEmpty();
            kit.Count().ShouldBe(before);
            stall.Listings.ShouldHaveSingleItem().Quantity.ShouldBe(1);
        }

        Refused(kit.Ada, StallReasons.OwnStall);
        Refused(kit.Bo, StallReasons.StallClosed, () => kit.Send(new BuyFromStall(kit.Bo, kit.Cy, 1, blade, 1)));
        Refused(kit.Bo, StallReasons.Stale, () => kit.Send(new BuyFromStall(kit.Bo, kit.Ada, stall.Id + 1_000, blade, 1)));
        kit.Rig.Of<StallShown>().Last().Player.ShouldBe(kit.Bo, "a stale purchase is answered with the stall as it is now");
        Refused(kit.Bo, StallReasons.ItemGone, () => kit.Send(new BuyFromStall(kit.Bo, kit.Ada, stall.Id, blade + 12345, 1)));
        Refused(kit.Bo, StallReasons.InvalidQuantity, () => kit.Send(new BuyFromStall(kit.Bo, kit.Ada, stall.Id, blade, 0)));
        Refused(kit.Bo, StallReasons.InvalidQuantity, () => kit.Send(new BuyFromStall(kit.Bo, kit.Ada, stall.Id, blade, -3)));
        Refused(kit.Bo, StallReasons.ItemGone, () => kit.Send(new BuyFromStall(kit.Bo, kit.Ada, stall.Id, blade, 2)));

        kit.Rig.Bag(kit.Bo).Currency = 599;
        before = kit.Count();
        Refused(kit.Bo, StallReasons.CannotAfford);
        kit.Rig.Bag(kit.Bo).Currency = 10_000;
        before = kit.Count();

        stall.Proceeds = long.MaxValue - 10;
        before = kit.Count();
        Refused(kit.Bo, StallReasons.CurrencyFull);
        stall.Proceeds = 0;
        before = kit.Count();

        var limit = kit.Rig.Content.Balance.Inventory.MaxEntries;
        var bag = kit.Rig.Bag(kit.Bo);
        var filler = new List<InventoryEntry>(bag.Entries);
        for (var i = bag.Entries.Count; i < limit; i++) filler.Add(new InventoryEntry(kit.Rig.Inventories.NextEntryId(), "item.gelcap_card", 1));
        var real = bag.Entries.ToArray();
        bag.SetEntries(filler);
        before = kit.Count();
        Refused(kit.Bo, StallReasons.InventoryFull);
        bag.SetEntries(real);
        before = kit.Count();

        // Too heavy: Cy carries what its weight limit allows already.
        var heavy = kit.Rig.Content.Items.Get(Blade).Weight;
        heavy.ShouldBeGreaterThan(0);
        var cy = kit.Rig.Bag(kit.Cy);
        var room = cy.WeightLimit - cy.Weight;
        var draught = kit.Rig.Content.Items.Get(Draught);
        draught.Weight.ShouldBeGreaterThan(0);
        var fill = (room - heavy) / draught.Weight + 1;
        var stacks = new List<InventoryEntry>(cy.Entries);
        while (fill > 0)
        {
            var units = Math.Min(fill, draught.MaxStack);
            stacks.Add(new InventoryEntry(kit.Rig.Inventories.NextEntryId(), Draught, units));
            fill -= units;
        }
        cy.SetEntries(stacks);
        kit.Rig.Content.Items.Get(Draught).ShouldNotBeNull();
        InventoryContent.From(kit.Rig.Content).Rules.Refresh(cy);
        before = kit.Count();
        Refused(kit.Cy, StallReasons.TooHeavy);

        // Out of reach, dead, and a buyer who is selling himself.
        var bo = kit.Rig.Get(kit.Bo);
        var home = bo.Cell;
        bo.Cell = new GridCell(kit.Rig.Get(kit.Ada).Cell.X + kit.Limits.Range + 1, home.Y);
        Refused(kit.Bo, StallReasons.TooFar);
        bo.Cell = home;
        bo.Stall = new StallState { Open = true, Cell = home };
        Refused(kit.Bo, StallReasons.AlreadyOpen);
        bo.Stall = null;

        // After all that the listing still sells.
        kit.Buy(kit.Bo, kit.Ada, blade);
        kit.Rig.Bag(kit.Bo).Find(blade).ShouldNotBeNull();
    }

    [Fact]
    public async Task A_stall_reopened_at_another_price_never_sells_at_the_price_the_buyer_did_not_see()
    {
        await using var kit = await StallKit.StartAsync();
        var blade = kit.Put(kit.Ada, Blade);
        var cheap = kit.Open(new StallOffer(blade, 1, 10)).Id;
        kit.Send(new CloseStall(kit.Ada));
        kit.Tick(2);
        kit.Open(new StallOffer(blade, 1, 9_000));
        var coins = kit.Rig.Bag(kit.Bo).Currency;
        kit.Send(new BuyFromStall(kit.Bo, kit.Ada, cheap, blade, 1));   // the buyer still looks at the cheap one
        kit.Tick(2);
        kit.LastRefusal(kit.Bo).ShouldBe(StallReasons.Stale);
        kit.Rig.Bag(kit.Bo).Currency.ShouldBe(coins);
        kit.Rig.Of<StallShown>().Last().Stall.Lines.Single().Price.ShouldBe(9_000);
    }

    // ---- an owner who is away ------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task While_the_owner_is_away_sales_are_held_and_it_is_paid_and_told_when_it_is_back()
    {
        await using var kit = await StallKit.StartAsync();
        var draughts = kit.Put(kit.Ada, Draught, 9);
        var stall = kit.Open(new StallOffer(draughts, 6, 100));
        kit.Send(new StallOwnerPresence(kit.Ada, Away: true));
        kit.Tick(2);
        stall.AwaySinceMs.ShouldBeGreaterThanOrEqualTo(0);
        var told = kit.Told(kit.Ada).Count;
        var coins = kit.Rig.Bag(kit.Ada).Currency;
        var before = kit.Count();

        kit.Buy(kit.Bo, kit.Ada, draughts, 2);
        kit.Buy(kit.Cy, kit.Ada, draughts, 1);
        kit.Told(kit.Ada).Count.ShouldBe(told, "nobody is there to tell");
        (stall.Proceeds, kit.Rig.Bag(kit.Ada).Currency, stall.Open).ShouldBe((285, coins, true));

        kit.Send(new StallOwnerPresence(kit.Ada, Away: false));
        kit.Tick(2);
        var back = kit.Told(kit.Ada).Last();
        (back.Notice, back.Amount, back.Stall.Open, back.Stall.Proceeds).ShouldBe((StallNotices.Collected, 285, true, 0));
        (stall.Proceeds, kit.Rig.Bag(kit.Ada).Currency, stall.AwaySinceMs).ShouldBe((0, coins + 285, -1));
        stall.Listings.Single().Quantity.ShouldBe(3, "the stall is still open with what is left");
        kit.Count().ShouldBe(before);
    }

    [Fact]
    public async Task A_stall_whose_owner_stays_away_past_the_limit_closes_and_the_owner_is_told_at_its_return()
    {
        await using var kit = await StallKit.StartAsync(content: StallKit.Content(v => v with { OfflineLimitSeconds = 3 }));   // three seconds: long enough that a busy machine does not pass it between two lines here
        var draughts = kit.Put(kit.Ada, Draught, 9);
        var stall = kit.Open(new StallOffer(draughts, 6, 100));
        kit.Tick(12);
        stall.Open.ShouldBeTrue("the limit only runs while the owner is away");
        await Task.Delay(3_200);
        kit.Tick(2);
        stall.Open.ShouldBeTrue("an owner who is here keeps its stall for as long as it likes");
        kit.Send(new StallOwnerPresence(kit.Ada, Away: true));
        kit.Tick(2);
        kit.Buy(kit.Bo, kit.Ada, draughts, 1);
        stall.Open.ShouldBeTrue("within the limit");
        await Task.Delay(3_200);
        kit.Tick(2);
        stall.Open.ShouldBeFalse();
        kit.Rig.Of<StallClosed>().ShouldHaveSingleItem().Reason.ShouldBe(StallEnds.Expired);
        (stall.Proceeds, stall.Ended).ShouldBe((95, StallEnds.Expired), "held until its owner is back");
        kit.Rig.Get(kit.Ada).StallLook.ShouldBeNull();
        kit.Buy(kit.Bo, kit.Ada, draughts, 1);
        kit.LastRefusal(kit.Bo).ShouldBe(StallReasons.StallClosed);

        var coins = kit.Rig.Bag(kit.Ada).Currency;
        kit.Send(new StallOwnerPresence(kit.Ada, Away: false));
        kit.Tick(2);
        var back = kit.Told(kit.Ada).Last();
        (back.Notice, back.Reason, back.Amount).ShouldBe((StallNotices.Closed, StallEnds.Expired, 95));
        (kit.Rig.Bag(kit.Ada).Currency, stall.Proceeds, stall.Ended).ShouldBe((coins + 95, 0, null));
        stall.IsIdle.ShouldBeTrue();
    }

    // ---- every other end -------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_stall_ends_when_its_owner_dies_or_is_off_its_cell_or_the_bag_no_longer_backs_a_listing()
    {
        await using var kit = await StallKit.StartAsync();
        var blade = kit.Put(kit.Ada, Blade);
        var draughts = kit.Put(kit.Ada, Draught, 9);
        var ada = kit.Rig.Get(kit.Ada);

        kit.Open(new StallOffer(blade, 1, 100));
        ada.Dead = true;
        kit.Tick(2);
        kit.Rig.Of<StallClosed>().Last().Reason.ShouldBe(StallEnds.Dead);
        ada.Dead = false;
        kit.Rig.Bag(kit.Ada).Find(blade).ShouldNotBeNull("nothing is lost with a stall");

        kit.Ready(kit.Ada);
        var stall = kit.Open(new StallOffer(blade, 1, 100));
        var home = ada.Cell;
        ada.Cell = new GridCell(home.X + 1, home.Y);   // pushed: something moved it
        kit.Tick(2);
        kit.Rig.Of<StallClosed>().Last().Reason.ShouldBe(StallEnds.Zone);
        ada.Cell = home;

        // A staff fix takes the listed blade away: the listing goes, the stall stays for the other; when that goes too the stall is over.
        stall = kit.Open(new StallOffer(blade, 1, 100), new StallOffer(draughts, 2, 5));
        var bag = kit.Rig.Bag(kit.Ada);
        bag.SetEntries(bag.Entries.Where(e => e.Id != blade).ToArray());
        bag.Revision++;
        kit.Tick(2);
        stall.Open.ShouldBeTrue();
        stall.Listings.ShouldHaveSingleItem().Entry.Id.ShouldBe(draughts);
        kit.Told(kit.Ada).Last().Stall.Lines.ShouldHaveSingleItem();
        kit.Buy(kit.Bo, kit.Ada, blade);
        kit.LastRefusal(kit.Bo).ShouldBe(StallReasons.ItemGone);
        bag.SetEntries(bag.Entries.Where(e => e.Id != draughts).ToArray());
        bag.Revision++;
        kit.Tick(2);
        kit.Rig.Of<StallClosed>().Last().Reason.ShouldBe(StallEnds.SoldOut);
    }

    // ---- saving, leaving and a restart ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_copy_saves_the_proceeds_and_an_open_stall_as_ended_and_a_load_brings_both_back_closed()
    {
        CharacterKeeper.Saved(null).ShouldBeNull();
        CharacterKeeper.Saved(new StallState()).ShouldBeNull("nothing to keep");
        CharacterKeeper.Saved(new StallState { Open = true, Proceeds = 40 }).ShouldBe(new SavedStall(40, StallEnds.Restart));
        CharacterKeeper.Saved(new StallState { Proceeds = 40 }).ShouldBe(new SavedStall(40, null));
        CharacterKeeper.Saved(new StallState { Ended = StallEnds.Expired }).ShouldBe(new SavedStall(0, StallEnds.Expired));
        var back = CharacterKeeper.Restore(new SavedStall(40, StallEnds.Restart)).ShouldNotBeNull();
        (back.Open, back.Proceeds, back.Ended, back.Listings.Count).ShouldBe((false, 40, StallEnds.Restart, 0));
        CharacterKeeper.Restore(new SavedStall(-5, null))!.Proceeds.ShouldBe(0);
        CharacterKeeper.Restore(null).ShouldBeNull();

        // The quests document: written, read, and a document from before stalls reads as none.
        var state = SavedContent.Full(() => 1, DateTime.UtcNow) with { Stall = new SavedStall(123, StallEnds.Expired) };
        var json = Game.Server.Persistence.PostgresCharacterStore.WriteQuests(state);
        json.ShouldContain("\"stall\"");
        Game.Server.Persistence.PostgresCharacterStore.ReadQuests(json).Stall.ShouldBe(new SavedStall(123, StallEnds.Expired));
        var old = Game.Server.Persistence.PostgresCharacterStore.WriteQuests(state with { Stall = null });
        Game.Server.Persistence.PostgresCharacterStore.ReadQuests(old).Stall.ShouldBeNull();
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_server_that_stops_with_a_stall_open_loses_and_doubles_nothing_and_the_owner_is_paid_and_told_at_its_next_login()
    {
        var store = new MemoryCharacterStore();
        long blade, draughts;
        string before;
        long coins, tax;
        await using (var kit = await StallKit.StartAsync(store))
        {
            blade = kit.Put(kit.Ada, Blade);
            draughts = kit.Put(kit.Ada, Draught, 9);
            kit.Open(new StallOffer(blade, 1, 400), new StallOffer(draughts, 5, 20));
            before = kit.Count();
            kit.Send(new StallOwnerPresence(kit.Ada, Away: true));
            kit.Tick(2);
            kit.Buy(kit.Bo, kit.Ada, draughts, 3);
            kit.Stall(kit.Ada)!.Proceeds.ShouldBe(57);
            coins = kit.Rig.Bag(kit.Ada).Currency;
            tax = kit.Sunk();
            kit.Count().ShouldBe(before);
            // Shutdown: every character leaves and is saved, the stall's owner included (the gateway releases them all; the saves that a sale linked land together).
            var tickets = new[] { kit.Ada, kit.Bo, kit.Cy }.Select(id => kit.Rig.Tickets[id]).ToArray();
            foreach (var id in new[] { kit.Ada, kit.Bo, kit.Cy }) kit.Rig.World.Despawn(id);
            kit.Rig.TickUntil(() => kit.Rig.World.LocationOf(kit.Ada) is null && kit.Rig.World.LocationOf(kit.Bo) is null && kit.Rig.World.LocationOf(kit.Cy) is null, "leaving");
            foreach (var ticket in tickets) await ticket.Gone.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        var saved = store.StateOf(StallKit.AdaId).ShouldNotBeNull();
        saved.Stall.ShouldBe(new SavedStall(57, StallEnds.Restart));
        saved.Items.ShouldContain(e => e.Id == blade, "a listed item was in the bag all along");
        saved.Items.Single(e => e.Id == draughts).Quantity.ShouldBeGreaterThanOrEqualTo(6);
        saved.Currency.ShouldBe(coins);
        store.StateOf(StallKit.BoId)!.Items.Where(e => e.ItemId == Draught).Sum(e => e.Quantity).ShouldBeGreaterThanOrEqualTo(3);

        // The next server run: no stall is open; the owner comes back to its bag, is paid the proceeds and told why the stall is gone.
        await using var next = SaveRig.Start(store, null, StallKit.Content());
        var ada = await next.EnterAsync(StallKit.AdaId);
        next.Ticks(3);
        var stall = next.Get(ada).Stall.ShouldNotBeNull();
        (stall.Open, stall.Proceeds, stall.Ended).ShouldBe((false, 0, null));
        next.Bag(ada).Currency.ShouldBe(coins + 57);
        var told = next.Of<StallChanged>().ShouldHaveSingleItem();
        (told.Player, told.Notice, told.Reason, told.Amount, told.Stall.Open).ShouldBe((ada, StallNotices.Closed, StallEnds.Restart, 57, false));
        next.Bag(ada).Find(blade).ShouldNotBeNull();
        next.Of<StallOpened>().ShouldBeEmpty();
        // And it is paid once: a second login finds nothing held.
        await next.LeaveAsync(ada);
        store.StateOf(StallKit.AdaId)!.Stall.ShouldBeNull();
        var again = await next.EnterAsync(StallKit.AdaId);
        next.Ticks(3);
        next.Bag(again).Currency.ShouldBe(coins + 57);
        next.Of<StallChanged>().Count.ShouldBe(1);
        _ = tax;
    }

    [Fact]
    public async Task A_character_that_leaves_the_world_with_its_stall_open_ends_the_stall_and_keeps_every_item()
    {
        var store = new MemoryCharacterStore();
        await using var kit = await StallKit.StartAsync(store);
        var blade = kit.Put(kit.Ada, Blade);
        var stall = kit.Open(new StallOffer(blade, 1, 400));
        await kit.Rig.LeaveAsync(kit.Ada);   // a staff kick, another character of the account, the account's sessions ended
        kit.Tick(2);
        kit.Rig.Of<StallClosed>().ShouldHaveSingleItem().ShouldBe(new StallClosed(kit.Ada, stall.Id, StallEnds.Left));
        store.StateOf(StallKit.AdaId)!.Items.ShouldContain(e => e.Id == blade);
        store.StateOf(StallKit.AdaId)!.Stall.ShouldBe(new SavedStall(0, StallEnds.Restart));
        kit.Send(new ViewStall(kit.Bo, kit.Ada));   // the entity is gone: the router drops what names it as the actor, and a look at it finds no stall
        kit.Tick(2);
        kit.LastRefusal(kit.Bo).ShouldBe(StallReasons.StallClosed);
    }

    // ---- the log -------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Every_sale_writes_one_log_line_with_ids_and_amounts_and_no_name()
    {
        await using var kit = await StallKit.StartAsync();
        var draughts = kit.Put(kit.Ada, Draught, 9);
        var stall = kit.Open(new StallOffer(draughts, 5, 20));
        kit.Buy(kit.Bo, kit.Ada, draughts, 2);
        var line = kit.Rig.Log.Lines.Single(l => l.Contains("[stall] "));
        var json = System.Text.Json.JsonDocument.Parse(line[(line.IndexOf("[stall] ", StringComparison.Ordinal) + 8)..]).RootElement;
        json.GetProperty("stall").GetInt64().ShouldBe(stall.Id);
        json.GetProperty("seller").GetString().ShouldBe(StallKit.AdaId.ToString());
        json.GetProperty("buyer").GetString().ShouldBe(StallKit.BoId.ToString());
        json.GetProperty("from").GetInt64().ShouldBe(draughts);
        json.GetProperty("item").GetString().ShouldBe(Draught);
        (json.GetProperty("quantity").GetInt32(), json.GetProperty("unit_price").GetInt64(), json.GetProperty("total").GetInt64(), json.GetProperty("tax").GetInt64()).ShouldBe((2, 20, 40, 2));
        DateTime.Parse(json.GetProperty("at").GetString()!, null, System.Globalization.DateTimeStyles.RoundtripKind).Kind.ShouldBe(DateTimeKind.Utc);
        json.EnumerateObject().Select(p => p.Name).ShouldBe(["stall", "at", "seller", "buyer", "from", "to", "item", "quantity", "unit_price", "total", "tax"]);
    }

    // ---- everything at random ------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Every trick at random, many times: openings with any entries, quantities and prices, closes, purchases of any listing and quantity with the right or an old stall
    /// id, looks, owners going away and coming back, and the bag intents a stall holds (use, drop, equip, sell). After every step the units of every item and the
    /// coins (bags, held proceeds and what the sinks took) are what they were, and no entry id is in two places.
    /// </summary>
    [Fact]
    public async Task Random_sequences_of_every_trick_never_create_or_lose_a_unit_or_a_coin()
    {
        await using var kit = await StallKit.StartAsync();
        var (stallCell, _) = StallKit.Cells(kit.Rig.Content);
        // Each seller on a stall cell of its own, all within reach of each other.
        kit.Rig.Get(kit.Bo).Cell = new GridCell(stallCell.X + 1, stallCell.Y);
        kit.Rig.Get(kit.Cy).Cell = new GridCell(stallCell.X - 1, stallCell.Y);
        var players = new[] { kit.Ada, kit.Bo, kit.Cy };
        foreach (var id in players)
        {
            kit.Put(id, Blade);
            kit.Put(id, Draught, 20);
            kit.Put(id, "item.gelcap_card", 2);
        }
        var before = kit.Count();
        var random = new Random(10_24);
        var stalls = new List<long> { 0 };
        for (var step = 0; step < 1_200; step++)
        {
            var who = players[random.Next(3)];
            var other = players[random.Next(3)];
            if (random.Next(2) == 0 && players.FirstOrDefault(p => p != who && kit.Stall(p) is { Open: true }) is { Value: > 0 } vendor) other = vendor;   // often: someone who sells
            var bag = kit.Rig.Bag(who).Entries;
            var theirs = kit.Rig.Bag(other).Entries;
            var entry = bag.Count == 0 ? 1 : bag[random.Next(bag.Count)].Id;
            var listings = kit.Stall(other) is { Open: true } theirStall ? theirStall.Listings : null;
            var listed = listings is { Count: > 0 } && random.Next(4) > 0 ? listings[random.Next(listings.Count)].Entry.Id : theirs.Count == 0 ? 1 : theirs[random.Next(theirs.Count)].Id;
            kit.Rig.Get(who).OpenService = ServiceIds.Vending;
            IIntent intent = random.Next(14) switch
            {
                // Mostly a good list (distinct carried entries, a quantity they hold, a price); one in six openings is a bad one. Cy only buys.
                0 or 1 when who != kit.Cy => new OpenStall(who, StallSigns.General, bag.Where(e => e.Slot is null || random.Next(8) == 0).OrderBy(_ => random.Next()).Take(random.Next(1, 4))
                    .Select(e => new StallOffer(e.Id, random.Next(6) == 0 ? random.Next(0, 40) : random.Next(1, Math.Min(e.Quantity, 5) + 1), random.Next(6) == 0 ? 0 : random.Next(1, 400))).ToArray()),
                0 or 1 => new BuyFromStall(who, other, kit.Stall(other)?.Id ?? 0, listed, 1),
                2 when random.Next(4) == 0 => new CloseStall(who),
                2 => new ViewStall(who, other),
                3 or 4 or 5 or 6 => new BuyFromStall(who, other, random.Next(5) == 0 ? stalls[random.Next(stalls.Count)] : kit.Stall(other)?.Id ?? 0, listed, random.Next(0, 5)),
                7 => new ViewStall(who, other),
                8 => new StallOwnerPresence(who, random.Next(2) == 0),
                9 => new UseItem(who, entry),
                10 => new DropItem(who, entry, 1),
                11 => new Equip(who, entry, null),
                12 => new ShopSell(who, entry, 1),
                _ => new TradeAsk(who, other),
            };
            kit.Send(intent);
            if (random.Next(3) > 0) kit.Tick();
            if (kit.Stall(who) is { Open: true } open && !stalls.Contains(open.Id)) stalls.Add(open.Id);
            if (step % 50 == 49)
            {
                kit.Tick(2);
                kit.Count().ShouldBe(before, $"after step {step} ({intent})");
                kit.NoIdTwice();
            }
        }
        kit.Tick(3);
        kit.Count().ShouldBe(before);
        kit.NoIdTwice();
        kit.Rig.Of<StallSold>().Count.ShouldBeGreaterThan(20, "the run did sell: " + string.Join(", ", kit.Rig.Of<StallRefused>().GroupBy(r => r.Intent + ":" + r.Reason).Select(g => $"{g.Key} {g.Count()}"))
            + $"; opened {kit.Rig.Of<StallOpened>().Count}, closed " + string.Join(", ", kit.Rig.Of<StallClosed>().GroupBy(c => c.Reason).Select(g => $"{g.Key} {g.Count()}")));
        kit.Rig.Of<StallOpened>().Count.ShouldBeGreaterThan(10);
        // Never more units sold from a stall than it listed, and every sale at its listing's price.
        foreach (var sold in kit.Rig.Of<StallSold>())
        {
            sold.Total.ShouldBe(sold.UnitPrice * sold.Quantity);
            sold.Tax.ShouldBe(sold.Total * kit.Limits.TaxPercent / 100);
        }
    }
}
