using Game.Shared.Definitions;
using Game.Shared.Vocabulary;

namespace Game.Server.Worlds;

/// <summary>A world's status term (VOCABULARY.md "World statuses") from its row and content's thresholds (<c>balance.yaml</c> <c>worlds</c>). Pure.</summary>
public static class WorldStatus
{
    /// <summary>
    /// <c>offline</c> when stopped or silent for <see cref="WorldsBalanceDef.OfflineAfterMs"/> or longer; else <c>closed</c> when closed to logins; else <c>full</c> at or above the player limit; else
    /// <c>busy</c> at or above <see cref="WorldsBalanceDef.BusyPercent"/> of it; else <c>normal</c>.
    /// </summary>
    public static string Of(WorldListing world, WorldsBalanceDef content)
    {
        if (world.Stopped || world.SilentMs >= content.OfflineAfterMs) return WorldStatuses.Offline;
        var beat = world.Beat;
        if (!beat.OpenForLogins) return WorldStatuses.Closed;
        if (beat.Players >= beat.PlayerLimit) return WorldStatuses.Full;
        return beat.Players * 100L >= (long)beat.PlayerLimit * content.BusyPercent ? WorldStatuses.Busy : WorldStatuses.Normal;
    }
}
