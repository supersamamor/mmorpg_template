using Game.Server.Chat;
using Game.Server.Net;
using Game.Server.World;
using Game.Server.World.Channels;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Server.Channels;

/// <summary>How often an account may send channel messages (T-1025). Fixed server settings, like the dungeon queue's: not content, and not a rule a player plans by.</summary>
public sealed record ChannelGateOptions
{
    /// <summary><c>channel_list</c> messages an account may send a minute, after the burst: the open list asks every few seconds.</summary>
    public double ListsPerMinute { get; init; } = 30;

    /// <summary>How many <c>channel_list</c> messages may come at once.</summary>
    public int ListBurst { get; init; } = 6;

    /// <summary><c>channel_switch</c> messages an account may send a minute, after the burst. The switch's own cooldown is the rule; this stops a client that hammers it.</summary>
    public double SwitchesPerMinute { get; init; } = 12;

    /// <summary>How many <c>channel_switch</c> messages may come at once.</summary>
    public int SwitchBurst { get; init; } = 4;
}

/// <summary>
/// The gate in front of the channel intents (T-1025), off the tick: a rate limit per account (per character for a development login). What passes is queued for
/// the tick of the instance the character stands on, which decides everything else; what does not is answered <c>rejected</c> with <c>rate_limited</c>.
/// </summary>
public sealed class ChannelGate(ChannelGateOptions options, Action<IIntent> enqueue, TimeProvider time)
{
    private readonly ChatLimits _lists = new(new ChatOptions { LinesPerMinute = options.ListsPerMinute, Burst = options.ListBurst }, time);
    private readonly ChatLimits _switches = new(new ChatOptions { LinesPerMinute = options.SwitchesPerMinute, Burst = options.SwitchBurst }, time);

    /// <summary><c>channel_list</c>.</summary>
    public void List(ChatPeer asker)
    {
        if (_lists.TryTake(Key(asker), out _)) enqueue(new LookChannels(asker.Character));
        else Refuse(asker, MessageTypes.ChannelList);
    }

    /// <summary><c>channel_switch</c>.</summary>
    public void Switch(ChatPeer asker, ChannelSwitchMessage message)
    {
        if (_switches.TryTake(Key(asker), out _)) enqueue(new SwitchChannel(asker.Character, message.Channel));
        else Refuse(asker, MessageTypes.ChannelSwitch);
    }

    private static string Key(ChatPeer peer) => peer.AccountId is { } account ? ChatLimits.Of(account) : ChatLimits.Of(peer.Character);

    private static void Refuse(ChatPeer to, string intent)
    {
        var message = new RejectedMessage(intent, ChannelReasons.RateLimited, null);
        to.Sink.Post(message, ProtocolJson.ToBytes(message));
    }
}
