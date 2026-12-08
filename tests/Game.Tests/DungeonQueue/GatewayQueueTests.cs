using Game.Server.DungeonQueue;
using Game.Server.Party;
using Game.Server.World.DungeonQueue;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.Network;

namespace Game.Tests.DungeonQueue;

/// <summary>
/// T-1021 on the real server stack (sockets, instances on their own threads, the real content): a client asks how the queue stands and is told its role, the
/// two dungeons and which roles are short there; and every refusal reaches its owner over the wire with its intent and reason.
/// </summary>
[Collection(TimingCollection.Name)]
public sealed class GatewayQueueTests
{
    private static async Task<(GatewayRig Rig, PartyService Party, QueueService Queue)> StartAsync()
    {
        var rig = await GatewayRig.StartAsync();
        var directory = new GatewayPartyDirectory(rig.Gateway, null);
        var party = new PartyService(rig.Content.Balance.Party, new PartyOptions(), rig.Parties, directory, TimeProvider.System, rig.Log);
        var queue = new QueueService(QueueContent.From(rig.Content), new QueueOptions { PulseMs = 50 }, rig.QueueRoster, rig.Parties, party, directory, TimeProvider.System, rig.TickClock, rig.Log);
        rig.Gateway.Party = party;
        rig.Gateway.DungeonQueue = queue;
        queue.Start();
        return (rig, party, queue);
    }

    [Fact]
    public async Task A_client_is_told_how_the_queue_stands_and_every_refusal_comes_back_with_its_reason()
    {
        var (rig, party, queue) = await StartAsync();
        await using var _ = rig;
        await using var __ = party;
        await using var ___ = queue;
        var ada = await rig.JoinAsync("ada");

        await ada.SendAsync(new QueueLookMessage());
        var seen = await ada.WaitForAsync<QueueMessage>();
        (seen.State, seen.Role, seen.WaitedSeconds, seen.Bonus).ShouldBe((QueueStates.Idle, JobRoles.Damage, 0, null));
        seen.Offer!.Name.ShouldBe("Hazard Pay");
        seen.Dungeons.Select(d => (d.Id, d.Name)).ShouldBe([("map.after_hours_floor", "After-Hours Floor"), ("map.dagsa_underpass", "Dagsa Underpass")]);
        foreach (var dungeon in seen.Dungeons)
        {
            dungeon.Needs.ShouldBe([new QueueSlotRecord(JobRoles.Tank, 1), new QueueSlotRecord(JobRoles.Healer, 1), new QueueSlotRecord(QueueSlotRoles.Any, 3)]);
            dungeon.Short.ShouldBe([JobRoles.Tank, JobRoles.Healer], "nobody waits: both named roles are in short supply");
            (dungeon.MinLevel, dungeon.MaxLevel, dungeon.Queued, dungeon.Closed).ShouldBe((10, 0, false, QueueReasons.Level), "a new character is level 1");
        }

        async Task<QueueRefusedMessage> RefusedAsync(ClientMessage sent)
        {
            var before = ada.Messages.OfType<QueueRefusedMessage>().Count();
            await ada.SendAsync(sent);
            await Poll.UntilAsync(() => ada.Messages.OfType<QueueRefusedMessage>().Count(), n => n > before, "the refusal of " + sent.Type);
            return ada.Messages.OfType<QueueRefusedMessage>().Last();
        }

        var unknown = await RefusedAsync(new QueueJoinMessage(["map.skywalk"]));
        (unknown.Intent, unknown.Reason).ShouldBe((MessageTypes.QueueJoin, QueueReasons.NoDungeon));
        var low = await RefusedAsync(new QueueJoinMessage([]));
        (low.Intent, low.Reason, low.Name).ShouldBe((MessageTypes.QueueJoin, QueueReasons.Level, null));
        var leave = await RefusedAsync(new QueueLeaveMessage());
        (leave.Intent, leave.Reason).ShouldBe((MessageTypes.QueueLeave, QueueReasons.NotQueued));
        var answer = await RefusedAsync(new QueueAnswerMessage(true));
        (answer.Intent, answer.Reason).ShouldBe((MessageTypes.QueueAnswer, QueueReasons.NoMatch));
        queue.QueuedCount.ShouldBe(0);
        rig.Log.Lines.Where(l => l.StartsWith("ERROR", StringComparison.Ordinal) && l.Contains("[queue]", StringComparison.Ordinal)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_server_without_the_queue_ignores_its_messages()
    {
        await using var rig = await GatewayRig.StartAsync();
        var ada = await rig.JoinAsync("ada");
        await ada.SendAsync(new QueueLookMessage());
        await ada.SendAsync(new QueueJoinMessage([]));
        await ada.SendAsync(new PingMessage(7));
        (await ada.WaitForAsync<PongMessage>()).Seq.ShouldBe(7);
        ada.Messages.OfType<QueueMessage>().ShouldBeEmpty();
        ada.Messages.OfType<QueueRefusedMessage>().ShouldBeEmpty();
    }
}
