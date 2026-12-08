using Game.Content.Registry;
using Game.Server.Chat;
using Game.Server.DungeonQueue;
using Game.Server.Party;
using Game.Server.World;
using Game.Server.World.DungeonQueue;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Tests.Accounts;
using Game.Tests.Chat;
using Game.Tests.Instances;
using Game.Tests.Party;

namespace Game.Tests.DungeonQueue;

/// <summary>
/// The dungeon queue on the whole server pipeline, ticked by hand (T-1021): <see cref="InstanceKit"/>'s hub and dungeon, the dungeon with a queue for one tank
/// and one of any role (levels 10 to 50) and a clear reward of 100; the real party service and queue service over a directory the test sets; a fake wall time
/// for the confirm timeout and the rig's manual clock for the way in.
/// </summary>
internal sealed class QueueRig
{
    public const string Tank = "job.warden", Healer = "job.company_nurse", Damage = "job.sales_marketing", Support = "job.project_manager";
    public const long ClearReward = 100;

    public readonly InstanceRig World;
    public readonly FakePartyDirectory Directory = new();
    public readonly FakeTime Time = new() { Now = new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero) };
    public readonly PartyService Party;
    public readonly QueueService Queue;
    public readonly QueueContent Content;

    public static MapQueueDef Pair { get; } = new()
    {
        Composition = [new QueueSlotDef { Role = JobRoles.Tank, Count = 1 }, new QueueSlotDef { Role = QueueSlotRoles.Any, Count = 1 }],
        MinLevel = 10,
        MaxLevel = 50,
    };

    public static ContentDatabase Build(MapQueueDef? queue = null, Func<BalanceDef, BalanceDef>? balance = null, bool liveEvents = false, bool bossDrops = false) =>
        InstanceKit.Build(dungeon: m => m with { Queue = queue ?? Pair, ClearReward = new InstanceRewardDef { Currency = ClearReward } }, balance: balance, liveEvents: liveEvents,
            bossDrops: bossDrops);

    public QueueRig(ContentDatabase? content = null, ulong seed = 1021, long? utcNowMs = null)
    {
        World = new InstanceRig(content ?? Build(), seed, utcNowMs: utcNowMs);
        Content = QueueContent.From(World.Content);
        var limits = new PartyOptions { InviteBurst = 100, InvitesPerMinute = 100 };
        Party = new PartyService(World.Content.Balance.Party, limits, World.Parties, Directory, Time, World.Log);
        Queue = new QueueService(Content, new QueueOptions { RequestBurst = 1000, RequestsPerMinute = 1000 }, World.Queue, World.Parties, Party, Directory, Time, World.Clock, World.Log);
    }

    /// <summary>A character of <paramref name="job"/> at <paramref name="level"/>, playing.</summary>
    public ChatPeer Join(string name, string job = Damage, int level = 20)
    {
        var id = World.Join();
        var state = World.Progress(id);
        state.JobId = job;
        state.BaseLevel = level;
        return Directory.Add(id.Value, name, World.StartMap);
    }

    /// <summary>The world answers what the service asked and acts on what it decided; then the service looks.</summary>
    public void Pulse()
    {
        World.Ticks(3);
        Queue.Pulse();
        World.Ticks(3);
    }

    public void QueueUp(ChatPeer peer, params string[] dungeons)
    {
        Queue.Handle(peer, new QueueJoinMessage(dungeons));
        Pulse();
    }

    public void Answer(ChatPeer peer, bool accept = true)
    {
        Queue.Handle(peer, new QueueAnswerMessage(accept));
        World.Ticks(3);
    }

    /// <summary>Makes the two a party led by the first, through the party service.</summary>
    public void MakeParty(ChatPeer leader, params ChatPeer[] members) => Party.Assemble([leader, .. members]).ShouldBeTrue();

    public IReadOnlyList<ServerMessage> Said(ChatPeer peer) => ((ListSink)peer.Sink).Messages;

    public IReadOnlyList<string> Notices(ChatPeer peer) => Said(peer).OfType<QueueNoticeMessage>().Select(n => n.Notice).ToList();

    public QueueRefusedMessage? Refusal(ChatPeer peer) => Said(peer).OfType<QueueRefusedMessage>().LastOrDefault();

    public QueueMessage Status(ChatPeer peer) => Said(peer).OfType<QueueMessage>().Last();

    public QueueMatchMessage? Match(ChatPeer peer) => Said(peer).OfType<QueueMatchMessage>().LastOrDefault();

    public Entity Entity(ChatPeer peer) => World.Get(peer.Character);

    /// <summary>The map the character stands on; empty while it is between two maps.</summary>
    public string MapOf(ChatPeer peer) => World.World.TryGetInstanceOf(peer.Character, out var instance) && instance!.TryGetEntity(peer.Character, out _) ? instance.MapId : string.Empty;

    public long Currency(ChatPeer peer) => World.Inventories.TryGet(peer.Character, out var bag) ? bag.Currency : 0;

    /// <summary>Queues the two (a tank and one other), confirms for both and ticks until both stand in the dungeon.</summary>
    public void Run(ChatPeer tank, ChatPeer other)
    {
        QueueUp(tank);
        QueueUp(other);
        Match(tank).ShouldNotBeNull();
        Answer(tank);
        Answer(other);
        World.TickUntil(() => MapOf(tank) == InstanceKit.Dungeon && MapOf(other) == InstanceKit.Dungeon, 50, "both inside");
        Pulse();
    }
}
