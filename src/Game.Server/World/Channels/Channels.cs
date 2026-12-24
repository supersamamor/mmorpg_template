using Game.Content.Registry;
using Game.Server.Events;
using Game.Server.World.Duo;
using Game.Server.World.Party;
using Game.Shared.Definitions;
using Game.Shared.Protocol;
using Game.Shared.Time;
using Game.Shared.Vocabulary;
using Game.Shared.World;

namespace Game.Server.World.Channels;

/// <summary>A channeled map's numbers (T-1025, from <c>MapDef.channels</c>).</summary>
/// <param name="MapId">The map.</param>
/// <param name="Players">Characters a channel holds before arrivals go to another, and the most a switch may find there.</param>
/// <param name="Max">The most channels open at once.</param>
public sealed record ChannelSpec(string MapId, int Players, int Max);

/// <summary>
/// Which maps have channels and the times that go with them (T-1025, ARCHITECTURE §5.3.3): built once from the content. A map with <c>channels</c> runs as
/// several full instances of itself; everything here is data, no map is named in code.
/// </summary>
public sealed class ChannelContent
{
    /// <summary>No map has channels.</summary>
    public static readonly ChannelContent None = new(new Dictionary<string, ChannelSpec>(StringComparer.Ordinal), new ChannelsBalanceDef());

    private readonly IReadOnlyDictionary<string, ChannelSpec> _specs;

    /// <summary>Creates the content from specs by map id and the <c>channels</c> section of <c>balance.yaml</c>.</summary>
    public ChannelContent(IReadOnlyDictionary<string, ChannelSpec> specs, ChannelsBalanceDef balance)
    {
        _specs = specs ?? throw new ArgumentNullException(nameof(specs));
        ArgumentNullException.ThrowIfNull(balance);
        SwitchCooldownMs = Math.Max(0, balance.SwitchCooldownSeconds) * 1000L;
        EmptyCloseTicks = Math.Max(1, (long)balance.EmptyCloseSeconds) * TickRate.Hz;
        RememberMs = Math.Max(0, balance.RememberSeconds) * 1000L;
    }

    /// <summary>The channeled maps of <paramref name="database"/>; throws when a block is out of range (the validator reports the same at load).</summary>
    public static ChannelContent From(ContentDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        var specs = new Dictionary<string, ChannelSpec>(StringComparer.Ordinal);
        foreach (var map in database.Maps.All)
        {
            if (map.Channels is not { } channels) continue;
            if (map.Instance != MapInstanceModes.Shared) throw new ArgumentException($"{map.Id}: channels needs instance: {MapInstanceModes.Shared}.");
            foreach (var problem in ChannelRules.Problems(channels)) throw new ArgumentException($"{map.Id}: {problem.Path} {problem.Message}.");
            specs.Add(map.Id, new ChannelSpec(map.Id, channels.Players, channels.Max));
        }
        foreach (var problem in ChannelRules.Problems(database.Balance.Channels)) throw new ArgumentException($"balance.yaml {problem.Path} {problem.Message}");
        return new ChannelContent(specs, database.Balance.Channels);
    }

    /// <summary>The channeled maps.</summary>
    public IEnumerable<string> MapIds => _specs.Keys;

    /// <summary>Milliseconds between two switches of one character.</summary>
    public long SwitchCooldownMs { get; }

    /// <summary>Ticks a channel other than the first stays open with nobody in it.</summary>
    public long EmptyCloseTicks { get; }

    /// <summary>Milliseconds the channel a character left the world on is remembered; 0: never.</summary>
    public long RememberMs { get; }

    /// <summary>The numbers of <paramref name="mapId"/>, or false when it has no channels.</summary>
    public bool TryGet(string mapId, out ChannelSpec spec) => _specs.TryGetValue(mapId, out spec!);
}

/// <summary>
/// Whose channel an arriving character follows (T-1025). The world keeps the channels and their loads; who belongs together is the game's.
/// Called on tick threads and on the thread of a login: it reads thread-safe rosters only.
/// </summary>
public interface IChannelPolicy
{
    /// <summary>The characters whose channel <paramref name="entity"/> follows when it arrives on a channeled map, most wanted first; itself never.</summary>
    IReadOnlyList<EntityId> Companions(Entity entity);
}

