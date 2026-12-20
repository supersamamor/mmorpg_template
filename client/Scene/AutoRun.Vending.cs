using System.Diagnostics;
using System.Globalization;
using Game.Client.Core;
using Game.Client.Core.Net;
using Game.Client.Core.World;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Godot;

namespace Game.Client.Scene;

// T-1024: the vending stall end to end (run-e2e.ps1 -Run vending), three client processes on one server, each a development login: the seller opens a stall on
// the plaza and logs out; the buyer buys from the stall that stands there alone; the seller logs in again, is back at its stall and has the proceeds. Which
// skill opens a stall, which job has it and which NPC is the shop come from the content, as arguments; no id is in this code.
public sealed partial class AutoRun
{
    private const long VendingPrice = 20;   // what the seller asks for one unit: within what the buyer gets for its own start items at the shop

    /// <summary>
    /// The seller: fights until the job that has the stall skill is open, changes to it and learns the skill; sells one start item to the shop for the fee; walks
    /// into the stall zone, uses the skill (the window opens with the server's rules), lists two units of a start item with a price, picks a sign, opens the stall,
    /// sees it in the world and in the window, and logs out with it open.
    /// </summary>
    private async Task VendingOpenRunAsync(string skillId)
    {
        var jobId = Value("--e2e-vending-job") ?? throw new InvalidOperationException("--e2e-vending-job is missing");
        var shopNpc = Value("--e2e-vending-npc") ?? throw new InvalidOperationException("--e2e-vending-npc is missing");
        await LoginAsync();
        var hud = _main.Hud!;
        var bundle = _main.Bundle!;
        var book = Session.Skills;
        var stalls = Session.Stalls;
        var panel = hud.Stall!;
        await UntilAsync(() => book.Known && stalls.Own is not null, 10, "the own skills and the stall rules after the snapshot");
        var rules = stalls.Own!.Rules;
        Print($"vending: rules: level {rules.MinLevel}, fee {rules.Fee}, tax {rules.TaxPercent}%, {rules.MaxListings} listings, {rules.MaxPrice} a unit, {rules.OfflineSeconds} s alone");
        Check(!stalls.IsOpen && !panel.Open, "a new character has no stall and no stall window");
        var home = Own().Cell;

        // The job and the skill, as a player gets them: levels from fights, the job change, a skill point on each skill of the tree until the stall's is known.
        var open = NearestOpenCellOutsideSafeZones(CurrentMap(), Own().Cell);
        await TapCellAsync(open);
        await UntilAsync(() => !Own().IsWalking && Own().Cell.X == open.X && Own().Cell.Y == open.Y, 30, "leaving the safe zone");
        var clock = Stopwatch.StartNew();
        while (!book.ChangeableJobs.Contains(jobId) && clock.Elapsed.TotalSeconds < 300) await HuntOneAsync(30);
        Check(book.ChangeableJobs.Contains(jobId), $"the fights open {bundle.NameOf(jobId)} ({Exp()})");
        Session.ChangeJob(jobId);
        await UntilAsync(() => book.JobId == jobId, 10, "the job change");
        for (var pass = 0; pass < 3 && book.Level(skillId) == 0; pass++)
            foreach (var row in book.Rows.ToList())
            {
                if (book.Level(skillId) > 0) break;
                if (row.JobId != jobId || book.Level(row.SkillId) > 0) continue;
                Session.LearnSkill(row.SkillId);
                await SecondsAsync(0.4);
            }
        Check(book.Level(skillId) > 0, $"{bundle.NameOf(skillId)} is learned ({Exp()})");
        Check((World.Exp?.BaseLevel ?? 0) >= rules.MinLevel, $"the character is at the level a stall needs ({World.Exp?.BaseLevel} of {rules.MinLevel})");
        Print($"vending: {bundle.NameOf(jobId)} with {bundle.NameOf(skillId)}; {Exp()}");

        // Back in the safe zone: the skill outside a stall zone opens the window, and the server refuses the opening there in words.
        await TapCellAsync(home);
        await UntilAsync(() => !Own().IsWalking && Own().Cell.X == home.X && Own().Cell.Y == home.Y, 60, "walking back to the plaza");
        if (Session.Inventory.Currency < rules.Fee) await SellAtShopAsync(shopNpc, rules.Fee, all: false);
        Check(Session.Inventory.Currency >= rules.Fee, $"the fee is in the bag ({Session.Inventory.Currency} of {rules.Fee})");
        var wares = Session.Inventory.Entries.Where(e => e.Slot is null && bundle.Item(e.Item) is not { Tradeable: false }).OrderByDescending(e => e.Quantity).First();
        Check(wares.Quantity >= 2, $"the bag has two units of something to sell ({bundle.NameOf(wares.Item)} x{wares.Quantity})");

        var zone = CurrentMap().Zones.FirstOrDefault(z => z.Kind == ZoneKinds.Stall);
        Check(zone.Kind == ZoneKinds.Stall, "the plaza has a stall zone in the bundle");
        Check(!Inside(zone.Area, Own().Cell), "the character stands outside the stall zone first");
        await CastStallSkillAsync(skillId);
        Check(panel.Open && stalls.SettingUp, "the skill opens the stall window to put a list together");
        Check(panel.Text.Contains(UiText.StallRules(rules, bundle.CurrencyName), StringComparison.Ordinal), $"the window states the server's rules ({panel.Text})");
        Check(panel.PrimaryButton.Disabled, "nothing listed: Open stall cannot be pressed");
        await ListAsync(panel, wares.Id, 2, VendingPrice);
        Check(!panel.PrimaryButton.Disabled, "with a line listed Open stall can be pressed");
        Press(panel.PrimaryButton);
        await UntilAsync(() => Session.Ui.Flash == UiText.StallRefused(StallReasons.NotInStallZone), 10, "the refusal outside the stall zone");
        Check(!stalls.IsOpen, "nothing opened outside the stall zone");
        Print($"vending: refused outside the zone: \"{Session.Ui.Flash}\"");
        Press(panel.CloseButton);
        await FramesAsync(3);
        Check(!panel.Open && !stalls.SettingUp, "Close gives the list up");

        // Into the stall zone, on a cell no stall stands on.
        var cell = FreeStallCell(zone.Area);
        await TapCellAsync(cell);
        await UntilAsync(() => !Own().IsWalking && Own().Cell.X == cell.X && Own().Cell.Y == cell.Y, 30, "walking into the stall zone");
        // The service the skill opened is still open: a tap on the own character brings the window back with the list as it was left (no second cast, no SP).
        Session.TapPlayer(World.OwnId);
        await FramesAsync(4);
        Check(panel.Open && stalls.SettingUp && stalls.QuantityOf(wares.Id) == 2 && stalls.PriceOf(wares.Id) == VendingPrice, "a tap on the own character reopens the list as it was left");
        var sign = stalls.Sign;
        Press(panel.SignButton);
        await FramesAsync(2);
        Check(stalls.Sign != sign && panel.SignButton.Text == UiText.StallSignButton(stalls.Sign), $"the sign button goes round a closed list ({panel.SignButton.Text})");
        Check(hud.FindProblems().Count == 0, "the stall window fits this screen: " + string.Join(", ", hud.FindProblems().Take(3)));
        Check(hud.Blocks(panel.PrimaryButton.GetGlobalRect().GetCenter()), "a touch on the stall window never reaches the world");
        Print($"vending: setting up: {panel.Text}");
        await ShotAsync("-setup");

        var coins = Session.Inventory.Currency;
        Press(panel.PrimaryButton);
        await UntilAsync(() => stalls.IsOpen, 10, "the stall opening");
        await FramesAsync(4);
        var own = stalls.Own!;
        Check(own.Items.Count == 1 && own.Items[0].Entry == wares.Id && own.Items[0].Quantity == 2 && own.Items[0].Price == VendingPrice, "the server lists what was put together, at the price asked");
        Check(Session.Inventory.Currency == coins - rules.Fee, $"the fee was taken ({coins} to {Session.Inventory.Currency})");
        Check(Session.Inventory.Entries.Any(e => e.Id == wares.Id && e.Quantity == wares.Quantity), "the listed units are still in the bag");
        Check(panel.Open && panel.PrimaryButton.Text == UiText.StallCloseButton && panel.Text.Contains(UiText.StallOwnTitle, StringComparison.Ordinal), $"the window shows the open stall ({panel.Text})");
        Check(Own().Stall == own.Sign, "the own character carries the stall's sign");
        Check(_main.Presenter!.StallCount == 1 && _main.Presenter.StallSigns.Contains(UiText.StallSign(own.Sign)), "the stall and its sign are drawn in the world");
        Print($"vending: open: {panel.Text}; flash \"{Session.Ui.Flash}\"");

        // The bag is held while the stall is open, and the character stays at it.
        Session.DropItem(wares.Id, 1);
        await UntilAsync(() => Session.Ui.Flash == UiText.ItemRefused(ItemReasons.StallOpen), 10, "the refusal of a drop while the stall is open");
        var at = Own().Cell;
        await TapCellAsync(home);
        await SecondsAsync(1.5);
        Check(Own().Cell.X == at.X && Own().Cell.Y == at.Y, "the seller does not walk away from an open stall");
        Press(panel.CloseButton);
        await FramesAsync(3);
        Check(!panel.Open && stalls.IsOpen, "closing the window leaves the stall open");
        await ShotAsync("-plaza");
        Session.TapPlayer(World.OwnId);
        await FramesAsync(4);
        Check(panel.Open, "a tap on the own character brings the stall window back");
        Press(panel.CloseButton);

        // Log out with it open.
        Session.Logout(Clocks.Wall());
        await UntilAsync(() => Session.Connection.Phase != ConnectionPhase.Online, 10, "the logout");
        Print($"vending: logged out with the stall open on {at.X},{at.Y}; the stall stays");
    }

