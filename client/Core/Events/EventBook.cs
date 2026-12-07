using System;
using System.Collections.Generic;
using Game.Shared.Protocol;

namespace Game.Client.Core.Events;

/// <summary>
/// The live events that are on, as the server last said (T-1015, <c>events</c>). Display only: the client computes no bonus from it, it shows the names and when
/// they end. <see cref="Version"/> moves on every change, so the HUD redraws only then.
/// </summary>
public sealed class EventBook
{
    private readonly List<ActiveEventRecord> _active = new List<ActiveEventRecord>();

    /// <summary>The most events the HUD marks; a server that sends more is shown the first ones (id order).</summary>
    public const int MaxShown = 3;

    /// <summary>The events that are on, in the server's order.</summary>
    public IReadOnlyList<ActiveEventRecord> Active => _active;

    /// <summary>True once the server has sent a list in this login.</summary>
    public bool Known { get; private set; }

    /// <summary>Counts changes.</summary>
    public int Version { get; private set; }

    /// <summary>
    /// Takes an <c>events</c> message. <paramref name="found"/> (cleared first) gets the events of the first list of a login: they were on before the player came, so
    /// nobody announced them to it. A later list adds none: the server announces a start and an end itself.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="found">Gets the events of the first list of a login.</param>
    /// <param name="wallNow">Seconds on the device's clock that keeps running while the app is suspended: only what passes on it after this moment is used.</param>
    public void Apply(EventsMessage message, List<ActiveEventRecord> found, double wallNow = 0)
    {
        if (message == null) throw new ArgumentNullException(nameof(message));
        _serverNowMs = message.Now;
        _receivedAt = wallNow;
        found.Clear();
        if (!Known) found.AddRange(message.Events);
        if (Known && Same(message.Events)) return;
        _active.Clear();
        _active.AddRange(message.Events);
        Known = true;
        Version++;
    }

    private long _serverNowMs;
    private double _receivedAt;

    /// <summary>
    /// Seconds an event has left at <paramref name="wallNow"/> (the clock <see cref="Apply"/> was given): its end less the server's time in the newest list, less what has
    /// passed here since that list came. Null when the server sent no end or no time. The device's date and time zone play no part, so a wrong clock shows no wrong time.
    /// </summary>
    public double? SecondsLeft(ActiveEventRecord record, double wallNow)
    {
        if (record == null) throw new ArgumentNullException(nameof(record));
        if (record.EndsAt is not { } ends || _serverNowMs <= 0) return null;
        return (ends - _serverNowMs) / 1000.0 - Math.Max(0, wallNow - _receivedAt);
    }

    /// <summary>A new login.</summary>
    public void Reset()
    {
        _active.Clear();
        Known = false;
        Version++;
    }

    private bool Same(IReadOnlyList<ActiveEventRecord> list)
    {
        if (list.Count != _active.Count) return false;
        for (var i = 0; i < list.Count; i++)
            if (!list[i].Equals(_active[i])) return false;
        return true;
    }
}
