using Game.Server.Accounts;
using Game.Server.Chat;
using Game.Server.Persistence;
using Game.Server.Storage;
using Game.Server.World;
using Game.Server.World.Saving;
using Game.Server.World.Storage;
using Game.Shared.Accounts;
using Game.Shared.Definitions;
using Game.Shared.Items;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.Accounts;
using Game.Tests.Saving;
using Game.Tests.Server;
using Microsoft.EntityFrameworkCore;

namespace Game.Tests.Storage;

/// <summary>
/// T-818 against a real PostgreSQL: a deposit and a withdrawal land with the character's save or not at all (a crash on either side, the next claim undoing a hold), two characters of one
/// account sharing the storage (and one's crash undone at the other's claim once no live run holds it), two withdrawals of the last unit on two stores, room and currency limits, the
/// service's refusals and a disconnect before the save, erasure, and random sequences counting every item id and coin across the bags and the storage.
/// </summary>
[Trait("Category", "Database")]
public sealed class PersonalStorageDatabaseTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    private const string Draught = "item.healing_draught";
    private static readonly DateTime Now = new(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);
    private static long _lastItem = 9_100_000_000;
    private static long _lastEntity = 1_800;

    private readonly FakeTime _time = new() { Now = new DateTimeOffset(Now) };
    private readonly ListLog _log = new();

    private GameDatabase Database => fixture.Database ?? throw new InvalidOperationException(DatabaseFactAttribute.ConnectionVariable + " is not set.");

    private PostgresPersonalStorageStore Store => new(Database);

    private PostgresAccountStore Accounts => new(Database);

    private static long NewId() => Interlocked.Increment(ref _lastItem);

    private static string Tag() => new(System.Security.Cryptography.RandomNumberGenerator.GetItems<char>("abcdefghijklmnopqrstuvwxyz", 10));

    private async Task<Guid> AccountAsync()
    {
        var owner = Guid.NewGuid();
        (await Accounts.TryCreateAccountAsync(owner, "p" + Tag(), "hash", Now, default)).ShouldBeTrue();
        return owner;
    }

    private async Task<Guid> CharacterAsync(Guid account)
    {
        var name = "P" + Tag();
        var (outcome, made) = await Accounts.CreateCharacterAsync(account, Guid.NewGuid(), name, CharacterNameRules.Key(name), "job.wanderer", 3, null, Now, default);
        outcome.ShouldBe(CreateCharacterOutcome.Created);
        return made!.Id;
    }

    /// <summary>A save as the store gets it: <paramref name="items"/>, <paramref name="currency"/> and the notes.</summary>
    private sealed class Saver(PostgresCharacterStore store, CharacterTicket ticket, long run)
    {
        public PostgresCharacterStore Store { get; } = store;

        public long Run { get; } = run;

        public Task<SaveResult> SaveAsync(IReadOnlyList<InventoryEntry> items, long currency, params StaffNote[] notes)
        {
            foreach (var note in notes) note.Version = ticket.TakenVersion + 1;
            return Store.SaveAsync([new CharacterSave(ticket, ++ticket.TakenVersion, SavedContent.Full(NewId, Now) with { Items = items.ToList(), AsideItems = [], Currency = currency }, false, [],
                notes)], default);
        }

        public void Failed() => ticket.TakenVersion--;
    }

    private async Task<Saver> ClaimAsync(Guid character, IReadOnlyList<InventoryEntry> items, long currency)
    {
        var store = new PostgresCharacterStore(Database);
        var run = await store.StartRunAsync(default);
        var claim = await store.ClaimAsync(character, run, default);
        claim.Outcome.ShouldBe(ClaimOutcome.Claimed);
        var saver = new Saver(store, new CharacterTicket(character) { Claim = claim.Claim, TakenVersion = claim.Version, LandedVersion = claim.Version }, run);
        (await saver.SaveAsync(items, currency)).ShouldBeOfType<SaveResult.Saved>();
        return saver;
    }

    private static StaffNote Note(PersonalStorageHold hold, Guid account, string move, InventoryEntry? entry, long currency) =>
        StaffNote.ForPersonalStorage(new PersonalStorageMove(hold.Hold, account, move, entry, currency));

    /// <summary>A move landed as a save would land it, in a transaction of its own (what is in the bag is the test's).</summary>
    private async Task LandAsync(PersonalStorageMove move, Guid character)
    {
        await using var db = Database.Open();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await PostgresPersonalStorageStore.LandAsync(db, move, character, Now, default);
        await transaction.CommitAsync();
    }

    /// <summary>Puts <paramref name="entry"/> (or currency) into the storage as a deposit by <paramref name="character"/> would.</summary>
    private async Task DepositAsync(Guid account, Guid character, InventoryEntry? entry, long currency = 0)
    {
        var hold = await Store.HoldDepositAsync(account, character, entry is not null, currency, 50, 1_000_000, Now, default);
        hold.Refusal.ShouldBeNull();
        await LandAsync(new PersonalStorageMove(hold.Hold, account, GuildStorageMoves.Deposit, entry, currency), character);
    }

    private async Task<int> HoldsAsync(Guid account)
    {
        await using var db = Database.Open();
        return await db.AccountStorage.Where(s => s.AccountId == account && s.HoldId != null).Select(s => s.HoldId).Distinct().CountAsync();
    }

    private async Task<long[]> CarriedAsync(Guid character)
    {
        await using var db = Database.Open();
        return await db.Items.Where(i => i.CharacterId == character).OrderBy(i => i.Id).Select(i => i.Id).ToArrayAsync();
    }

    // ---- landing with the save -----------------------------------------------------------------------------------------------------------------

    [DatabaseFact]
    public async Task A_deposit_and_a_withdrawal_land_with_the_save_or_not_at_all_and_a_crash_is_undone_at_the_next_claim()
    {
        var account = await AccountAsync();
        var me = await CharacterAsync(account);
        var draughts = new InventoryEntry(NewId(), Draught, 5);
        var saver = await ClaimAsync(me, [draughts], 300);
        (await Store.ReadAsync(account, default)).ShouldSatisfyAllConditions(v => v.Entries.ShouldBeEmpty(), v => v.Currency.ShouldBe(0));   // a storage that never held anything

        // A deposit whose save dies after it wrote everything: neither side moved, and the hold waits.
        var hold = await Store.HoldDepositAsync(account, me, true, 0, 50, 1_000_000, Now, default);
        var coins = await Store.HoldDepositAsync(account, me, false, 100, 50, 1_000_000, Now, default);
        (hold.Refusal, coins.Refusal).ShouldBe((null, null));
        saver.Store.OnStep = step => step == "checked" ? throw new IOException("the process dies here (test)") : Task.CompletedTask;
        await Should.ThrowAsync<IOException>(() => saver.SaveAsync([], 200,
            Note(hold, account, GuildStorageMoves.Deposit, draughts, 0), Note(coins, account, GuildStorageMoves.Deposit, null, 100)));
        saver.Failed();
        saver.Store.OnStep = null;
        (await Store.ReadAsync(account, default)).ShouldSatisfyAllConditions(v => v.Entries.ShouldBeEmpty(), v => v.Currency.ShouldBe(0));
        (await CarriedAsync(me)).ShouldBe([draughts.Id]);
        (await HoldsAsync(account)).ShouldBe(2);

        // The server is gone (its run ended); the character is claimed again (by any server): the holds are undone, as no save of the old stay can land now.
        await saver.Store.EndRunAsync(saver.Run, default);
        saver = await ClaimAsync(me, [draughts], 300);
        (await HoldsAsync(account)).ShouldBe(0);

        // Again, and the save lands: the entry with its id is in the storage, the bag lacks it.
        hold = await Store.HoldDepositAsync(account, me, true, 0, 50, 1_000_000, Now, default);
        coins = await Store.HoldDepositAsync(account, me, false, 100, 50, 1_000_000, Now, default);
        (await saver.SaveAsync([], 200, Note(hold, account, GuildStorageMoves.Deposit, draughts, 0), Note(coins, account, GuildStorageMoves.Deposit, null, 100)))
            .ShouldBeOfType<SaveResult.Saved>();
        var view = await Store.ReadAsync(account, default);
        (view.Entries.ShouldHaveSingleItem(), view.Currency).ShouldBe((draughts, 100L));
        (await CarriedAsync(me)).ShouldBeEmpty();
        (await HoldsAsync(account)).ShouldBe(0);

        // Part of the stack comes out as a new entry; the storage keeps the rest under the old id.
        var withdrawal = await Store.HoldWithdrawAsync(account, me, draughts.Id, 2, 0, NewId, Now, default);
        withdrawal.Refusal.ShouldBeNull();
        var part = withdrawal.Entry!;
        (part.Id != draughts.Id, part.ItemId, part.Quantity).ShouldBe((true, Draught, 2));
        (await Store.ReadAsync(account, default)).Entries.ShouldHaveSingleItem().Quantity.ShouldBe(3, "out of the storage from the hold on");
        // Its save dies before the commit: undone by the release, the units go back onto the stack.
        saver.Store.OnStep = step => step == "items_written" ? throw new IOException("dies (test)") : Task.CompletedTask;
        await Should.ThrowAsync<IOException>(() => saver.SaveAsync([part], 200, Note(withdrawal, account, GuildStorageMoves.Withdraw, part, 0)));
        saver.Failed();
        saver.Store.OnStep = null;
        await Store.ReleaseAsync(withdrawal.Hold, default);
        await Store.ReleaseAsync(withdrawal.Hold, default);   // twice changes nothing
        (await Store.ReadAsync(account, default)).Entries.ShouldHaveSingleItem().Quantity.ShouldBe(5);
        (await CarriedAsync(me)).ShouldBeEmpty();

        // The whole currency and the part land; a release after the landing changes nothing.
        withdrawal = await Store.HoldWithdrawAsync(account, me, draughts.Id, 2, 0, NewId, Now, default);
        part = withdrawal.Entry!;
        var cash = await Store.HoldWithdrawAsync(account, me, null, 0, 100, NewId, Now, default);
        cash.Refusal.ShouldBeNull();
        (await saver.SaveAsync([part], 300, Note(withdrawal, account, GuildStorageMoves.Withdraw, part, 0), Note(cash, account, GuildStorageMoves.Withdraw, null, 100)))
            .ShouldBeOfType<SaveResult.Saved>();
        await Store.ReleaseAsync(withdrawal.Hold, default);
        await Store.ReleaseAsync(cash.Hold, default);
        view = await Store.ReadAsync(account, default);
        (view.Entries.ShouldHaveSingleItem(), view.Currency).ShouldBe((draughts with { Quantity = 3 }, 0L));
        (await CarriedAsync(me)).ShouldBe([part.Id]);
        (await HoldsAsync(account)).ShouldBe(0);
    }

    [DatabaseFact]
    public async Task A_withdrawal_whose_hold_is_gone_rolls_the_save_back_rather_than_make_the_item_twice()
    {
        var account = await AccountAsync();
        var me = await CharacterAsync(account);
        var saver = await ClaimAsync(me, [], 0);
        var blade = new InventoryEntry(NewId(), "item.iron_blade", 1) { Refine = 2, Cards = ["item.gelcap_card"], Crafter = Guid.NewGuid() };   // T-1022: and its crafter's stamp
        await DepositAsync(account, me, blade);
        var withdrawal = await Store.HoldWithdrawAsync(account, me, blade.Id, 1, 0, NewId, Now, default);
        withdrawal.Entry.ShouldBe(blade, "a whole entry keeps its id, cards, refine and crafter's stamp");
        await Store.ReleaseAsync(withdrawal.Hold, default);   // as if undone meanwhile
        (await Store.ReadAsync(account, default)).Entries.ShouldHaveSingleItem().ShouldBe(blade);

        await Should.ThrowAsync<InvalidOperationException>(() => saver.SaveAsync([blade], 0, Note(withdrawal, account, GuildStorageMoves.Withdraw, blade, 0)));
        saver.Failed();
        (await CarriedAsync(me)).ShouldBeEmpty("the save rolled back");
        (await Store.ReadAsync(account, default)).Entries.ShouldHaveSingleItem().ShouldBe(blade);
    }

    // ---- one storage for the account --------------------------------------------------------------------------------------------------------------

    [DatabaseFact]
    public async Task Two_characters_of_an_account_share_one_storage_and_a_crash_of_one_is_undone_at_the_others_claim_once_no_run_holds_it()
    {
        var account = await AccountAsync();
        var first = await CharacterAsync(account);
        var second = await CharacterAsync(account);
        var tonic = new InventoryEntry(NewId(), "item.focus_tonic", 4);

        // The first puts a stack and coins in; the second, on another server's run, takes them out.
        var one = await ClaimAsync(first, [tonic], 50);
        var hold = await Store.HoldDepositAsync(account, first, true, 0, 50, 1_000, Now, default);
        var coins = await Store.HoldDepositAsync(account, first, false, 50, 50, 1_000, Now, default);
        (await one.SaveAsync([], 0, Note(hold, account, GuildStorageMoves.Deposit, tonic, 0), Note(coins, account, GuildStorageMoves.Deposit, null, 50))).ShouldBeOfType<SaveResult.Saved>();
        await one.Store.EndRunAsync(one.Run, default);

        var two = await ClaimAsync(second, [], 0);
        var view = await Store.ReadAsync(account, default);
        (view.Entries.ShouldHaveSingleItem(), view.Currency).ShouldBe((tonic, 50L));
        var taken = await Store.HoldWithdrawAsync(account, second, tonic.Id, 4, 0, NewId, Now, default);
        (await two.SaveAsync([taken.Entry!], 0, Note(taken, account, GuildStorageMoves.Withdraw, taken.Entry, 0))).ShouldBeOfType<SaveResult.Saved>();
        (await CarriedAsync(second)).ShouldBe([tonic.Id], "the same entry, now the second character's");
        (await CarriedAsync(first)).ShouldBeEmpty();

        // The second's move whose save never lands, while its run is alive: the first's claim must not undo it (that stay may still save).
        var pending = await Store.HoldWithdrawAsync(account, second, null, 0, 50, NewId, Now, default);
        pending.Refusal.ShouldBeNull();
        one = await ClaimAsync(first, [], 0);
        (await HoldsAsync(account)).ShouldBe(1, "held by a live run");
        // Its run ends (a crash, then the player picks the other character): the next claim of any character of the account undoes it.
        await two.Store.EndRunAsync(two.Run, default);
        await one.Store.EndRunAsync(one.Run, default);
        one = await ClaimAsync(first, [], 0);
        (await HoldsAsync(account)).ShouldBe(0);
        (await Store.ReadAsync(account, default)).Currency.ShouldBe(50, "the coins are back");

        // Another account's storage is another storage.
        (await Store.ReadAsync(await AccountAsync(), default)).Entries.ShouldBeEmpty();
    }

    [DatabaseFact]
    public async Task Two_characters_withdrawing_the_last_unit_on_two_stores_at_once_never_both_get_it()
    {
        var account = await AccountAsync();
        var first = await CharacterAsync(account);
        var second = await CharacterAsync(account);
        for (var round = 0; round < 8; round++)
        {
            var last = new InventoryEntry(NewId(), Draught, 1);
            await DepositAsync(account, first, last, round == 0 ? 10 : 0);
            var one = new PostgresPersonalStorageStore(Database);
            var two = new PostgresPersonalStorageStore(Database);
            var results = await Task.WhenAll(
                Task.Run(() => one.HoldWithdrawAsync(account, first, last.Id, 1, 0, NewId, Now, default)), Task.Run(() => two.HoldWithdrawAsync(account, second, last.Id, 1, 0, NewId, Now, default)),
                Task.Run(() => one.HoldWithdrawAsync(account, first, null, 0, 10, NewId, Now, default)), Task.Run(() => two.HoldWithdrawAsync(account, second, null, 0, 10, NewId, Now, default)));
            results.Take(2).Count(r => r.Refusal is null).ShouldBe(1, "one of the two gets the last unit");
            results.Take(2).Single(r => r.Refusal is not null).Refusal.ShouldBe(StorageReasons.ItemGone);
            results.Skip(2).Count(r => r.Refusal is null).ShouldBe(round == 0 ? 1 : 0, "the last coins too");
            foreach (var landed in results.Where(r => r.Refusal is null))
            {
                var mover = landed == results[0] || landed == results[2] ? first : second;
                await LandAsync(new PersonalStorageMove(landed.Hold, account, GuildStorageMoves.Withdraw, landed.Entry, landed.Entry is null ? 10 : 0), mover);
            }
        }
        (await HoldsAsync(account)).ShouldBe(0);
        (await Store.ReadAsync(account, default)).ShouldSatisfyAllConditions(v => v.Entries.ShouldBeEmpty(), v => v.Currency.ShouldBe(0));
    }

    // ---- room and currency -----------------------------------------------------------------------------------------------------------------

    [DatabaseFact]
    public async Task Room_and_the_currency_limit_are_checked_by_the_database_and_moves_under_way_count()
    {
        var account = await AccountAsync();
        var me = await CharacterAsync(account);
        var entry = new InventoryEntry(NewId(), Draught, 2);
        await DepositAsync(account, me, entry, 40);

        (await Store.HoldWithdrawAsync(account, me, entry.Id, 3, 0, NewId, Now, default)).Refusal.ShouldBe(StorageReasons.ItemGone, "more units than there are");
        (await Store.HoldWithdrawAsync(account, me, 424_242, 1, 0, NewId, Now, default)).Refusal.ShouldBe(StorageReasons.ItemGone);
        (await Store.HoldWithdrawAsync(account, me, null, 0, 41, NewId, Now, default)).Refusal.ShouldBe(StorageReasons.ItemGone);
        (await Store.HoldWithdrawAsync(await AccountAsync(), me, entry.Id, 1, 0, NewId, Now, default)).Refusal.ShouldBe(StorageReasons.ItemGone, "not in that account's storage");

        // Room: a hold keeps its place, so two deposits for the last place cannot both have it; a withdrawal under way keeps its place too (it may come back).
        var first = await Store.HoldDepositAsync(account, me, true, 0, 2, 100, Now, default);
        first.Refusal.ShouldBeNull();
        (await Store.HoldDepositAsync(account, me, true, 0, 2, 100, Now, default)).Refusal.ShouldBe(StorageReasons.StorageFull);
        await Store.ReleaseAsync(first.Hold, default);
        var out1 = await Store.HoldWithdrawAsync(account, me, entry.Id, 1, 0, NewId, Now, default);
        (await Store.HoldDepositAsync(account, me, true, 0, 2, 100, Now, default)).Refusal.ShouldBe(StorageReasons.StorageFull, "the part under way holds the second place");
        await Store.ReleaseAsync(out1.Hold, default);
        (await Store.ReadAsync(account, default)).Entries.ShouldHaveSingleItem().Quantity.ShouldBe(2, "merged back");

        // Currency: the limit counts what is on its way; never limited by weight (nothing here weighs).
        var coins = await Store.HoldDepositAsync(account, me, false, 50, 2, 100, Now, default);
        coins.Refusal.ShouldBeNull();
        (await Store.HoldDepositAsync(account, me, false, 11, 2, 100, Now, default)).Refusal.ShouldBe(StorageReasons.StorageFull);
        (await Store.HoldDepositAsync(account, me, false, 10, 2, 100, Now, default)).Refusal.ShouldBeNull("exactly the limit");
        (await Store.HoldDepositAsync(account, me, false, 1, 2, 0, Now, default)).Refusal.ShouldBe(StorageReasons.StorageFull, "a storage that holds no currency");
    }

    // ---- the service: tick refusals and a disconnect before the save ---------------------------------------------------------------------------

    private sealed class Sink : IChatSink
    {
        public List<ServerMessage> Posted { get; } = new();

        public void Post(ServerMessage message, byte[] bytes)
        {
            lock (Posted) Posted.Add(message);
        }
    }

    private PersonalStorage Service(Func<StorageTransfer, (string? Refusal, bool Lands)> tick, double perMinute = 600, int burst = 100) =>
        new(new StorageBalanceDef { MaxEntries = 10, MaxCurrency = 1_000 }, Store, NewId, intent =>
        {
            var transfer = (StorageTransfer)intent;
            _ = Task.Run(async () =>
            {
                if (!transfer.TryStart()) return;
                var (refusal, lands) = tick(transfer);
                if (refusal is not null)
                {
                    transfer.Refuse(refusal);
                    return;
                }
                var entry = transfer.Entry ?? (transfer.EntryId is { } id ? new InventoryEntry(id, Draught, transfer.Quantity) : null);
                var note = StaffNote.ForPersonalStorage(transfer.ToMove(entry));
                transfer.Moved(note);
                if (lands) await LandAsync(transfer.ToMove(entry), _movers[transfer.Entity]);   // as the save would
                note.Settle(lands);   // a stay that ended before its save: never landed
            });
            return true;
        }, 2_000, perMinute, burst, _time, _log);

    private readonly Dictionary<EntityId, Guid> _movers = new();

    private ChatPeer Peer(Guid? account, Guid? character, Sink sink)
    {
        var entity = new EntityId(Interlocked.Increment(ref _lastEntity));
        if (character is { } c) _movers[entity] = c;
        return new ChatPeer(entity, "P", account, character, "map.test", sink);
    }

    [DatabaseFact]
    public async Task A_refusal_on_the_tick_or_a_disconnect_before_the_save_undoes_the_hold_and_the_answers_say_why()
    {
        var account = await AccountAsync();
        var me = await CharacterAsync(account);
        var entry = new InventoryEntry(NewId(), Draught, 3);
        await DepositAsync(account, me, entry, 30);
        var sink = new Sink();
        var peer = Peer(account, me, sink);

        await Service(_ => (StorageReasons.InventoryFull, true)).HandleAsync(peer, new StorageWithdrawMessage(entry.Id, 3, 0), default);
        await Service(_ => (StorageReasons.TooHeavy, true)).HandleAsync(peer, new StorageWithdrawMessage(entry.Id, 1, 0), default);
        await Service(_ => (StorageReasons.OutOfRange, true)).HandleAsync(peer, new StorageDepositMessage(NewId(), 1, 0), default);
        var gone = Service(_ => (null, false));
        await gone.HandleAsync(peer, new StorageWithdrawMessage(entry.Id, 1, 0), default);
        await gone.HandleAsync(peer, new StorageWithdrawMessage(null, 0, 30), default);
        await gone.HandleAsync(peer, new StorageDepositMessage(1, 0, 0), default);
        await gone.HandleAsync(peer, new StorageDepositMessage(1, 1, 5), default);
        sink.Posted.Cast<RejectedMessage>().Select(r => (r.Intent, r.Reason)).ShouldBe([
            (MessageTypes.StorageWithdraw, StorageReasons.InventoryFull), (MessageTypes.StorageWithdraw, StorageReasons.TooHeavy), (MessageTypes.StorageDeposit, StorageReasons.OutOfRange),
            (MessageTypes.StorageWithdraw, StorageReasons.Unavailable), (MessageTypes.StorageWithdraw, StorageReasons.Unavailable),
            (MessageTypes.StorageDeposit, StorageReasons.ItemGone), (MessageTypes.StorageDeposit, StorageReasons.ItemGone)]);
        var view = await Store.ReadAsync(account, default);
        (view.Entries.ShouldHaveSingleItem(), view.Currency).ShouldBe((entry, 30L));
        (await HoldsAsync(account)).ShouldBe(0);

        // A move that lands is answered with the storage as it is now; showing it at the service's opening is the same message.
        sink.Posted.Clear();
        var works = Service(_ => (null, true));
        await works.HandleAsync(peer, new StorageWithdrawMessage(null, 0, 30), default);
        var answer = sink.Posted.ShouldHaveSingleItem().ShouldBeOfType<StorageMessage>();
        (answer.Size, answer.Currency, answer.Entries.ShouldHaveSingleItem().Id).ShouldBe((10, 0L, entry.Id));
        await works.ShowAsync(peer, default);
        var shown = sink.Posted.Last().ShouldBeOfType<StorageMessage>();
        (shown.Size, shown.Currency, shown.Entries.ShouldHaveSingleItem()).ShouldBe((answer.Size, answer.Currency, answer.Entries.Single()));
        _log.Lines.ShouldContain(l => l.Contains("[storage] withdraw by", StringComparison.Ordinal) && l.Contains("landed", StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task A_dev_login_has_no_storage_and_an_account_has_a_rate_limit()
    {
        var account = await AccountAsync();
        var me = await CharacterAsync(account);
        var sink = new Sink();
        var works = Service(_ => (null, true), perMinute: 0.001, burst: 2);
        await works.HandleAsync(Peer(null, null, sink), new StorageDepositMessage(null, 0, 5), default);
        await works.ShowAsync(Peer(null, null, sink), default);
        sink.Posted.Cast<RejectedMessage>().ShouldHaveSingleItem().Reason.ShouldBe(StorageReasons.Unavailable, "nothing is shown to a dev login");

        sink.Posted.Clear();
        var peer = Peer(account, me, sink);
        await works.HandleAsync(peer, new StorageDepositMessage(null, 0, 5), default);
        await works.HandleAsync(peer, new StorageDepositMessage(null, 0, 5), default);
        await works.HandleAsync(Peer(account, me, sink), new StorageDepositMessage(null, 0, 5), default);   // another character of the same account shares the limit
        sink.Posted.OfType<StorageMessage>().Count().ShouldBe(2);
        sink.Posted.OfType<RejectedMessage>().ShouldHaveSingleItem().Reason.ShouldBe(StorageReasons.RateLimited);
        (await Store.ReadAsync(account, default)).Currency.ShouldBe(10);
    }

    // ---- erasure -----------------------------------------------------------------------------------------------------------------------------

    [DatabaseFact]
    public async Task Erasing_the_account_takes_its_storage_and_deleting_a_character_keeps_it()
    {
        var account = await AccountAsync();
        var first = await CharacterAsync(account);
        var second = await CharacterAsync(account);
        await DepositAsync(account, first, new InventoryEntry(NewId(), Draught, 2), 5);
        var pending = await Store.HoldWithdrawAsync(account, first, null, 0, 5, NewId, Now, default);
        pending.Refusal.ShouldBeNull();

        // Deleting the mover keeps the account's storage; its stale hold is undone at the next claim of the account's other character.
        (await Accounts.DeleteCharacterAsync(account, first, Now, default)).ShouldBe(DeleteCharacterOutcome.Deleted);
        (await Store.ReadAsync(account, default)).Entries.ShouldHaveSingleItem();
        var saver = await ClaimAsync(second, [], 0);
        await saver.Store.EndRunAsync(saver.Run, default);
        (await Store.ReadAsync(account, default)).Currency.ShouldBe(5);

        var other = await AccountAsync();
        await DepositAsync(other, await CharacterAsync(other), new InventoryEntry(NewId(), Draught, 1));
        (await Accounts.TryRequestErasureAsync(account, "hash", Now, Now, default)).ShouldNotBeNull();
        (await Accounts.EraseAsync(account, Now, default)).ShouldBe(EraseOutcome.Erased);
        await using var db = Database.Open();
        (await db.AccountStorage.CountAsync(s => s.AccountId == account)).ShouldBe(0);
        (await db.AccountStorage.CountAsync(s => s.AccountId == other && s.ItemId != null)).ShouldBe(1, "another account's storage stays");
    }

    // ---- property: random sequences on the real store ----------------------------------------------------------------------------------------

    /// <summary>
    /// Random deposits and withdrawals of two characters of one account on two stores, each landing or never landing (then undone by a release or by a claim), with the bags as the saves left
    /// them: after every step every item id is in exactly one place (a bag, the storage, or a hold under way) and units and coins add up.
    /// </summary>
    [DatabaseFact]
    public async Task Random_sequences_on_the_real_store_count_every_item_and_coin()
    {
        var account = await AccountAsync();
        var a = await CharacterAsync(account);
        var b = await CharacterAsync(account);
        var bags = new Dictionary<Guid, List<InventoryEntry>>();
        var coins = new Dictionary<Guid, long> { [a] = 300, [b] = 300 };
        foreach (var who in new[] { a, b }) bags[who] = [new InventoryEntry(NewId(), Draught, 6), new InventoryEntry(NewId(), "item.iron_blade", 1) { Refine = 3 }];
        var stores = new[] { new PostgresPersonalStorageStore(Database), new PostgresPersonalStorageStore(Database) };
        var random = new Random(818);
        var startUnits = bags.Values.Sum(l => l.Sum(e => e.Quantity));
        for (var step = 0; step < 60; step++)
        {
            var who = random.Next(2) == 0 ? a : b;
            var bag = bags[who];
            var store = stores[random.Next(2)];
            var lands = random.Next(3) != 0;
            PersonalStorageHold hold;
            PersonalStorageMove move;
            List<InventoryEntry> after = bag.ToList();
            var currencyAfter = coins[who];
            if (random.Next(2) == 0)
            {
                if (bag.Count > 0 && random.Next(3) != 0)
                {
                    var entry = bag[random.Next(bag.Count)];
                    var quantity = random.Next(1, entry.Quantity + 1);
                    hold = await store.HoldDepositAsync(account, who, true, 0, 6, 10_000, Now, default);
                    if (hold.Refusal is not null) continue;
                    var moved = quantity == entry.Quantity ? entry : new InventoryEntry(NewId(), entry.ItemId, quantity);
                    after.Remove(entry);
                    if (quantity < entry.Quantity) after.Add(entry with { Quantity = entry.Quantity - quantity });
                    move = new PersonalStorageMove(hold.Hold, account, GuildStorageMoves.Deposit, moved, 0);
                }
                else
                {
                    var amount = random.Next(0, (int)coins[who] + 1);
                    if (amount == 0) continue;
                    hold = await store.HoldDepositAsync(account, who, false, amount, 6, 10_000, Now, default);
                    if (hold.Refusal is not null) continue;
                    currencyAfter -= amount;
                    move = new PersonalStorageMove(hold.Hold, account, GuildStorageMoves.Deposit, null, amount);
                }
            }
            else
            {
                var view = await store.ReadAsync(account, default);
                if (view.Entries.Count > 0 && random.Next(3) != 0)
                {
                    var entry = view.Entries[random.Next(view.Entries.Count)];
                    hold = await store.HoldWithdrawAsync(account, who, entry.Id, random.Next(1, entry.Quantity + 1), 0, NewId, Now, default);
                    if (hold.Refusal is not null) continue;
                    after.Add(hold.Entry!);
                    move = new PersonalStorageMove(hold.Hold, account, GuildStorageMoves.Withdraw, hold.Entry, 0);
                }
                else
                {
                    if (view.Currency == 0) continue;
                    var amount = random.Next(1, (int)view.Currency + 1);
                    hold = await store.HoldWithdrawAsync(account, who, null, 0, amount, NewId, Now, default);
                    if (hold.Refusal is not null) continue;
                    currencyAfter += amount;
                    move = new PersonalStorageMove(hold.Hold, account, GuildStorageMoves.Withdraw, null, amount);
                }
            }
            if (lands)
            {
                await LandAsync(move, who);
                bags[who] = after;
                coins[who] = currencyAfter;
            }
            else await store.ReleaseAsync(hold.Hold, default);

            (await HoldsAsync(account)).ShouldBe(0, $"step {step}");
            var storage = await Store.ReadAsync(account, default);
            var ids = bags.Values.SelectMany(l => l.Select(e => e.Id)).Concat(storage.Entries.Select(e => e.Id)).ToList();
            ids.Distinct().Count().ShouldBe(ids.Count, $"step {step}: an id in two places");
            (bags.Values.Sum(l => l.Sum(e => e.Quantity)) + storage.Entries.Sum(e => e.Quantity)).ShouldBe(startUnits, $"step {step}: units");
            (coins.Values.Sum() + storage.Currency).ShouldBe(600, $"step {step}: coins");
        }
    }
}