    /// <summary>
    /// The buyer: sees the stall of a player who is not there, is refused for lack of money, sells its own start items at the shop, taps the stall, sees the
    /// listings and the seller's name, and buys one unit at the server's price.
    /// </summary>
    private async Task VendingBuyRunAsync(string shopNpc)
    {
        await LoginAsync();
        var hud = _main.Hud!;
        var bundle = _main.Bundle!;
        var stalls = Session.Stalls;
        var panel = hud.Stall!;
        EntityView? Vendor() => World.Entities.FirstOrDefault(e => e.Kind == EntityKinds.Player && e.Id != World.OwnId && e.Stall is not null);
        await UntilAsync(() => Vendor() is not null, 15, "a stall in view");
        var vendor = Vendor()!;
        await UntilAsync(() => _main.Presenter!.StallCount >= 1, 5, "the stall drawn");
        Print($"vending: buyer sees a stall at {vendor.Cell} with the sign \"{UiText.StallSign(vendor.Stall)}\"; {_main.Presenter!.StallCount} drawn");
        await ShotAsync("-stall");

        // A tap on the stall (a touch on the seller) opens its window; with nothing in the bag the purchase is refused in words.
        await TapWorldAsync(new Vector3((float)vendor.X, 0.8f, (float)vendor.Z));
        await UntilAsync(() => stalls.Shown is not null && panel.Open, 15, "the stall's window after the tap");
        var shown = stalls.Shown!;
        Check(shown.Target == vendor.Id && shown.Open && shown.Items.Count == 1, $"the server shows the stall's listings ({shown.Items.Count})");
        Check(shown.Name.Length > 0 && panel.Text.StartsWith(UiText.StallTitle(shown.Name, shown.Sign), StringComparison.Ordinal), $"the window names the seller and the sign ({panel.Text})");
        Check(!hud.Party!.Open, "a tap on a stall opens the stall, not the party panel");
        var listing = shown.Items[0];
        Check(listing.Price == VendingPrice && listing.Quantity == 2, $"the listing is the seller's: {listing.Quantity} at {listing.Price}");
        Check(Session.Inventory.Currency < listing.Price, "a new character cannot pay yet");
        Press(panel.BuyButtonOf(listing.Entry)!);
        await UntilAsync(() => Session.Ui.Flash == UiText.StallRefused(StallReasons.CannotAfford), 10, "the refusal for a purchase it cannot afford");
        Print($"vending: buyer refused: \"{Session.Ui.Flash}\"");
        Press(panel.CloseButton);
        await FramesAsync(3);

        await SellAtShopAsync(shopNpc, listing.Price, all: true);
        var coins = Session.Inventory.Currency;
        Check(coins >= listing.Price, $"the sale at the shop pays for one unit ({coins})");

        // Back to the stall: look, and buy one.
        await TapCellAsync(new GridCell(vendor.Cell.X, vendor.Cell.Y - 1));
        await UntilAsync(() => !Own().IsWalking, 20, "walking up to the stall");
        await TapWorldAsync(new Vector3((float)vendor.X, 0.8f, (float)vendor.Z));
        await UntilAsync(() => stalls.Shown is not null && panel.Open, 15, "the stall's window again");
        await FramesAsync(3);
        Check(hud.FindProblems().Count == 0, "the buyer's window fits this screen: " + string.Join(", ", hud.FindProblems().Take(3)));
        Check(hud.Blocks(panel.BuyButtonOf(listing.Entry)!.GetGlobalRect().GetCenter()), "a touch on Buy never reaches the world");
        Print($"vending: buyer's view: {panel.Text}");
        await ShotAsync("-buyer");
        var had = Session.Inventory.Carried(listing.Item);
        Press(panel.BuyButtonOf(listing.Entry)!);
        await UntilAsync(() => Session.Inventory.Carried(listing.Item) == had + 1, 10, "the bought unit in the bag");
        Check(Session.Inventory.Currency == coins - listing.Price, $"the server took the listing's price ({coins} to {Session.Inventory.Currency})");
        await UntilAsync(() => stalls.Shown is { Items.Count: 1 } now && now.Items[0].Quantity == 1, 10, "the window showing one unit left");
        Print($"vending: bought 1 {bundle.NameOf(listing.Item)} for {listing.Price}; balance {Session.Inventory.Currency}; the stall has {stalls.Shown!.Items[0].Quantity} left");
    }

