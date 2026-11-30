using Game.Server.Events;
using Game.Server.World;
using Game.Server.World.Combat;
using Game.Server.World.Dialogue;
using Game.Server.World.Inventory;
using Game.Server.World.Saving;
using Game.Server.World.Storage;
using Game.Shared.Items;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.Items;
using Game.Tests.Server;
using Game.Tests.World;

namespace Game.Tests.Storage;

/// <summary>
/// One map with the real merchant (<c>npc.merchant</c>, whose dialogue opens the <c>storage</c> service as its second choice) running movement, the dialogue system and the inventory (T-818).
/// Players are saved new characters (a ticket of their own) with an empty bag.
/// </summary>
public sealed class StorageRig
{
    public static readonly GridCell MerchantCell = new(12, 9);
    public static readonly GridCell Beside = new(12, 11);

    public readonly GameWorld World;
    public readonly ManualClock Clock = new();
    public readonly ListLog Log = new();
    public readonly InMemoryInventoryStore Store = new();
    public readonly InMemoryProgressionStore Progressions = new();
    public readonly InMemorySavePointStore SavePoints = new();
    public readonly List<IGameEvent> Events = new();
    public readonly InventoryContent Items;

    public StorageRig(long fee = 0, int maxEntries = 30)
    {
        var db = TestGrids.SampleContent;
        var balance = db.Balance with
        {
            Inventory = db.Balance.Inventory with { MaxEntries = maxEntries },
            NewCharacter = db.Balance.NewCharacter with { StartItems = [] },
        };
        var jobs = db.Jobs.All.ToDictionary(j => j.Id, j => j.WeaponTypes, StringComparer.Ordinal);
        Items = new InventoryContent(db.Items.All.ToDictionary(i => i.Id, StringComparer.Ordinal), balance, jobs, refine: db.Refine);
        var dialogue = new DialogueContent(db.Npcs.All, db.Dialogue.All, db.Balance.Dialogue, db.Quests.All, db.Balance.Quests, fee);
        var grid = DialogueRig.Grid(TestCombat.MapId, 20, 14, [new GridNpc { NpcId = "npc.merchant", Cell = MerchantCell, Facing = Directions.S }], null);
        var pipeline = new SystemPipeline()
            .Add(() => new MovementSystem(TestGrids.Roomy))
            .Add(() => new DialogueSystem(dialogue, SavePoints, Progressions, Store))
            .Add(() => new InventorySystem(Items, Store, Clock, Progressions, ShopContent.From(db)));
        World = new GameWorld([grid], pipeline, 1, Clock, Log);
        Instance.Events.SubscribeAll(e => Events.Add(e));
    }

    public MapInstance Instance => World.Instances[0];

    public EntityId Merchant => Instance.Entities.First(e => e.Kind == EntityKind.Npc && e.DefinitionId == "npc.merchant").Id;

    /// <summary>The merchant's choice that opens the storage, by its words in the real dialogue.</summary>
    public static int StorageChoice => TestGrids.SampleContent.Dialogue.Get("dialogue.merchant_intro").Nodes["greet"].Choices
        .Select((c, i) => (c, i)).Single(p => p.c.Actions.OfType<Game.Shared.Definitions.OpenServiceAction>().Any(a => a.Service == ServiceIds.Storage)).i;

    public (EntityId Player, CharacterTicket Ticket) AddPlayer(GridCell? cell = null, long currency = 0)
    {
        var player = World.Spawn(EntityKind.Player, Instance.MapId, cell ?? Beside, Directions.S, e =>
        {
            e.Stats = TestCombat.PlayerSheet();
            e.DefinitionId = "job.wanderer";
        });
        Ticks(2);
        var ticket = new CharacterTicket(Guid.NewGuid());
        Get(player).Save = ticket;
        State(player).Currency = currency;
        return (player, ticket);
    }

    /// <summary>A saved player beside the merchant who talked and picked the storage choice.</summary>
    public (EntityId Player, CharacterTicket Ticket) AtStorage(long currency = 0)
    {
        var (player, ticket) = AddPlayer(currency: currency);
        Send(new TalkTo(player, Merchant));
        Ticks(2);
        Send(new DialogueChoose(player, StorageChoice));
        Ticks(3);
        return (player, ticket);
    }

    public Entity Get(EntityId id) => Instance.TryGetEntity(id, out var e) ? e : throw new InvalidOperationException($"{id} is gone");

