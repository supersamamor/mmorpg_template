using System.Text;
using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
using Game.Client.Core.Storage;
using Game.Content.ClientExport;
using Game.Shared.Protocol;
using Game.Shared.Random;
using Game.Shared.Vocabulary;
using Game.Shared.World;
using Game.Tests.World;
using ClientSession = Game.Client.Core.ClientSession;

namespace Game.Tests.Client;

/// <summary>
/// The client's half of personal storage (T-818): what it holds of the <c>storage</c> message while the service is open, what it sends (an entry and a count, or coins), refusals in words,
/// and the window's source (no log, every move offered; the server decides).
/// </summary>
public class StorageClientTests
{
    private sealed class ScriptedSocket : IClientSocket
    {
        public readonly Queue<SocketEvent> Events = new();
        public readonly List<string> Sent = new();

        public void Open(string url)
        {
        }

        public void Send(byte[] utf8) => Sent.Add(Encoding.UTF8.GetString(utf8));

        public void Close()
        {
        }

        public bool TryDequeue(out SocketEvent socketEvent) => Events.TryDequeue(out socketEvent);

        public void Push(ServerMessage message) => Events.Enqueue(new SocketEvent(SocketEventKind.Message, message));
    }

    private static readonly StorageMessage Held = new(100, 1200, [new InventoryEntryRecord(981, "item.healing_draught", 5)]);

    private static (ClientSession Session, ScriptedSocket Socket) Playing()
    {
        var file = ClientBundleExporter.Export(TestGrids.SampleContent);
        DisplayBundle.TryRead(file.FileBytes, out var bundle, out _).ShouldBe(BundleStatus.Ok);
        var socket = new ScriptedSocket();
        var session = new ClientSession(new ClientConfig { AllowCleartext = true }, bundle!, socket, new Pcg32Random(1));
        session.Login("Ada", 0);
        socket.Events.Enqueue(new SocketEvent(SocketEventKind.Opened));
        socket.Push(new WelcomeMessage(1, 1, "map.starter_meadow", 10, null, "secret-token"));
        socket.Push(new SnapshotMessage(1, "map.starter_meadow", 1,
            [new(1, EntityKinds.Player, "job.wanderer", new GridCell(12, 12), Directions.N, null, 0), new(12, EntityKinds.Npc, "npc.merchant", new GridCell(12, 9), Directions.S, null, 0)],
            new VitalsRecord(40, 40, 10, 10)));
        session.Update(0, 0);
        session.Connection.Phase.ShouldBe(ConnectionPhase.Online);
        socket.Sent.Clear();
        return (session, socket);
    }

    private static ClientSession Open(out ScriptedSocket socket)
    {
        var (session, s) = Playing();
        s.Push(new ServiceOpenedMessage(ServiceIds.Storage, 12));
        s.Push(Held);
        s.Push(new DialogueEndedMessage(DialogueEndReasons.Finished));
        session.Update(1, 1);
        socket = s;
        return session;
    }

    [Fact]
    public void The_storage_arrives_with_its_service_and_a_finished_dialogue_leaves_it_open()
    {
        var session = Open(out _);
        session.Storage.Storage.ShouldBe(Held);
        session.Dialogue.Service.ShouldBe(ServiceIds.Storage);
        var source = new PersonalStorageSource(session);
        (source.Available, source.OpensItself, source.HasLog).ShouldBe((true, true, false));
        var shaped = source.Storage!;
        (shaped.Size, shaped.Currency, shaped.Entries.Single().Id, shaped.Log).ShouldBe((100, 1200L, 981L, (IReadOnlyList<GuildStorageLogRecord>?)null));
        source.Storage.ShouldBeSameAs(shaped, "the same message is shaped once");
        source.May(GuildPermissions.StorageItems).ShouldBeTrue();
        source.May(GuildPermissions.StorageCurrency).ShouldBeTrue();
        source.May(GuildPermissions.StorageLog).ShouldBeFalse();
    }

    [Fact]
    public void A_storage_without_its_service_open_is_old_news()
    {
        var (session, socket) = Playing();
        socket.Push(Held);
        session.Update(1, 1);
        session.Storage.Storage.ShouldBeNull();
        new PersonalStorageSource(session).Available.ShouldBeFalse();
    }

