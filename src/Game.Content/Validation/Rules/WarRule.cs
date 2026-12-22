using Game.Shared.Vocabulary;
using Game.Shared.War;

namespace Game.Content.Validation.Rules;

/// <summary>
/// Guild wars (T-1026, ADR-007): every war is what <see cref="WarRules"/> says a definition must hold, is fought on a map made for it (<c>instance: war</c>,
/// <c>hostility: teams</c>) that holds both teams and lives as long as a match, and has teams that fit what a client is sent: twice <c>team_size</c> is at
/// most <c>aoi.max_visible</c>, the phone's crowd budget (ARCHITECTURE §9). An id that names nothing is the reference rule's; the map's zones are the map rule's.
/// </summary>
public sealed class WarRule : IValidationRule
{
    /// <inheritdoc />
    public string Name => "wars";

    /// <inheritdoc />
    public void Validate(ValidationContext context)
    {
        var db = context.Database;
        foreach (var war in db.Wars.All)
        {
            void Error(string path, string message) => context.Error(war.Id, path, ValidationCodes.WarInvalid, $"{war.Id}: {message}");
            foreach (var problem in WarRules.Problems(war)) Error(problem.Path, problem.Message);
            if (WarRules.CrowdProblem(war.TeamSize, db.Balance.Aoi.MaxVisible) is { } crowd) Error("team_size", crowd);
            if (!db.Maps.TryGet(war.MapId, out var map)) continue;
            if (map.Instance != MapInstanceModes.War)
                Error("map_id", $"{map.Id} has instance: {map.Instance}; a war is fought on a map with instance: {MapInstanceModes.War}");
            if (map.Hostility != MapHostility.Teams)
                Error("map_id", $"{map.Id} has hostility: {map.Hostility}; a war is fought on a map with hostility: {MapHostility.Teams}");
            if (war.TeamSize >= 1 && 2L * war.TeamSize > map.MaxPlayers)
                Error("team_size", $"two teams of {war.TeamSize} do not fit {map.Id}, whose max_players is {map.MaxPlayers}");
            if (map.LifetimeSeconds < war.MatchSeconds)
                Error("match_seconds", $"a match of {war.MatchSeconds} s outlives an instance of {map.Id}, whose lifetime_seconds is {map.LifetimeSeconds}");
        }
    }
}
