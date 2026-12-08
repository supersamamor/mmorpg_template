using Game.Content.Registry;
using Game.Server.World;
using Game.Server.World.Aoi;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.World;

namespace Game.Tests.Network;

/// <summary>
/// T-1022 over a real gateway, on the game's own content: a character that knows Asset Appraisal casts it away from the smith, is told the refine
/// service is open with no NPC, refines a vest of its own through the ordinary <c>refine</c> intent, and sees its own name on the item; the name is
/// in the full inventory after a resync, in the trade window of both sides, and on the item in the partner's bag after the trade. Nothing but intents
/// goes up, and nothing but display text comes down.
/// </summary>
public class GatewayAppraisalTests
{
    private const string Appraisal = "skill.asset_appraisal";
    private const string Vest = "item.padded_vest";

    [Fact]
    public async Task A_cast_opens_the_refine_service_and_the_refined_item_shows_its_crafter_to_its_owner_and_to_a_trade_partner()
    {
        var db = TestGrids.SampleContent;
        db.Balance.Dialogue.RefineNeedsService.ShouldBeTrue("as the game runs: a refine needs the smith, or the skill");
        var kit = db.Balance with
        {
            NewCharacter = db.Balance.NewCharacter with
            {
                StartItems = [new StartItemDef { ItemId = Vest }, new StartItemDef { ItemId = "item.temper_shard", Quantity = 3 }],
            },
        };
        var content = new ContentDatabase(db.Jobs, db.Skills, db.Items, db.Monsters, db.Statuses, db.Quests, db.Npcs, db.Dialogue, db.Drops, db.Maps,
            db.ExpTables, db.Formulas, db.Elements, kit, db.Appearance, grids: db.Grids, refine: db.Refine);
        await using var rig = await GatewayRig.StartAsync(content: content);
        using var mika = await rig.JoinAsync("mika");
        using var bo = await rig.JoinAsync("bo");
        var bag = await mika.WaitForAsync<InventoryMessage>();
        await bo.WaitForAsync<InventoryMessage>();
        var vest = bag.Entries.Single(e => e.Item == Vest).Id;
        bag.Entries.ShouldAllBe(e => e.Crafter == null);

        // Away from the smith and before the cast: refused, as for anybody.
        await mika.SendAsync(new RefineMessage(vest));
        (await mika.WaitForAsync<RejectedMessage>(r => r.Intent == MessageTypes.Refine)).Reason.ShouldBe(ItemReasons.ServiceRequired);

        // The character knows the skill (learned on the server's side: the wanderer's tree does not have it).
        rig.Progressions.TryGet(new EntityId(mika.Id), out var progress).ShouldBeTrue();
        progress!.Skills[Appraisal] = 1;
        await mika.SendAsync(new UseSkillMessage(Appraisal));
        (await mika.WaitForAsync<ServiceOpenedMessage>()).ShouldBe(new ServiceOpenedMessage(ServiceIds.Refine, 0), "no NPC: the client knows the skill opened it");
        bo.Messages.OfType<ServiceOpenedMessage>().ShouldBeEmpty("the caster only");

        await mika.SendAsync(new RefineMessage(vest));
        var refined = await mika.WaitForAsync<InventoryChangedMessage>(m => m.Cause == InventoryChanges.Refined);
        refined.Entries.Single(e => e.Id == vest).ShouldBe(new InventoryEntryRecord(vest, Vest, 1, null, null, 1, "mika"));
        (await mika.WaitForAsync<RefineResultMessage>()).ShouldBe(new RefineResultMessage(vest, Vest, RefineResults.Success, 1));

        rig.World.TryEnqueue(new RequestSnapshot(new EntityId(mika.Id))).ShouldBe(EnqueueResult.Accepted);
        var full = await mika.WaitForAsync<InventoryMessage>(m => m.Rev == refined.Rev);
        full.Entries.Single(e => e.Id == vest).Crafter.ShouldBe("mika");

        // The trade window names the crafter to both sides, and the item keeps the stamp in the partner's bag.
        await mika.SendAsync(new TradeAskMessage(bo.Id));
        await bo.WaitForAsync<TradeAskedMessage>();
        await bo.SendAsync(new TradeAnswerMessage(true));
        await mika.WaitForAsync<TradeMessage>();
        await mika.SendAsync(new TradeOfferMessage(vest, 1));
        var offered = new TradeItemRecord(vest, Vest, 1, null, 1, "mika");
        (await bo.WaitForAsync<TradeMessage>(t => t.Theirs.Items.Count == 1)).Theirs.Items.Single().ShouldBe(offered);
        (await mika.WaitForAsync<TradeMessage>(t => t.Mine.Items.Count == 1)).Mine.Items.Single().ShouldBe(offered);

        await mika.SendAsync(new TradeLockMessage());
        await bo.SendAsync(new TradeLockMessage());
        var locked = await mika.WaitForAsync<TradeMessage>(t => t.Mine.Locked && t.Theirs.Locked);
        await mika.SendAsync(new TradeConfirmMessage(locked.Version));
        await bo.SendAsync(new TradeConfirmMessage(locked.Version));
        (await bo.WaitForAsync<TradeClosedMessage>()).Reason.ShouldBe(TradeEnds.Done);
        var got = await bo.WaitForAsync<InventoryChangedMessage>(c => c.Cause == InventoryChanges.Traded);
        got.Entries.Single(e => e.Item == Vest && e.Refine == 1).Crafter.ShouldBe("mika", "the stamp went with the item; the name is resolved for its new owner");
    }
}