/// <summary>The game's policy: the party's leader first, then the duo partner.</summary>
public sealed class PartyChannelPolicy : IChannelPolicy
{
    private readonly PartyRoster _parties;
    private readonly DuoRoster? _duos;

    /// <summary>Creates the policy over the rosters the party and duo services write.</summary>
    public PartyChannelPolicy(PartyRoster parties, DuoRoster? duos = null)
    {
        _parties = parties ?? throw new ArgumentNullException(nameof(parties));
        _duos = duos;
    }

    /// <inheritdoc />
    public IReadOnlyList<EntityId> Companions(Entity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var leader = _parties.Of(entity.Id) is { } party && party.Leader != entity.Id ? party.Leader : (EntityId?)null;
        var partner = _duos?.Of(entity.Id)?.Partner;
        if (leader is null && partner is null) return [];
        if (leader is { } first && partner is { } second) return first == second ? [first] : [first, second];
        return [leader ?? partner!.Value];
    }
}

/// <summary>What a world needs to run channels (T-1025): which maps have them, and whom an arrival follows. Set on the pipeline (<see cref="SystemPipeline.Channeling"/>).</summary>
public sealed class Channeling
{
    /// <summary>Creates it.</summary>
    public Channeling(ChannelContent rules, IChannelPolicy policy)
    {
        Rules = rules ?? throw new ArgumentNullException(nameof(rules));
        Policy = policy ?? throw new ArgumentNullException(nameof(policy));
    }

    /// <summary>The channeled maps and the times.</summary>
    public ChannelContent Rules { get; }

    /// <summary>Whom an arrival follows.</summary>
    public IChannelPolicy Policy { get; }
}

/// <summary>
/// What makes a <see cref="MapInstance"/> one channel of a channeled map (T-1025): its number and who is inside. Channel 1 is made with the world and never
/// closes; the others are opened by an arrival that finds every channel full and closed by their own tick once empty for long enough.
/// </summary>
public sealed class MapChannel
{
    internal MapChannel(ChannelSpec spec, int number, long serial)
    {
        Spec = spec;
        Number = number;
        Serial = serial;
    }

    /// <summary>The map's numbers.</summary>
    public ChannelSpec Spec { get; }

    /// <summary>The channel's number as players see it, from 1. A closed channel's number is given to the next one opened.</summary>
    public int Number { get; }

    /// <summary>A number no other channel of this server run has: what "the channel it was on" is told by, since numbers are given again.</summary>
    public long Serial { get; }

    /// <summary>Characters inside or on their way in. Under the world's lock.</summary>
    internal HashSet<EntityId> Inside { get; } = new();
}

/// <summary><c>channel_switch</c> (T-1025): the player asks to stand on channel <paramref name="Channel"/> of the map it is on. A dead player is answered too (<c>dead</c>).</summary>
public sealed record SwitchChannel(EntityId Entity, int Channel) : IDeadEntityIntent;

/// <summary><c>channel_list</c> (T-1025): the player asks for the channels of the map it is on.</summary>
public sealed record LookChannels(EntityId Entity) : IDeadEntityIntent;

/// <summary>The channels of a player's map as it is sent them (T-1025): after a <see cref="LookChannels"/> and with a refused switch.</summary>
public sealed record ChannelsShown(EntityId Player, ChannelsMessage Message) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ChannelsShown;
}

/// <summary>A channel intent was refused (T-1025): <paramref name="Intent"/> is the message type, <paramref name="Reason"/> a "Channel reasons" term. Nothing changed.</summary>
public sealed record ChannelRefused(EntityId Player, string Intent, string Reason) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ChannelRefused;
}

/// <summary>A player left channel <paramref name="From"/> of <paramref name="MapId"/> for channel <paramref name="To"/> (T-1025); raised on the channel it left.</summary>
public sealed record ChannelSwitched(EntityId Player, string MapId, int From, int To) : IGameEvent
{
    /// <inheritdoc />
    public string Name => EventNames.ChannelSwitched;
}

/// <summary>What an instance answers about its channels outside a tick system (T-1025): the gateway's <c>channels</c> message with every fresh view. Tick thread only.</summary>
public sealed class InstanceChannels
{
    internal Func<EntityId, ChannelsMessage?>? Source { get; set; }