    /// <summary>
    /// The seller again: the login is back on the same character at its stall, which is still open with one unit left; the proceeds of the sale (the price less the
    /// server's tax) are collected into the bag and said in words; closing the stall ends it. Last, the cost of many stalls in view is measured.
    /// </summary>
    private async Task VendingReturnRunAsync(string skillId)
    {
        var told = new List<StallMessage>();
        var changes = new List<InventoryChangedMessage>();
        Session.StallReceived += told.Add;
        Session.InventoryChanged += changes.Add;
        await LoginAsync();
        var hud = _main.Hud!;
        var bundle = _main.Bundle!;
        var stalls = Session.Stalls;
        var panel = hud.Stall!;
        await UntilAsync(() => stalls.Own is not null && Session.Skills.Known, 10, "the own stall after the snapshot");
        Check(Session.Skills.Level(skillId) > 0, "the login is back on the character that opened the stall (it knows the stall skill)");
        await UntilAsync(() => stalls.IsOpen, 10, "the stall still open");
        var zone = CurrentMap().Zones.First(z => z.Kind == ZoneKinds.Stall);
        Check(Inside(zone.Area, Own().Cell), $"the character stands at its stall ({Own().Cell})");
        var rules = stalls.Own!.Rules;
        var expected = VendingPrice - VendingPrice * rules.TaxPercent / 100;
        await UntilAsync(() => told.Any(m => m.Notice == StallNotices.Collected), 10, "the proceeds notice");
        var collected = told.First(m => m.Notice == StallNotices.Collected);
        Check(collected.Amount == expected, $"the proceeds are the price less the server's tax ({collected.Amount} of {expected})");
        Print($"vending: back at the stall: \"{UiText.StallNotice(StallNotices.Collected, null, collected.Amount, bundle.CurrencyName)}\"");
        Check(stalls.Own!.Proceeds == 0 && stalls.Own.Items.Count == 1 && stalls.Own.Items[0].Quantity == 1, "one unit sold, one still listed, nothing held any more");
        // The change itself may come before the full inventory of the new session and be folded into it: the bag's balance is what counts.
        await UntilAsync(() => Session.Inventory.Currency >= expected, 10, "the proceeds in the bag");
        Print($"vending: the bag holds {Session.Inventory.Currency} {bundle.CurrencyName} ({changes.Count(c => c.Cause == InventoryChanges.StallCollected)} stall_collected change(s) seen by this session)");
        await UntilAsync(() => panel.Open, 5, "the stall window showing the open stall");
        Check(panel.Text.Contains(UiText.StallHeld(0, bundle.CurrencyName), StringComparison.Ordinal), $"the window shows what is held ({panel.Text})");
        await ShotAsync("-return");

        Press(panel.PrimaryButton);
        await UntilAsync(() => !stalls.IsOpen, 10, "the stall closing");
        await UntilAsync(() => told.Any(m => m.Notice == StallNotices.Closed && m.Reason == StallEnds.Closed), 10, "the closing");
        await FramesAsync(4);
        Check(Own().Stall is null && _main.Presenter!.StallCount == 0 && !panel.Open, "the stall and its window are gone");
        Session.DropItem(Session.Inventory.Entries.First(e => e.Slot is null).Id, 1);
        var rev = Session.Inventory.Rev;
        await UntilAsync(() => Session.Inventory.Rev > rev, 10, "the bag is the owner's again");
        Print("vending: opened, logged out, sold while away, came back, collected, closed");
        await MeasureStallsAsync();
    }

