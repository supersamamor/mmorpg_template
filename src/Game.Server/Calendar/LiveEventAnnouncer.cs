using Game.Server.World;
using Game.Server.World.LiveEvents;
using Game.Shared.Protocol;

namespace Game.Server.Calendar;

/// <summary>
/// Says a live event's start and end to everyone playing (T-1015, ARCHITECTURE §6.13), over the existing <c>announcement</c> (kind <c>event</c>). One per world
/// process. Every instance raises its own <see cref="LiveEventStarted"/> and <see cref="LiveEventEnded"/>, at most a tick apart: this listens to all of them and
/// announces each change of an event once, from whichever instance sees it first. An event with no text for an edge says nothing. Called on tick threads; it
/// only queues messages.
/// </summary>
public sealed class LiveEventAnnouncer
{
    private readonly Func<AnnouncementMessage, int> _announce;
    private readonly Dictionary<string, bool> _on = new(StringComparer.Ordinal);   // the last edge said of each event; under its own lock

    /// <summary>Subscribes to every instance of <paramref name="world"/>; <paramref name="announce"/> sends to everyone playing (the gateway's <c>Announce</c>).</summary>
    public LiveEventAnnouncer(GameWorld world, Func<AnnouncementMessage, int> announce)
    {
        ArgumentNullException.ThrowIfNull(world);
        _announce = announce ?? throw new ArgumentNullException(nameof(announce));
        foreach (var instance in world.Instances)
        {
            instance.Events.Subscribe<LiveEventStarted>(e => Edge(e.EventId, true, e.Announcement));
            instance.Events.Subscribe<LiveEventEnded>(e => Edge(e.EventId, false, e.Announcement));
        }
    }

    private void Edge(string eventId, bool on, string? text)
    {
        lock (_on)
        {
            if (_on.TryGetValue(eventId, out var last) && last == on) return;   // another instance said it already
            _on[eventId] = on;
        }
        if (!string.IsNullOrEmpty(text)) _announce(new AnnouncementMessage(AnnouncementKinds.Event, text, null));
    }
}
