using System.Text;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;

namespace Game.Content.Themes;

/// <summary>One line of the work list: a row, what the client plays for it now, the sound's description, and how many definitions use it.</summary>
public sealed record AssetPlanLine(AssetPlanRowDef Row, string Now, string Description, int Users);

/// <summary>
/// The asset plan as a work list (T-1085, <c>validate --theme office --assets</c>): counts by kind, route and status, then what each route still has to make,
/// the rows planned ahead of their content, the stand-ins (definitions that borrow another's key), and what is in the game.
/// </summary>
public sealed class AssetPlanReport
{
    private AssetPlanReport(IReadOnlyList<AssetPlanLine> lines, IReadOnlyList<(string Owner, string Key)> borrowed)
    {
        Lines = lines;
        Borrowed = borrowed;
    }

    /// <summary>Every row of the plan, in key order.</summary>
    public IReadOnlyList<AssetPlanLine> Lines { get; }

    /// <summary>Every definition that uses another's key as a stand-in (a row's <c>borrowed_by</c>), with the key.</summary>
    public IReadOnlyList<(string Owner, string Key)> Borrowed { get; }

    /// <summary>The rows not yet in the game on <paramref name="route"/>.</summary>
    public IReadOnlyList<AssetPlanLine> ToMake(string route) =>
        Lines.Where(l => l.Row.Route == route && l.Row.Status != AssetPlanStatuses.InGame).ToList();

    /// <summary>The rows planned ahead of their content (<c>planned_for</c>): no content uses their keys yet.</summary>
    public IReadOnlyList<AssetPlanLine> Planned => Lines.Where(l => l.Row.PlannedFor is not null).ToList();

    /// <summary>The number of rows for each value of <paramref name="by"/>, in vocabulary order, zero counts left out.</summary>
    public IReadOnlyList<(string Value, int Count)> Count(Func<AssetPlanRowDef, string> by, VocabularySet values) =>
        values.Select(v => (v, Lines.Count(l => by(l.Row) == v))).Where(c => c.Item2 > 0).ToList();

    /// <summary>Builds the report. <paramref name="soundLines"/> gives each sound's description (its row's <c>source</c> when the sheet has none).</summary>
    public static AssetPlanReport Build(AssetPlanDef plan, IReadOnlyList<AssetUse> uses, ThemeChain chain, IReadOnlyDictionary<string, string> soundLines)
    {
        var users = uses.GroupBy(u => u.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Select(u => u.Owner).Distinct(StringComparer.Ordinal).Count(), StringComparer.Ordinal);
        var lines = plan.Assets.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => new AssetPlanLine(r,
                r.Kind == AssetPlanKinds.Animation ? ClipNow(r.Key, chain) : chain.Now(r.Key),
                soundLines.TryGetValue(r.Key, out var prompt) && prompt.Length > 0 ? prompt : r.Source ?? "",
                users.GetValueOrDefault(r.Key)))
            .ToList();
        var borrowed = plan.Assets.SelectMany(r => r.BorrowedBy.Select(o => (Owner: o, r.Key))).OrderBy(b => b.Owner, StringComparer.Ordinal).ToList();
        return new AssetPlanReport(lines, borrowed);
    }

    private static string ClipNow(string key, ThemeChain chain)
    {
        var dot = key.LastIndexOf('.');
        return chain.ClipsOf(key[..dot]).Contains(key[(dot + 1)..]) ? "clip in " + key[..dot] : "NO CLIP in " + key[..dot];
    }

    /// <summary>The report as text for the console.</summary>
    public string ToText()
    {
        var text = new StringBuilder();
        text.AppendLine($"Asset plan: {Lines.Count} rows");
        text.AppendLine("  by kind:   " + Join(Count(r => r.Kind, AssetPlanKinds.All)));
        text.AppendLine("  by route:  " + Join(Count(r => r.Route, AssetRoutes.All)));
        text.AppendLine("  by status: " + Join(Count(r => r.Status, AssetPlanStatuses.All)));
        foreach (var kind in AssetPlanKinds.All)
        {
            var ofKind = Lines.Where(l => l.Row.Kind == kind).ToList();
            if (ofKind.Count == 0) continue;
            text.AppendLine($"  {kind}: " + Join(AssetPlanStatuses.All.Select(s => (s, ofKind.Count(l => l.Row.Status == s))).Where(c => c.Item2 > 0).ToList()));
        }

        Section(text, "Meshy still has to make", ToMake(AssetRoutes.Meshy), l => $"{l.Row.Status,-12} {l.Row.Key}  [now {l.Now}]  {l.Row.Source}");
        Section(text, "ElevenLabs still has to make", ToMake(AssetRoutes.ElevenLabs), l => $"{l.Row.Status,-12} {l.Row.Key}  [now {l.Now}]  \"{l.Description}\"");
        Section(text, "Still to make by hand", ToMake(AssetRoutes.Hand), l => $"{l.Row.Status,-12} {l.Row.Key}  [now {l.Now}]  {l.Row.Source ?? l.Row.Notes}");
        Section(text, "Still to make in code (themegen, mapgen, effects)", ToMake(AssetRoutes.Code), l => $"{l.Row.Status,-12} {l.Row.Key}  [now {l.Now}]  {l.Row.Source ?? l.Row.Notes}");
        Section(text, "Still to find as CC0", ToMake(AssetRoutes.Cc0), l => $"{l.Row.Status,-12} {l.Row.Key}  [now {l.Now}]  {l.Description}");

        Section(text, "Planned, not used by content yet", Planned, l => $"{l.Row.Status,-12} {l.Row.Key}  [now {l.Now}]  for {l.Row.PlannedFor}");

        text.AppendLine();
        text.AppendLine($"Stand-ins: {Borrowed.Count} definition(s) borrow another's key and need an asset of their own");
        foreach (var group in Borrowed.GroupBy(b => b.Key, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
            text.AppendLine($"  {group.Key}: {string.Join(", ", group.Select(b => b.Owner))}");

        Section(text, "Placeholder accepted", Lines.Where(l => l.Row.Route == AssetRoutes.PlaceholderOk).ToList(), l => $"{l.Row.Key}  [now {l.Now}]  {l.Row.Notes}");
        Section(text, "In the game", Lines.Where(l => l.Row.Status == AssetPlanStatuses.InGame && l.Row.Route != AssetRoutes.PlaceholderOk).ToList(),
            l => $"{l.Row.Route,-12} {l.Row.Key}  [now {l.Now}]");
        return text.ToString();
    }

    private static void Section(StringBuilder text, string title, IReadOnlyList<AssetPlanLine> lines, Func<AssetPlanLine, string> line)
    {
        text.AppendLine();
        text.AppendLine($"{title}: {lines.Count}");
        foreach (var l in lines) text.AppendLine("  " + line(l));
    }

    private static string Join(IEnumerable<(string Value, int Count)> counts) => string.Join(", ", counts.Select(c => $"{c.Value} {c.Count}"));
}