    /// <summary>The player's <c>channels</c> message as it stands, or null when the map has no channels or the player is not here.</summary>
    public ChannelsMessage? MessageFor(EntityId player) => Source?.Invoke(player);
}

/// <summary>
/// Channels on the tick (T-1025, ARCHITECTURE §5.3.3). Owns <see cref="SwitchChannel"/> and <see cref="LookChannels"/>; on a map without channels it answers
/// both with <c>not_channeled</c> and costs one comparison a tick.
/// </summary>
/// <remarks>
/// <para><b>The list</b> (<see cref="LookChannels"/>, and every fresh view through <see cref="InstanceChannels"/>): the open channels by number with how many
/// characters each holds, how many of the asker's party and whether its duo partner are on each, the asker's own channel and the seconds until its next switch.</para>
/// <para><b>The switch.</b> What is the player's own is decided here, in this order: <c>dead</c>, <c>in_combat</c>, <c>trading</c> (a trade is open),
/// <c>stall_open</c>, <c>on_cooldown</c>. What is the channel's is decided by the world in phase 3 of the same tick, under its lock, so two players asking for
/// the last place never both get it: <c>unknown_channel</c>, <c>same_channel</c>, <c>channel_full</c>. A switch that goes through is a map change to the same
/// cell of the other instance (statuses end, a walk stops, the view is a fresh snapshot) and starts the cooldown; a refused one changes nothing and is
/// followed by the list as it stands.</para>
/// <para><b>Closing.</b> A channel other than the first that has held no player for <see cref="ChannelContent.EmptyCloseTicks"/> asks the world to let it
/// go; the world refuses while somebody is on the way in. A character standing as a stall without its owner is a player of the instance, so its channel stays.</para>
/// </remarks>
public sealed class ChannelSystem : ITickSystem
{
    private static readonly IReadOnlyCollection<Type> Owned = [typeof(SwitchChannel), typeof(LookChannels), typeof(Admin.StaffChannelMove)];   // T-1050: staff's move
    private readonly ChannelContent _content;
    private readonly PartyRoster _parties;
    private readonly DuoRoster _duos;
    private readonly IClock _clock;
    private MapInstance? _instance;
    private long _emptySince = -1;

    /// <summary>Creates the system for one instance.</summary>
    public ChannelSystem(ChannelContent content, PartyRoster parties, DuoRoster duos, IClock clock)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _parties = parties ?? throw new ArgumentNullException(nameof(parties));
        _duos = duos ?? throw new ArgumentNullException(nameof(duos));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <inheritdoc />
    public string Name => "channels";

    /// <inheritdoc />
    public IReadOnlyCollection<Type> IntentTypes => Owned;

    /// <inheritdoc />
    public void Tick(TickContext context)
    {
        if (!ReferenceEquals(_instance, context.Instance))
        {
            _instance = context.Instance;
            _instance.ChannelView.Source = MessageFor;
        }
        var instance = _instance;
        var intents = context.Intents;
        if (instance.Channel is not { } channel)
        {
            for (var i = 0; i < intents.Count; i++)
            {
                if (intents[i] is Admin.StaffChannelMove staff)
                {
                    if (staff.TryStart()) staff.Complete(Admin.AdminStepResult.Refused(AdminErrors.NotChanneled));
                    continue;
                }
                context.Publish(new ChannelRefused(intents[i].Entity, intents[i] is SwitchChannel ? MessageTypes.ChannelSwitch : MessageTypes.ChannelList, ChannelReasons.NotChanneled));
            }
            return;
        }

        for (var i = 0; i < intents.Count; i++)
        {
            if (!instance.TryGetEntity(intents[i].Entity, out var player) || player.Kind != EntityKind.Player)
            {
                if (intents[i] is Admin.StaffChannelMove gone && gone.TryStart()) gone.Complete(Admin.AdminStepResult.Refused(AdminErrors.UnknownTarget));
                continue;
            }
            if (intents[i] is Admin.StaffChannelMove move) StaffMove(context, player, move);
            else if (intents[i] is SwitchChannel ask) Switch(context, player, ask.Channel);
            else if (MessageFor(player.Id) is { } list) context.Publish(new ChannelsShown(player.Id, list));
        }

        if (channel.Number == ChannelRules.First) return;
        if (instance.Players.Count > 0)
        {
            _emptySince = -1;
            return;
        }
        if (_emptySince < 0) _emptySince = context.TickNumber;
        if (context.TickNumber - _emptySince >= _content.EmptyCloseTicks) instance.World.CloseChannel(instance);
    }

