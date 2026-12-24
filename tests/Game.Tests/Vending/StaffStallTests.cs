using Game.Server.World;
using Game.Server.World.Admin;
using Game.Server.World.Vending;
using Game.Shared.Items;
using Game.Shared.Vocabulary;

namespace Game.Tests.Vending;

/// <summary>
/// T-1050 on the tick: staff close a stall (its owner here or away) as its owner's own close does, in turn with a purchase of the same tick, counting every unit and coin;
/// a character without a stall is refused; and the board staff list from shows each open stall as the tick left it.
/// </summary>
public class StaffStallTests
{
    private const string Draught = StallKit.Draught;

    private static StallBoardRow[] Board(StallKit kit) => kit.Rig.World.Instances.SelectMany(i => i.Stalls.Board).ToArray();

    private static Task<AdminStepResult> Close(StallKit kit, EntityId who)
    {
        var close = new StaffStallClose(who, AdminActions.CloseStall);
        kit.Send(close);
        kit.Tick(2);
        close.Done.IsCompleted.ShouldBeTrue("the inventory answered on its tick");
        return close.Done;
    }

    [Fact]
    public async Task Staff_close_a_stall_whose_owner_plays_its_items_stay_and_its_proceeds_are_paid()
    {
        await using var kit = await StallKit.StartAsync();
        var draughts = kit.Put(kit.Ada, Draught, 9);
        var stall = kit.Open(new StallOffer(draughts, 6, 100));
        kit.Buy(kit.Bo, kit.Ada, draughts, 1);   // held at the stall until it is collected
        var held = stall.Proceeds;
        held.ShouldBeGreaterThan(0);
        var coins = kit.Rig.Bag(kit.Ada).Currency;
        var units = kit.Rig.Bag(kit.Ada).Entries.Single(e => e.Id == draughts).Quantity;
        var before = kit.Count();

        var result = await Close(kit, kit.Ada);
        result.Error.ShouldBeNull();
        (result.Values["stall"], result.Values["sign"], result.Values["listings"], result.Values["owner_online"]).ShouldBe((stall.Id, StallSigns.General, 1, true));
        (result.Values["proceeds_paid"], result.Values["proceeds_held"]).ShouldBe((held, 0L));
        stall.Open.ShouldBeFalse();
        kit.Rig.Of<StallClosed>().ShouldHaveSingleItem().ShouldBe(new StallClosed(kit.Ada, stall.Id, StallEnds.Closed), "as the owner's own close");
        var told = kit.Told(kit.Ada).Last();
        (told.Notice, told.Reason, told.Amount).ShouldBe((StallNotices.Closed, StallEnds.Closed, held), "the owner is told and paid at once");
        (kit.Rig.Bag(kit.Ada).Currency, stall.Proceeds).ShouldBe((coins + held, 0));
        kit.Rig.Bag(kit.Ada).Entries.Single(e => e.Id == draughts).Quantity.ShouldBe(units, "nothing listed left the bag");
        kit.Count().ShouldBe(before, "nothing is deleted");
        kit.Rig.Get(kit.Ada).StallLook.ShouldBeNull();
    }

