using Game.Content.Validation;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;

namespace Game.Content.Themes;

/// <summary>One finding of <see cref="AssetPlanCheck"/>: a <see cref="ValidationCodes"/> <c>plan.*</c> code, the key and what to do.</summary>
public sealed record AssetPlanFinding(string Code, string Key, string Message);

/// <summary>
/// Compares a theme's asset plan with the content and the theme chain (T-1085, docs/THEMES.md §8). Every finding is an error: a key the content uses without a row,
/// a malformed row, a row nothing uses, a shared key whose users are not accounted for, a status the theme contradicts, and a missing clip not recorded as a gap.
/// </summary>
public static class AssetPlanCheck
{
    /// <summary>
    /// The findings for <paramref name="theme"/>'s plan as validation errors (<c>validate --theme &lt;theme&gt;</c>), on the file <c>themes/&lt;theme&gt;/asset-plan.yaml</c>.
    /// None when the theme has no plan (the template's <c>default</c> has none).
    /// </summary>
    public static IReadOnlyList<ValidationIssue> Validate(Registry.ContentDatabase db, string themesDir, string theme)
    {
        var path = AssetPlan.PathFor(themesDir, theme);
        if (!File.Exists(path)) return Array.Empty<ValidationIssue>();
        var display = DisplayPath(theme);
        AssetPlanDef plan;
        try
        {
            plan = AssetPlan.Load(path);
        }
        catch (InvalidDataException e)
        {
            return new[] { new ValidationIssue(ValidationSeverity.Error, display, 0, 0, "", ValidationCodes.AssetPlanRow, $"the asset plan cannot be read: {e.Message}") };
        }
        var chain = ThemeChain.Load(themesDir, theme);
        return Check(plan, AssetPlan.Uses(db, chain), chain, AssetPlan.SoundLines(themesDir, theme), display)
            .Select(f => new ValidationIssue(ValidationSeverity.Error, display, 0, 0, f.Key, f.Code, f.Message)).ToList();
    }

    /// <summary>The plan's path as messages show it: <c>themes/&lt;theme&gt;/asset-plan.yaml</c>.</summary>
    public static string DisplayPath(string theme) => $"themes/{theme}/{AssetPlan.FileName}";

