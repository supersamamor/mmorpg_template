using System;
using System.Collections.Generic;
using Game.Shared.Protocol;

namespace Game.Client.Core.Tracks;

/// <summary>
/// The character's daily tracks as the server last said (T-1016, <c>track</c>): points, entries done, milestones claimed, vouchers. A plain holder: the server
/// decides every point and every claim, this only keeps what arrived. <see cref="Version"/> moves on every message, so the checklist redraws only then.
/// </summary>
public sealed class TrackBook
{
    private readonly List<TrackRecord> _tracks = new List<TrackRecord>();
    private long _serverNowMs;
    private double _receivedAt;

    /// <summary>The tracks, in the server's order.</summary>
    public IReadOnlyList<TrackRecord> Tracks => _tracks;

    /// <summary>Counts changes.</summary>
    public int Version { get; private set; }

    /// <summary>Takes a <c>track</c> message whole. <paramref name="wallNow"/>: seconds on the device's clock that keeps running while the app is suspended.</summary>
    public void Apply(TrackMessage message, double wallNow = 0)
    {
        if (message == null) throw new ArgumentNullException(nameof(message));
        _tracks.Clear();
        _tracks.AddRange(message.Tracks);
        _serverNowMs = message.Now;
        _receivedAt = wallNow;
        Version++;
    }

    /// <summary>The track with this id, or null.</summary>
    public TrackRecord? Find(string trackId)
    {
        for (var i = 0; i < _tracks.Count; i++)
            if (_tracks[i].Id == trackId) return _tracks[i];
        return null;
    }

    /// <summary>
    /// Seconds until the track's day ends at <paramref name="wallNow"/>: the server's reset time less its own time in the newest message, less what has passed here
    /// since. Null when the server sent no time. The device's date plays no part (as for a live event's end).
    /// </summary>
    public double? SecondsLeft(TrackRecord record, double wallNow)
    {
        if (record == null) throw new ArgumentNullException(nameof(record));
        if (record.ResetsAt is not { } resets || _serverNowMs <= 0) return null;
        return (resets - _serverNowMs) / 1000.0 - Math.Max(0, wallNow - _receivedAt);
    }

    /// <summary>A new login.</summary>
    public void Reset()
    {
        _tracks.Clear();
        _serverNowMs = 0;
        Version++;
    }
}