    [Fact]
    public async Task Staff_close_a_stall_whose_owner_is_away_and_the_proceeds_wait_for_it()
    {
        await using var kit = await StallKit.StartAsync();
        var draughts = kit.Put(kit.Ada, Draught, 9);
        var stall = kit.Open(new StallOffer(draughts, 6, 100));
        kit.Send(new StallOwnerPresence(kit.Ada, Away: true));
        kit.Tick(2);
        kit.Buy(kit.Bo, kit.Ada, draughts, 2);
        var coins = kit.Rig.Bag(kit.Ada).Currency;
        var told = kit.Told(kit.Ada).Count;
        var before = kit.Count();

        var result = await Close(kit, kit.Ada);
        result.Error.ShouldBeNull();
        (result.Values["owner_online"], result.Values["proceeds_paid"], result.Values["proceeds_held"]).ShouldBe((false, 0L, 190L));
        (stall.Open, stall.Proceeds, stall.Ended).ShouldBe((false, 190, StallEnds.Closed), "held, with the news, until the owner is back");
        kit.Rig.Bag(kit.Ada).Currency.ShouldBe(coins);
        kit.Told(kit.Ada).Count.ShouldBe(told, "nobody is there to tell");
        kit.Count().ShouldBe(before);

        kit.Send(new StallOwnerPresence(kit.Ada, Away: false));
        kit.Tick(2);
        var back = kit.Told(kit.Ada).Last();
        (back.Notice, back.Reason, back.Amount).ShouldBe((StallNotices.Closed, StallEnds.Closed, 190));
        kit.Rig.Bag(kit.Ada).Currency.ShouldBe(coins + 190);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_close_in_the_tick_of_a_purchase_leaves_items_and_currency_whole(bool buyFirst)
    {
        await using var kit = await StallKit.StartAsync();
        var draughts = kit.Put(kit.Ada, Draught, 9);
        var stall = kit.Open(new StallOffer(draughts, 6, 100));
        var before = kit.Count();
        var buy = new BuyFromStall(kit.Bo, kit.Ada, stall.Id, draughts, 2);
        var close = new StaffStallClose(kit.Ada, AdminActions.CloseStall);
        // Both are queued for the same tick; the instance takes them in arrival order.
        if (buyFirst) kit.Send(buy);
        kit.Send(close);
        if (!buyFirst) kit.Send(buy);
        kit.Tick(2);

        (await close.Done).Error.ShouldBeNull();
        stall.Open.ShouldBeFalse();
        var sold = kit.Rig.Of<StallSold>();
        if (buyFirst)
        {
            sold.ShouldHaveSingleItem().Quantity.ShouldBe(2, "the purchase before the close is whole");
            kit.Rig.Bag(kit.Bo).Entries.Where(e => e.ItemId == Draught).Sum(e => e.Quantity).ShouldBeGreaterThanOrEqualTo(2);
        }
        else
        {
            sold.ShouldBeEmpty();
            kit.LastRefusal(kit.Bo).ShouldBe(StallReasons.StallClosed, "the purchase after the close finds it closed");
        }
        kit.Count().ShouldBe(before, "every unit and coin is where it was, or moved whole by the purchase");
        kit.NoIdTwice();
    }

    [Fact]
    public async Task A_character_without_an_open_stall_is_refused_and_nothing_changes()
    {
        await using var kit = await StallKit.StartAsync();
        var before = kit.Count();
        (await Close(kit, kit.Bo)).Error.ShouldBe(AdminErrors.NoStall);
        kit.Rig.Of<StallClosed>().ShouldBeEmpty();
        kit.Count().ShouldBe(before);

        var gone = new StaffStallClose(new EntityId(987_654), AdminActions.CloseStall);
        kit.Rig.World.TryEnqueue(gone).ShouldBe(EnqueueResult.UnknownEntity, "an entity the world does not hold is not queued: the command answers not_in_world before");
    }

    [Fact]
    public async Task The_board_lists_each_open_stall_as_the_tick_left_it()
    {
        await using var kit = await StallKit.StartAsync();
        Board(kit).ShouldBeEmpty();
        var draughts = kit.Put(kit.Ada, Draught, 9);
        var blade = kit.Put(kit.Ada, StallKit.Blade);
        var stall = kit.Open(new StallOffer(draughts, 2, 100), new StallOffer(blade, 1, 500));
        Board(kit).ShouldHaveSingleItem().ShouldBe(new StallBoardRow(kit.Ada, stall.Id, StallSigns.General, 2, false));

        kit.Send(new StallOwnerPresence(kit.Ada, Away: true));
        kit.Tick(2);
        Board(kit).ShouldHaveSingleItem().Away.ShouldBeTrue("its owner went away");
        kit.Buy(kit.Bo, kit.Ada, draughts, 2);
        Board(kit).ShouldHaveSingleItem().Listings.ShouldBe(1, "the draughts sold out of the stall");

        await Close(kit, kit.Ada);
        Board(kit).ShouldBeEmpty();
    }
}