    public InventoryState State(EntityId player) => Store.TryGet(player, out var s) ? s : throw new InvalidOperationException("no inventory");

    public long Give(EntityId player, string itemId, int quantity = 1)
    {
        var delta = new InventoryDelta();
        Items.Rules.TryAdd(State(player), itemId, quantity, int.MaxValue, Store.NextEntryId, delta).ShouldBeNull();
        return delta.Upserted.Last().Id;
    }

    public void Send(IIntent intent) => World.TryEnqueue(intent).ShouldBe(EnqueueResult.Accepted);

    public void Ticks(int n = 1)
    {
        for (var i = 0; i < n; i++) Instance.Tick();
    }

    public List<T> Of<T>() where T : IGameEvent => Events.OfType<T>().ToList();

    public static StorageTransfer Deposit(EntityId player, long? entry, int quantity, long currency = 0) =>
        new(player, Guid.NewGuid(), Guid.NewGuid(), GuildStorageMoves.Deposit, entry, quantity, null, currency);

    public static StorageTransfer Withdraw(EntityId player, InventoryEntry? entry, long currency = 0) =>
        new(player, Guid.NewGuid(), Guid.NewGuid(), GuildStorageMoves.Withdraw, null, 0, entry, currency);

    /// <summary>Runs <paramref name="transfer"/> on the next tick and gives its answer.</summary>
    public async Task<string?> RunAsync(StorageTransfer transfer)
    {
        Send(transfer);
        Ticks();
        transfer.Done.IsCompleted.ShouldBeTrue("the tick answers every transfer it runs");
        return await transfer.Done;
    }
}

/// <summary>
/// T-818 on the tick: the <c>storage</c> service (opened by the merchant's choice, its fee paid with it, closed by walking away), and the bag's side of personal storage moves through the guild
/// storage's rules: deposits and withdrawals with the note on the save, the open service and the NPC's reach, room, weight and currency in the bag, worn and untradeable items.
/// </summary>
public class PersonalStorageTickTests
{
    private const string Draught = "item.healing_draught";
    private const string Blade = "item.iron_blade";
    private const string Token = "item.warden_token";
    private const string Dirk = "item.bone_dirk";

    // ---- the service -------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_merchants_storage_choice_opens_the_storage_service_and_walking_away_closes_it()
    {
        var rig = new StorageRig();
        var (player, _) = rig.AtStorage();
        var entity = rig.Get(player);
        (entity.OpenService, entity.OpenShopId, entity.OpenServiceNpc).ShouldBe((ServiceIds.Storage, (string?)null, rig.Merchant));
        rig.Of<ServiceOpened>().ShouldHaveSingleItem().ShouldBe(new ServiceOpened(player, rig.Merchant, ServiceIds.Storage));
        rig.Of<DialogueEnded>().ShouldHaveSingleItem().Reason.ShouldBe(DialogueEndReasons.Finished, "the graph ends; the service stays open");

        rig.Send(new MoveTo(player, new GridCell(3, 5)));
        for (var i = 0; i < 40 && rig.Get(player).OpenService is not null; i++) rig.Ticks();
        rig.Get(player).OpenService.ShouldBeNull();
        rig.Of<DialogueEnded>().Last().Reason.ShouldBe(DialogueEndReasons.MovedAway);
    }

    [Fact]
    public async Task Without_the_service_or_out_of_reach_of_its_npc_nothing_moves()
    {
        var rig = new StorageRig();
        var (player, ticket) = rig.AddPlayer(currency: 100);
        var draughts = rig.Give(player, Draught, 3);
        (await rig.RunAsync(StorageRig.Deposit(player, draughts, 3))).ShouldBe(StorageReasons.ServiceRequired, "never talked to a storage NPC");

        // A shop is open, not the storage.
        rig.Send(new TalkTo(player, rig.Merchant));
        rig.Ticks(2);
        rig.Send(new DialogueChoose(player, 0));
        rig.Ticks(3);
        rig.Get(player).OpenService.ShouldBe(ServiceIds.Shop);
        (await rig.RunAsync(StorageRig.Deposit(player, null, 0, 50))).ShouldBe(StorageReasons.ServiceRequired);

        // Open, then closed by the player.
        rig.Send(new TalkTo(player, rig.Merchant));
        rig.Ticks(2);
        rig.Send(new DialogueChoose(player, StorageRig.StorageChoice));
        rig.Ticks(3);
        rig.Send(new DialogueClose(player));
        rig.Ticks();
        (await rig.RunAsync(StorageRig.Deposit(player, draughts, 1))).ShouldBe(StorageReasons.ServiceRequired);

        // A storage service held while its NPC is out of reach (the dialogue's own range check has not ended it yet): refused all the same.
        var far = rig.Get(player);
        far.Cell = new GridCell(2, 2);
        (far.OpenService, far.OpenServiceNpc) = (ServiceIds.Storage, rig.Merchant);
        (await rig.RunAsync(StorageRig.Deposit(player, draughts, 1))).ShouldBe(StorageReasons.OutOfRange);

        rig.State(player).Find(draughts)!.Quantity.ShouldBe(3);
        rig.State(player).Currency.ShouldBe(100);
        ticket.PendingNotes().ShouldBeEmpty();
    }

