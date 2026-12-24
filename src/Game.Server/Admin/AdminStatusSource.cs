using System.Globalization;
using Game.Server.Hosting;
using Game.Server.Net;
using Game.Server.World;
using Game.Server.World.Saving;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Server.Admin;

/// <summary>
/// The server's state for <c>GET /admin/v1/status</c> (ARCHITECTURE §12.4 "Server"): players online and sessions (the gateway), every instance's tick figures and counters
/// (<see cref="MapInstance.GetStats"/>, T-213), each open channel's load and tick times (T-1050), saving (T-702), errors logged (<see cref="CountingLog"/>), and the loaded content's hash (<c>ClientBundleExporter.Hash</c>, rows 50 and 74).
/// Every part is safe to read from the request's thread.
/// </summary>
public sealed class AdminStatusSource(GameWorld world, Gateway gateway, CharacterSaves? saves, CountingLog log, string contentHash, DateTime startedAt)
{
    /// <summary>The state now.</summary>
    public AdminStatusAnswer Read()
    {
        var all = world.Instances;
        var instances = new List<AdminInstanceStatus>(all.Count);
        var channels = new List<AdminChannelStatus>();
        Dictionary<string, Dictionary<int, int>>? loads = null;
        foreach (var i in all)
        {
            var stats = i.GetStats();
            var c = stats.Counters;
            var channel = i.Channel;
            instances.Add(new AdminInstanceStatus(stats.MapId, stats.TickNumber, stats.Timings.P50Micros, stats.Timings.P99Micros, stats.Timings.MaxMicros,
                stats.Timings.LifetimeMaxMicros, c.SystemErrors, c.HandlerErrors, c.IntentsDroppedUnknownEntity + c.IntentsDroppedDeadEntity + c.IntentsDroppedUnrouted, channel?.Number));
            if (channel is null) continue;
            // T-1050: each open channel's load (the world's count, under its lock: the one arrivals are placed by) against the map's limit.
            loads ??= new(StringComparer.Ordinal);
            if (!loads.TryGetValue(i.MapId, out var ofMap)) loads[i.MapId] = ofMap = world.ChannelsOf(i.MapId).ToDictionary(l => l.Number, l => l.Players);
            channels.Add(new AdminChannelStatus(i.MapId, channel.Number, ofMap.GetValueOrDefault(channel.Number), channel.Spec.Players, channel.Spec.Max,
                stats.Timings.P50Micros, stats.Timings.P99Micros));
        }
        channels.Sort((a, b) => string.CompareOrdinal(a.MapId, b.MapId) is var byMap and not 0 ? byMap : a.Channel.CompareTo(b.Channel));
        var saved = saves?.Stats is { } s ? new AdminSaveStatus(s.Saves, s.Groups, s.Failures, s.Lost, s.Held, s.Waiting, s.AtRisk) : null;
        var serverErrors = gateway.Stats.Byes.TryGetValue(ByeReasons.ServerError, out var n) ? n : 0;
        return new AdminStatusAnswer(contentHash, startedAt.ToString("O", CultureInfo.InvariantCulture), gateway.CharacterCount, gateway.SessionCount, instances, saved,
            new AdminErrorCounts(log.Errors, log.Warnings, serverErrors), Channels: channels);
    }
}
