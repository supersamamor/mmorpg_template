using System;
using System.Collections.Generic;
using Game.Shared.Protocol;

namespace Game.Client.Core.Channels;

/// <summary>
/// The channels of the map the character stands on, as the client holds them (T-1025): what the server last said (<c>channels</c>), in memory only. The client
/// decides nothing: which channel an arrival goes to, whether a switch is taken and how full a channel is are the server's. A map without channels sends no
/// list, so the book is emptied when a view of another map arrives; the list of a channeled map follows its view at once. Pure; the HUD redraws when
/// <see cref="Version"/> moves.
/// </summary>
public sealed class ChannelBook
{
    private static readonly IReadOnlyList<ChannelRecord> None = Array.Empty<ChannelRecord>();
    private double _readyAt;

    /// <summary>Moves on every change.</summary>
    public int Version { get; private set; }

    /// <summary>The channeled map the list is of (<c>map.*</c>), or null: the map the character stands on has no channels (or nothing has been said yet).</summary>
    public string? MapId { get; private set; }

    /// <summary>True while the character stands on a map with channels.</summary>
    public bool Channeled => MapId != null;

    /// <summary>The number of the channel the character is on; 0 while <see cref="Channeled"/> is false.</summary>
    public int Current { get; private set; }

    /// <summary>How many characters a channel holds before it counts as full.</summary>
    public int Capacity { get; private set; }

    /// <summary>The open channels, by number.</summary>
    public IReadOnlyList<ChannelRecord> Channels { get; private set; } = None;

    /// <summary>Seconds until the server takes the next switch, by its count and the client's clock since; 0 when it takes one now.</summary>
    public double CooldownLeft(double wallNow) => Math.Max(0, _readyAt - wallNow);

    /// <summary>True when <paramref name="channel"/> holds as many as a channel holds: the server refuses a switch to it.</summary>
    public bool IsFull(ChannelRecord channel) => channel != null && channel.Players >= Capacity;

    /// <summary>The list as it stands (replaces what was there). Returns true when the character is on another channel of the same map than before: a switch went through.</summary>
    public bool Apply(ChannelsMessage channels, double wallNow)
    {
        if (channels == null) throw new ArgumentNullException(nameof(channels));
        var switched = MapId == channels.MapId && Current != 0 && Current != channels.Current;
        MapId = channels.MapId;
        Current = channels.Current;
        Capacity = channels.Capacity;
        Channels = channels.Channels;
        _readyAt = wallNow + channels.CooldownSeconds;
        Version++;
        return switched;
    }

    /// <summary>A view of <paramref name="mapId"/> arrived: a list of another map is forgotten (the new map's list, if it has channels, follows the view).</summary>
    public void OnView(string mapId)
    {
        if (MapId != null && MapId != mapId) Clear();
    }

    /// <summary>Forgets everything (a new login, back on the login screen, another map).</summary>
    public void Clear()
    {
        if (MapId == null && Channels.Count == 0) return;
        MapId = null;
        Current = 0;
        Capacity = 0;
        Channels = None;
        _readyAt = 0;
        Version++;
    }
}