    [Fact]
    public async Task The_open_fee_is_paid_with_the_choice_or_the_storage_does_not_open()
    {
        var rig = new StorageRig(fee: 25);
        var (poor, _) = rig.AtStorage(currency: 24);
        rig.Get(poor).OpenService.ShouldBeNull();
        rig.Of<DialogueRefused>().ShouldHaveSingleItem().Reason.ShouldBe(DialogueReasons.CannotAfford);
        rig.State(poor).Currency.ShouldBe(24, "nothing is taken");
        rig.Of<ServiceOpened>().ShouldBeEmpty();

        var (rich, _) = rig.AtStorage(currency: 30);
        rig.Get(rich).OpenService.ShouldBe(ServiceIds.Storage);
        rig.State(rich).Currency.ShouldBe(5);
        rig.Of<InventoryChanged>().Last(c => c.Player == rich).Cause.ShouldBe(InventoryChanges.Exchanged);
        rig.Of<ServiceOpened>().ShouldHaveSingleItem().Player.ShouldBe(rich);

        // The shop choice of the same dialogue costs nothing.
        var (shopper, _) = rig.AddPlayer(currency: 3);
        rig.Send(new TalkTo(shopper, rig.Merchant));
        rig.Ticks(2);
        rig.Send(new DialogueChoose(shopper, 0));
        rig.Ticks(3);
        (rig.Get(shopper).OpenService, rig.State(shopper).Currency).ShouldBe((ServiceIds.Shop, 3L));
    }

    [Fact]
    public void A_free_storage_opens_with_no_inventory_round_trip()
    {
        var rig = new StorageRig(fee: 0);
        var (player, _) = rig.AtStorage(currency: 0);
        rig.Get(player).OpenService.ShouldBe(ServiceIds.Storage);
        rig.Of<InventoryChanged>().ShouldBeEmpty();
    }

    // ---- the bag's side ----------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_deposit_and_a_withdrawal_move_the_bag_side_and_put_the_move_on_the_save()
    {
        var rig = new StorageRig();
        var (player, ticket) = rig.AtStorage(currency: 200);
        var draughts = rig.Give(player, Draught, 5);

        var part = StorageRig.Deposit(player, draughts, 2);
        (await rig.RunAsync(part)).ShouldBeNull();
        rig.State(player).Find(draughts)!.Quantity.ShouldBe(3, "the bag keeps the old id");
        var move = ticket.PendingNotes().ShouldHaveSingleItem().PersonalStorage!;
        (move.Hold, move.Account, move.Move, move.Entry!.ItemId, move.Entry.Quantity, move.Currency).ShouldBe((part.Hold, part.Account, GuildStorageMoves.Deposit, Draught, 2, 0L));
        move.Entry.Id.ShouldNotBe(draughts, "the part is a new entry");
        rig.Of<InventoryChanged>().Last().Cause.ShouldBe(InventoryChanges.Storage);

        (await rig.RunAsync(StorageRig.Deposit(player, null, 0, 150))).ShouldBeNull();
        rig.State(player).Currency.ShouldBe(50);
        (await rig.RunAsync(StorageRig.Deposit(player, null, 0, 51))).ShouldBe(StorageReasons.ItemGone, "more than the bag holds");

        var back = new InventoryEntry(777_001, Draught, 4);
        (await rig.RunAsync(StorageRig.Withdraw(player, back))).ShouldBeNull();
        rig.State(player).Find(777_001)!.Quantity.ShouldBe(4, "the storage's id, never merged into the stack");
        (await rig.RunAsync(StorageRig.Withdraw(player, null, 120))).ShouldBeNull();
        rig.State(player).Currency.ShouldBe(170);
        ticket.PendingNotes().Select(n => n.PersonalStorage!.Move).ShouldBe([GuildStorageMoves.Deposit, GuildStorageMoves.Deposit, GuildStorageMoves.Withdraw, GuildStorageMoves.Withdraw]);
        ticket.PendingNotes().ShouldAllBe(n => n.Storage == null, "a personal move is never a guild one");
    }