    /// <summary>The plan's findings. <paramref name="planFile"/> names the plan in messages; <paramref name="soundLines"/> is the sound sheet (its keys may have rows no content uses).</summary>
    public static IReadOnlyList<AssetPlanFinding> Check(AssetPlanDef plan, IReadOnlyList<AssetUse> uses, ThemeChain chain, IReadOnlyDictionary<string, string> soundLines, string planFile)
    {
        var findings = new List<AssetPlanFinding>();
        void Add(string code, string key, string message) => findings.Add(new AssetPlanFinding(code, key, message));

        var rows = new Dictionary<string, AssetPlanRowDef>(StringComparer.Ordinal);
        foreach (var row in plan.Assets)
        {
            if (string.IsNullOrEmpty(row.Key)) { Add(ValidationCodes.AssetPlanRow, "", $"{planFile}: a row has no key"); continue; }
            if (!rows.TryAdd(row.Key, row)) Add(ValidationCodes.AssetPlanRow, row.Key, $"{planFile}: {row.Key} has two rows; keep one");
            CheckRow(row, planFile, Add);
        }

        var byKey = uses.GroupBy(u => u.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        foreach (var (key, keyUses) in byKey.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var first = keyUses[0];
            if (!rows.TryGetValue(key, out var row))
            {
                Add(ValidationCodes.AssetPlanMissing, key,
                    $"{key} ({first.Kind}) is used by {first.Owner} at '{first.Path}' in content/{first.File}{(keyUses.Count > 1 ? $" and {keyUses.Count - 1} more" : "")}, " +
                    $"but has no row in {planFile}: add one with its route and status (needs_design until a card or a sound line is approved; docs/THEMES.md §8)");
                continue;
            }
            if (first.Kind == AssetPlanKinds.Animation) CheckClip(key, row, keyUses, chain, planFile, Add);
            else CheckSharing(key, row, keyUses, planFile, Add);
        }

        foreach (var row in rows.Values.Where(r => !byKey.ContainsKey(r.Key) && !soundLines.ContainsKey(r.Key) && r.PlannedFor is null).OrderBy(r => r.Key, StringComparer.Ordinal))
            Add(ValidationCodes.AssetPlanUnused, row.Key, $"{planFile}: {row.Key} is used by no content and is not in the sound sheet; delete the row, or say with planned_for which task will use it (or the content that used it was renamed: rename the row)");
        foreach (var row in rows.Values.Where(r => r.PlannedFor is not null && byKey.ContainsKey(r.Key)).OrderBy(r => r.Key, StringComparer.Ordinal))
            Add(ValidationCodes.AssetPlanRow, row.Key, $"{planFile}: {row.Key} is used by {byKey[row.Key][0].Owner} now; take planned_for ({row.PlannedFor}) out of its row");

        foreach (var row in rows.Values.Where(r => r.Kind != AssetPlanKinds.Animation).OrderBy(r => r.Key, StringComparer.Ordinal))
            CheckStatus(row, chain, planFile, Add);

        return findings;
    }

    private static void CheckRow(AssetPlanRowDef row, string planFile, Action<string, string, string> add)
    {
        void Bad(string message) => add(ValidationCodes.AssetPlanRow, row.Key, $"{planFile}: {row.Key}: {message}");
        if (!AssetPlanKinds.All.Contains(row.Kind)) Bad($"kind '{row.Kind}' is not one of {string.Join(", ", AssetPlanKinds.All)}");
        else if (AssetPlan.KindOf(row.Key) != row.Kind) Bad($"kind '{row.Kind}' does not match the key; a {row.Kind} key starts with '{AssetPlan.PrefixOfKind[row.Kind]}'");
        if (!AssetRoutes.All.Contains(row.Route)) Bad($"route '{row.Route}' is not one of {string.Join(", ", AssetRoutes.All)}");
        if (!AssetPlanStatuses.All.Contains(row.Status)) Bad($"status '{row.Status}' is not one of {string.Join(", ", AssetPlanStatuses.All)}");
        else if (row.Status != AssetPlanStatuses.NeedsDesign && string.IsNullOrWhiteSpace(row.Source))
            Bad($"status '{row.Status}' needs a source: the approved design card, or the sound's one-line description");
        if (row.Generic && (row.SharedWith.Count > 0 || row.BorrowedBy.Count > 0)) Bad("a generic key lists no shared_with or borrowed_by: any content may use it");
        foreach (var id in row.SharedWith.Intersect(row.BorrowedBy, StringComparer.Ordinal)) Bad($"{id} is in both shared_with and borrowed_by");
        if (row.PlannedFor is not null && string.IsNullOrWhiteSpace(row.PlannedFor)) Bad("planned_for is empty: name the task or reason that will use the key, or leave the field out");
        if (row.PlannedFor is not null && (row.Generic || row.SharedWith.Count > 0 || row.BorrowedBy.Count > 0))
            Bad("a planned row (planned_for) is used by nothing yet: no generic, shared_with or borrowed_by");
    }

    private static void CheckSharing(string key, AssetPlanRowDef row, List<AssetUse> keyUses, string planFile, Action<string, string, string> add)
    {
        var owners = keyUses.Select(u => u.Owner).Distinct(StringComparer.Ordinal).ToList();
        var listed = row.SharedWith.Concat(row.BorrowedBy).ToHashSet(StringComparer.Ordinal);
        foreach (var stale in listed.Where(id => !owners.Contains(id)).OrderBy(id => id, StringComparer.Ordinal))
            add(ValidationCodes.AssetPlanShared, key, $"{planFile}: {key} lists {stale}, which does not use it; take it out of shared_with / borrowed_by");
        if (row.Generic || owners.Count < 2) return;
        foreach (var use in keyUses.Where(u => !listed.Contains(u.Owner)).GroupBy(u => u.Owner, StringComparer.Ordinal).Select(g => g.First()))
            add(ValidationCodes.AssetPlanShared, key,
                $"{key} is used by {owners.Count} definitions; {use.Owner} (content/{use.File}, '{use.Path}') is not in its row's shared_with or borrowed_by in {planFile}: " +
                "add it to shared_with if the reuse is on purpose, to borrowed_by if it needs an asset of its own (or give it a new key with a row)");
    }

    private static void CheckClip(string key, AssetPlanRowDef row, List<AssetUse> keyUses, ThemeChain chain, string planFile, Action<string, string, string> add)
    {
        var dot = key.LastIndexOf('.');
        var library = key[..dot];
        var clip = key[(dot + 1)..];
        var has = chain.ClipsOf(library).Contains(clip);
        if (!has && row.Status == AssetPlanStatuses.InGame)
            add(ValidationCodes.AssetPlanClip, key,
                $"{library} has no '{clip}' clip, which {string.Join(", ", keyUses.Select(u => u.Owner).Distinct(StringComparer.Ordinal).Take(5))} ask for; " +
                $"its row in {planFile} says in_game: record the gap (needs_design or designed, with the route that will make the clip) or add the clip to the library");
        if (has && row.Status != AssetPlanStatuses.InGame && row.Route == AssetRoutes.Code)
            add(ValidationCodes.AssetPlanClip, key, $"{library} has the '{clip}' clip now; set the row in {planFile} to in_game");
    }

    private static void CheckStatus(AssetPlanRowDef row, ThemeChain chain, string planFile, Action<string, string, string> add)
    {
        var inGameTheme = chain.InGameTheme(row.Key);
        if (row.Status == AssetPlanStatuses.InGame && !inGameTheme && row.Route != AssetRoutes.PlaceholderOk)
            add(ValidationCodes.AssetPlanStatus, row.Key,
                $"{planFile}: {row.Key} says in_game, but the theme '{chain.Theme}' has no entry for it (the client plays {chain.Now(row.Key)}); set the status it has reached");
        if (inGameTheme && (row.Status == AssetPlanStatuses.NeedsDesign || row.Status == AssetPlanStatuses.Designed))
            add(ValidationCodes.AssetPlanStatus, row.Key, $"{planFile}: {row.Key} says {row.Status}, but the theme '{chain.Theme}' ships it ({chain.Now(row.Key)}); set it to in_game");
    }
}