    /// <summary>What of a switch is the player's own, in the order the player is told: a "Channel reasons" term, or null when it may go to the world.</summary>
    private string? OwnRefusal(TickContext context, Entity player) =>
        player.Dead ? ChannelReasons.Dead
        : player.InCombatUntilMs > context.SimTimeMs ? ChannelReasons.InCombat
        : _instance!.Trades.Open(player.Id) ? ChannelReasons.Trading
        : player.IsVending ? ChannelReasons.StallOpen
        : _clock.NowMilliseconds < player.ChannelReadyAtMs ? ChannelReasons.OnCooldown
        : null;

    /// <summary>
    /// T-1050: staff's move goes by the player's own rules; what the player's side refuses answers here, the rest is the world's in phase 3 (<see cref="TickContext.SwitchChannel(EntityId, int, long, Admin.StaffChannelMove)"/>).
    /// The player is told of a move that goes through (as of its own), not of a refusal: it did not ask.
    /// </summary>
    private void StaffMove(TickContext context, Entity player, Admin.StaffChannelMove move)
    {
        if (!move.TryStart()) return;   // the caller gave up: nothing changes
        if (OwnRefusal(context, player) is { } reason)
        {
            move.Complete(Admin.AdminStepResult.Refused(AdminErrorOf(reason)));
            return;
        }
        context.SwitchChannel(player.Id, move.Channel, _clock.NowMilliseconds + _content.SwitchCooldownMs, move);
    }

    /// <summary>The "Admin errors" term of a "Channel reasons" term (T-1050: the same words).</summary>
    internal static string AdminErrorOf(string reason) => reason switch
    {
        ChannelReasons.Dead => AdminErrors.Dead,
        ChannelReasons.InCombat => AdminErrors.InCombat,
        ChannelReasons.Trading => AdminErrors.Trading,
        ChannelReasons.StallOpen => AdminErrors.StallOpen,
        ChannelReasons.OnCooldown => AdminErrors.OnCooldown,
        ChannelReasons.NotChanneled => AdminErrors.NotChanneled,
        ChannelReasons.SameChannel => AdminErrors.SameChannel,
        ChannelReasons.ChannelFull => AdminErrors.ChannelFull,
        _ => AdminErrors.UnknownChannel,
    };

    private void Switch(TickContext context, Entity player, int number)
    {
        var reason = OwnRefusal(context, player);
        if (reason is null)
        {
            context.SwitchChannel(player.Id, number, _clock.NowMilliseconds + _content.SwitchCooldownMs);
            return;
        }
        context.Publish(new ChannelRefused(player.Id, MessageTypes.ChannelSwitch, reason));
        if (MessageFor(player.Id) is { } list) context.Publish(new ChannelsShown(player.Id, list));
    }

    private ChannelsMessage? MessageFor(EntityId player)
    {
        if (_instance is not { Channel: { } channel } instance || !instance.TryGetEntity(player, out var entity) || entity.Kind != EntityKind.Player) return null;
        var world = instance.World;
        var loads = world.ChannelsOf(instance.MapId);
        var members = _parties.Of(player)?.Members;
        var partner = _duos.Of(player)?.Partner;
        var partnerOn = partner is { } other ? world.ChannelOn(other, instance.MapId) : 0;
        var records = new ChannelRecord[loads.Count];
        for (var i = 0; i < records.Length; i++)
        {
            var party = 0;
            if (members is not null)
                for (var m = 0; m < members.Count; m++)
                    if (members[m] != player && world.ChannelOn(members[m], instance.MapId) == loads[i].Number) party++;
            records[i] = new ChannelRecord(loads[i].Number, loads[i].Players, party, partnerOn == loads[i].Number);
        }
        var wait = entity.ChannelReadyAtMs - _clock.NowMilliseconds;
        return new ChannelsMessage(instance.MapId, channel.Number, channel.Spec.Players, wait > 0 ? (int)((wait + 999) / 1000) : 0, records);
    }
}