    /// <summary>
    /// The budget (ARCHITECTURE section 9) with the most stalls the presenter draws at once: draw calls and frame time with them in view and without, and what
    /// the frame path allocates while they stand. The stalls are players the client is told of here, not the server's: nothing is sent.
    /// </summary>
    private async Task MeasureStallsAsync()
    {
        OS.LowProcessorUsageMode = false;
        var own = Own().Cell;
        var ids = new List<long>();
        var appeared = new List<EntityRecord>();
        for (var i = 0; i < 12; i++)
        {
            var id = 9_000_000 + i;
            ids.Add(id);
            appeared.Add(new EntityRecord(id, EntityKinds.Player, Own().DisplayKey, new GridCell(own.X - 6 + i, own.Y + (i % 2 == 0 ? -1 : 1)), Directions.S, null, 0, 1,
                Stall: StallSigns.All.Ordered[i % StallSigns.All.Count]));
        }
        async Task<(double Calls, double Ms)> SampleAsync(double seconds)
        {
            await SecondsAsync(0.5);
            double calls = 0;
            var frames = 0;
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                await FrameAsync();
                calls += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
                frames++;
            }
            return (calls / Math.Max(1, frames), clock.Elapsed.TotalMilliseconds / Math.Max(1, frames));
        }

        // The same twelve players twice: first with no stall, then with one each, so the difference is the stalls alone.
        World.ApplyDelta(new DeltaMessage(World.Tick, appeared.Select(a => a with { Stall = null }).ToList(), [], []), Clocks.View());
        var without = await SampleAsync(2);
        World.ApplyDelta(new DeltaMessage(World.Tick, [], ids.Select((id, i) => new ChangeRecord(id, ChangedFields.Stall, default, null, null, 0, null, Stall: appeared[i].Stall)).ToList(), []), Clocks.View());
        await FramesAsync(4);
        Check(_main.Presenter!.StallCount == 12, $"twelve stalls are drawn ({_main.Presenter.StallCount})");
        _main.CountAllocations = true;
        var with = await SampleAsync(3);
        _main.CountAllocations = false;
        var (bytes, quiet, _, _) = _main.Allocations;
        await ShotAsync("-many");
        World.ApplyDelta(new DeltaMessage(World.Tick, [], [], ids), Clocks.View());
        await FramesAsync(4);
        Check(_main.Presenter.StallCount == 0, "and gone when the players leave view");
        OS.LowProcessorUsageMode = true;
        Print($"vending: measure: 12 stalls in view: draw calls avg {with.Calls:0.0} against {without.Calls:0.0} for the same 12 players without stalls: {(with.Calls - without.Calls) / 12:0.00} per stall; " +
              $"frame {with.Ms:0.0} ms against {without.Ms:0.0} ms; the frame path allocated {bytes} bytes in {quiet} quiet frames with the stalls standing ({(quiet > 0 ? bytes / (double)quiet : 0):0.0} per frame)");
    }

    private static bool Inside(GridRect area, GridCell cell) => cell.X >= area.X && cell.Y >= area.Y && cell.X < area.X + area.W && cell.Y < area.Y + area.H;

    /// <summary>A walkable cell of the stall zone no stall in view stands on, the nearest to the character.</summary>
    private GridCell FreeStallCell(GridRect area)
    {
        var map = CurrentMap();
        var own = Own().Cell;
        GridCell? best = null;
        for (var y = area.Y; y < area.Y + area.H; y++)
            for (var x = area.X; x < area.X + area.W; x++)
            {
                if (!map.IsWalkable(x, y) || World.Entities.Any(e => e.Stall is not null && e.Cell.X == x && e.Cell.Y == y)) continue;
                var cell = new GridCell(x, y);
                if (best is null || GridDistanceSquared(cell, own) < GridDistanceSquared(best.Value, own)) best = cell;
            }
        return best ?? throw new InvalidOperationException("no free cell in the stall zone");
    }

    /// <summary>Uses the stall skill (a skill bar press) and waits for the stall window.</summary>
    private async Task CastStallSkillAsync(string skillId)
    {
        var asked = Session.Stalls.Asked;
        var clock = Stopwatch.StartNew();
        while (Session.Stalls.Asked == asked && clock.Elapsed.TotalSeconds < 20)
        {
            Session.PressSkill(skillId, Clocks.View());
            await SecondsAsync(2);   // the cast, and the cooldown if a press came too soon
        }
        Check(Session.Stalls.Asked != asked, $"the skill opens the vending service (flash \"{Session.Ui.Flash}\", SP {World.Vitals?.Sp}/{World.Vitals?.MaxSp}, service {Session.Dialogue.Service})");
        await FramesAsync(4);
    }

    /// <summary>Lists <paramref name="quantity"/> units of the bag entry at <paramref name="price"/> through the window's own row: + pressed, the price typed.</summary>
    private async Task ListAsync(StallPanel panel, long entry, int quantity, long price)
    {
        var more = panel.MoreButtonOf(entry);
        Check(more is not null, "the stall window has a row for the entry to list");
        for (var i = Session.Stalls.QuantityOf(entry); i < quantity; i++)
        {
            Press(more!);
            await FramesAsync(2);
        }
        var field = panel.PriceFieldOf(entry)!;
        field.Text = price.ToString(CultureInfo.InvariantCulture);
        field.EmitSignal(LineEdit.SignalName.TextChanged, field.Text);
        await FramesAsync(3);
        Check(Session.Stalls.QuantityOf(entry) == quantity && Session.Stalls.PriceOf(entry) == price, $"the row lists {quantity} at {price}");
    }

    /// <summary>
    /// Talks to the shop NPC and sells start items until the bag holds <paramref name="needed"/>: one unit at a time, or (<paramref name="all"/>) whole stacks.
    /// The stack the stall will sell is the largest, so the smaller ones go first.
    /// </summary>
    private async Task SellAtShopAsync(string npcId, long needed, bool all)
    {
        var hud = _main.Hud!;
        var shop = hud.Shop!;
        var book = Session.Shop;
        EntityView? Clerk() => World.Entities.FirstOrDefault(e => e.Kind == EntityKinds.Npc && e.DisplayKey == npcId);
        await UntilAsync(() => Clerk() is not null, 15, "the shop's NPC in view");
        var clerk = Clerk()!;
        // Two cells in front of the NPC first, so the tap on it is in the middle of any screen (on a wide window an NPC three cells up is under the HUD's top row).
        var front = new GridCell(clerk.Cell.X, clerk.Cell.Y + 2);
        if (CurrentMap().IsWalkable(front.X, front.Y) && (Own().Cell.X != front.X || Own().Cell.Y != front.Y))
        {
            await TapCellAsync(front);
            await UntilAsync(() => !Own().IsWalking && Own().Cell.X == front.X && Own().Cell.Y == front.Y, 30, "walking up to the shop");
        }
        await TapWorldAsync(new Vector3((float)clerk.X, 0.8f, (float)clerk.Z));
        await UntilAsync(() => Session.Dialogue.Open, 30, "the shop NPC's dialogue");
        var wares = Session.Dialogue.Choices.ToList().FindIndex(c => c.Text.Contains("wares", StringComparison.Ordinal));
        Check(wares >= 0, "the greeting offers the wares");
        Press(hud.Dialogue!.ChoiceButtons[wares].Button);
        await UntilAsync(() => book.Open && shop.Open, 15, "the shop panel opening");
        Press(shop.Tabs.Sell);
        await FramesAsync(3);
        for (var round = 0; round < 12 && Session.Inventory.Currency < needed; round++)
        {
            var sellable = Session.Inventory.Entries.Where(e => e.Slot is null && (book.SellPriceOf(e.Item) ?? 0) > 0).ToList();
            if (sellable.Count == 0) break;
            var entry = all ? sellable.OrderByDescending(e => (book.SellPriceOf(e.Item) ?? 0) * e.Quantity).First() : sellable.OrderBy(e => e.Quantity).ThenByDescending(e => book.SellPriceOf(e.Item) ?? 0).First();
            Press(shop.Rows.First(r => r.Entry == entry.Id).Button);
            await FramesAsync(2);
            if (all) Press(shop.Picker.Most);
            await FramesAsync(2);
            var rev = Session.Inventory.Rev;
            Press(shop.Picker.Action);
            await UntilAsync(() => Session.Inventory.Rev > rev, 10, "the sale's inventory change");
            await FramesAsync(3);
        }
        Print($"vending: sold at the shop; balance {Session.Inventory.Currency}");
        Press(shop.CloseButton);
        await UntilAsync(() => !book.Open && !shop.Open, 10, "the shop closing");
    }
}
