using System.Collections.Generic;

namespace Game.Shared.Protocol
{
    // ---- records (T-1025): display data only ----------------------------------------------------------------------------------------------------

    /// <summary>One open channel of the map in a <see cref="ChannelsMessage"/> (T-1025).</summary>
    /// <param name="Number">The channel's number, from 1.</param>
    /// <param name="Players">How many characters it holds.</param>
    /// <param name="Party">How many other members of the reader's party are on it.</param>
    /// <param name="Duo">True when the reader's duo partner is on it.</param>
    public sealed record ChannelRecord(int Number, int Players, int Party = 0, bool Duo = false);

    // ---- client to server ---------------------------------------------------------------------------------------------------------------

    /// <summary><c>channel_list</c> (T-1025): <c>{"type":"channel_list"}</c>. Asks for the channels of the map the character stands on; answered with a
    /// <see cref="ChannelsMessage"/>, or refused with a "Channel reasons" term (<c>rejected</c>).</summary>
    public sealed record ChannelListMessage : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.ChannelList;
    }

    /// <summary><c>channel_switch</c> (T-1025): <c>{"type":"channel_switch","channel":2}</c>. Move to channel <paramref name="Channel"/> of the map the character
    /// stands on, to the same cell. The server decides; refused with a "Channel reasons" term (<c>rejected</c>).</summary>
    public sealed record ChannelSwitchMessage(int Channel) : ClientMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.ChannelSwitch;
    }

    // ---- server to client, own only ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>channels</c> (T-1025): the channels of the map this character stands on, with every fresh view of a channeled map, after a <c>channel_list</c> and with a
    /// refused switch. A map without channels sends none.
    /// </summary>
    /// <param name="MapId">The map (<c>map.*</c>).</param>
    /// <param name="Current">The number of the channel the character is on.</param>
    /// <param name="Capacity">How many characters a channel holds before it counts as full.</param>
    /// <param name="CooldownSeconds">Seconds until the next switch is taken; 0 when one is taken now.</param>
    /// <param name="Channels">The open channels, by number.</param>
    public sealed record ChannelsMessage(string MapId, int Current, int Capacity, int CooldownSeconds, IReadOnlyList<ChannelRecord> Channels) : ServerMessage
    {
        /// <inheritdoc />
        public override string Type => MessageTypes.Channels;
    }
}