    [Theory]
    [InlineData(DialogueEndReasons.Closed)]
    [InlineData(DialogueEndReasons.MovedAway)]
    [InlineData(DialogueEndReasons.Warped)]
    [InlineData(DialogueEndReasons.Died)]
    public void Any_other_ending_closes_the_storage(string reason)
    {
        var session = Open(out var socket);
        socket.Push(new DialogueEndedMessage(reason));
        session.Update(2, 2);
        session.Storage.Storage.ShouldBeNull();
        new PersonalStorageSource(session).Available.ShouldBeFalse();
    }

    [Fact]
    public void Moves_are_intents_only_and_closing_the_window_ends_the_dialogue()
    {
        var session = Open(out var socket);
        session.DepositToStorage(44, 3);
        session.DepositCurrencyToStorage(150);
        session.WithdrawFromStorage(981, 2);
        session.WithdrawCurrencyFromStorage(100);
        session.WithdrawFromStorage(981, 0);   // nothing
        session.DepositCurrencyToStorage(0);   // nothing
        socket.Sent.ShouldBe([
            """{"type":"storage_deposit","entry":44,"quantity":3}""", """{"type":"storage_deposit","currency":150}""",
            """{"type":"storage_withdraw","entry":981,"quantity":2}""", """{"type":"storage_withdraw","currency":100}"""]);

        socket.Sent.Clear();
        new PersonalStorageSource(session).Closed();
        socket.Sent.ShouldBe(["""{"type":"dialogue_close"}"""]);
        (session.Dialogue.Service, session.Storage.Storage).ShouldBe(((string?)null, (StorageMessage?)null));
        session.DepositCurrencyToStorage(5);
        socket.Sent.Count.ShouldBe(1, "no service, no move");
    }

    [Fact]
    public void A_refusal_is_said_in_words_and_one_for_the_service_or_the_range_closes_the_storage()
    {
        var session = Open(out var socket);
        socket.Push(new RejectedMessage(MessageTypes.StorageWithdraw, StorageReasons.TooHeavy, null, Entry: 981));
        session.Update(2, 2);
        session.Storage.Notice.ShouldBe(UiText.StorageRefused(StorageReasons.TooHeavy));
        session.Ui.Flash.ShouldBe(UiText.StorageRefused(StorageReasons.TooHeavy));
        new PersonalStorageSource(session).Notice.ShouldBe(session.Storage.Notice);
        socket.Push(Held);
        session.Update(3, 3);
        session.Storage.Notice.ShouldBeNull("a storage that arrives after a landed move clears it");

        socket.Push(new RejectedMessage(MessageTypes.StorageDeposit, StorageReasons.OutOfRange, null));
        session.Update(4, 4);
        (session.Dialogue.Service, session.Storage.Storage).ShouldBe(((string?)null, (StorageMessage?)null));
    }

    [Fact]
    public void A_full_storage_message_stays_small_for_the_mobile_budget()
    {
        // ARCHITECTURE §9: the largest storage (storage.max_entries of the longest ids, four cards, the largest numbers) is one message per open or landed move, never per tick.
        var size = TestGrids.SampleContent.Balance.Storage.MaxEntries;
        var id = new string('w', 24);
        var entries = Enumerable.Range(0, size).Select(i => new InventoryEntryRecord(1_099_511_627_776L + i, "item." + id, 99, null, ["item." + id, "item." + id, "item." + id, "item." + id], 10)).ToList();
        var bytes = Game.Server.Net.ProtocolJson.ToBytes(new StorageMessage(size, long.MaxValue, entries));
        bytes.Length.ShouldBeLessThan(25_000, "under 2.5 s of the 10 KB/s budget, once per move");
    }

    [Fact]
    public void Every_storage_reason_has_its_own_words()
    {
        foreach (var reason in StorageReasons.All.Where(r => r != StorageReasons.Unavailable))
            UiText.StorageRefused(reason).ShouldNotBe(UiText.StorageRefused("something_new"), reason);
        UiText.DialogueRefused(DialogueReasons.CannotAfford).ShouldNotBeEmpty("a fee the player cannot pay");
    }
}