    [Fact]
    public async Task Worn_and_untradeable_items_stay_in_the_bag()
    {
        var rig = new StorageRig();
        var (player, ticket) = rig.AtStorage();
        var blade = rig.Give(player, Dirk);   // a wanderer's weapon
        rig.Send(new Equip(player, blade, EquipSlots.Weapon));
        rig.Ticks();
        rig.State(player).Find(blade)!.Slot.ShouldBe(EquipSlots.Weapon);
        var token = rig.Give(player, Token);

        (await rig.RunAsync(StorageRig.Deposit(player, blade, 1))).ShouldBe(StorageReasons.ItemEquipped);
        (await rig.RunAsync(StorageRig.Deposit(player, token, 1))).ShouldBe(StorageReasons.NotTradeable, "the quest item is tradeable: false in content");
        (await rig.RunAsync(StorageRig.Deposit(player, 424_242, 1))).ShouldBe(StorageReasons.ItemGone);
        ticket.PendingNotes().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_withdrawal_needs_a_free_entry_and_the_weight_in_the_bag_and_room_for_the_currency()
    {
        var rig = new StorageRig(maxEntries: 3);
        var (player, ticket) = rig.AtStorage();
        rig.Give(player, "item.gel_glob");
        rig.Give(player, "item.boar_tusk");
        rig.Give(player, "item.mossy_fiber");
        (await rig.RunAsync(StorageRig.Withdraw(player, new InventoryEntry(777_101, Draught, 1)))).ShouldBe(StorageReasons.InventoryFull);

        var heavy = new StorageRig();
        var (hauler, haulerTicket) = heavy.AtStorage();
        var state = heavy.State(hauler);
        // Fill the bag up to just under the limit with draughts (5 each); a blade (80) no longer fits.
        var room = state.WeightLimit - state.Weight;
        heavy.Give(hauler, Draught, Math.Max(1, (room - 40) / 5));
        (state.WeightLimit - state.Weight).ShouldBeLessThan(80);
        (await heavy.RunAsync(StorageRig.Withdraw(hauler, new InventoryEntry(777_102, Blade, 1)))).ShouldBe(StorageReasons.TooHeavy);
        state.Find(777_102).ShouldBeNull("nothing came in");
        (await heavy.RunAsync(StorageRig.Withdraw(hauler, new InventoryEntry(777_103, Draught, 1)))).ShouldBeNull("a light one still fits");

        state.Currency = long.MaxValue - 5;
        (await heavy.RunAsync(StorageRig.Withdraw(hauler, null, 10))).ShouldBe(StorageReasons.CurrencyFull);
        state.Currency.ShouldBe(long.MaxValue - 5);
        ticket.PendingNotes().ShouldBeEmpty();
        haulerTicket.PendingNotes().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task An_unsaved_character_a_dead_one_and_a_transfer_given_up_move_nothing()
    {
        var rig = new StorageRig();
        var (player, ticket) = rig.AtStorage(currency: 10);
        rig.Get(player).Save = null;
        (await rig.RunAsync(StorageRig.Deposit(player, null, 0, 5))).ShouldBe(StorageReasons.Unavailable);

        rig.Get(player).Save = ticket;
        var abandoned = StorageRig.Deposit(player, null, 0, 5);
        abandoned.TryAbandon().ShouldBeTrue();
        rig.Send(abandoned);
        rig.Ticks();
        abandoned.Done.IsCompleted.ShouldBeFalse();

        var gone = StorageRig.Deposit(new EntityId(987_654), null, 0, 5);
        rig.World.TryEnqueue(gone);
        rig.Ticks();
        if (gone.Done.IsCompleted) (await gone.Done).ShouldBe(StorageReasons.ServiceRequired, "a character that is not here is at no NPC");
        rig.State(player).Currency.ShouldBe(10);
        ticket.PendingNotes().ShouldBeEmpty();
    }
}
