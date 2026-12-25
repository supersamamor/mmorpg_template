using Game.Shared.Definitions;
using Game.Shared.Vocabulary;

namespace Game.MeshGen;

/// <summary>
/// The tie between the tool's list and the theme's asset plan (T-1085, docs/THEMES.md §8): the plan says which keys Meshy makes (route <c>meshy</c>) and how far
/// each is; the list holds the card details of the ones being generated. <c>plan</c> prints the plan's keys still waiting for a list entry, <c>check</c> fails
/// when the two disagree.
/// </summary>
internal static class PlanLink
{
    /// <summary>Where the list or the theme's records disagree with the plan, one line each.</summary>
    public static IReadOnlyList<string> Problems(AssetPlanDef plan, AssetList list, IEnumerable<string> recordedKeys, string planFile)
    {
        var rows = plan.Assets.GroupBy(r => r.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (var asset in list.Assets)
        {
            if (!rows.TryGetValue(asset.Key, out var row)) problems.Add($"{asset.Key} is in the list but has no row in {planFile}");
            else if (row.Route != AssetRoutes.Meshy) problems.Add($"{asset.Key} is in the list, but its row in {planFile} has route {row.Route}: set it to meshy");
            else if (row.Status == AssetPlanStatuses.NeedsDesign) problems.Add($"{asset.Key} is in the list, but its row in {planFile} says needs_design: a generation starts from an approved card (designed)");
        }
        foreach (var key in recordedKeys)
            if (rows.TryGetValue(key, out var row) && row.Status != AssetPlanStatuses.Generated && row.Status != AssetPlanStatuses.InGame)
                problems.Add($"{key} is generated into the theme, but its row in {planFile} says {row.Status}: set it to in_game");
        return problems;
    }

    /// <summary>The plan's Meshy keys with an approved card that the list has no entry for yet: the next work.</summary>
    public static IReadOnlyList<AssetPlanRowDef> Waiting(AssetPlanDef plan, AssetList list) =>
        plan.Assets.Where(r => r.Route == AssetRoutes.Meshy && r.Status == AssetPlanStatuses.Designed && list.Assets.All(a => a.Key != r.Key))
            .OrderBy(r => r.Key, StringComparer.Ordinal).ToList();
}
