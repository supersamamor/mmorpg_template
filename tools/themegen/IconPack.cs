using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Game.Content.Loading;
using Game.Content.Registry;
using Game.Shared.Definitions;
using Game.Shared.Vocabulary;

namespace Game.ThemeGen;

/// <summary>
/// T-1061: the game's icons (design D-1047, style A "flat vector"), drawn as SVG files kept in the repository and packed into atlas pages of the game's theme
/// <c>themes/office</c>. One drawing per <c>icon.*</c> key: <c>tools/themegen/icons/&lt;category&gt;/&lt;name&gt;.svg</c> is the picture of
/// <c>icon.&lt;category&gt;.&lt;name&gt;</c>. A drawing holds only its object; the plate it sits on (the category's silhouette in the icon grammar) is a template
/// in <c>icons/templates/</c> chosen from the content: an item's kind, and for equipment the mark of the slot the item names. A slot change in content is
/// therefore a re-export, not a redraw. The content decides which keys exist; this class never names an item, a skill or a status.
/// T-1102: a job's crest is the senior crest (D-1068 C6 option B) when the job is a promotion, two or more steps from a starting job (<see cref="Depth"/>).
/// </summary>
public static class IconPack
{
    /// <summary>The side of every icon drawing and of its cell on a page, in pixels (D-1045: a 62 dp cell stays sharp at 150%).</summary>
    public const int Canvas = 96;

    /// <summary>A page is at most this wide and high (ARCHITECTURE §9).</summary>
    public const int PageSize = UiPack.MaxSize;

    /// <summary>From one cell's left edge to the next: the cell and 4 clear pixels, so filtering and mipmaps never mix two icons.</summary>
    public const int Pitch = 100;

    /// <summary>Clear pixels before the first cell of a row or column.</summary>
    public const int Margin = 4;

    /// <summary>Cells in one row, and rows on one full page.</summary>
    public const int PerRow = (PageSize - 2 * Margin) / Pitch;

    /// <summary>Icons on one full page.</summary>
    public const int PerPage = PerRow * PerRow;

    /// <summary>The folder of the pages inside the theme; the generator owns it.</summary>
    public const string Folder = "icons";

    /// <summary>The key prefix of every icon.</summary>
    public const string KeyPrefix = "icon.";

    /// <summary>
    /// The order of the categories on the pages, so the icons one screen shows together share a page (one texture, one draw call): the bag's items with the
    /// jobs, emblems and outfits, then the skills and statuses of the HUD. A category not listed comes last, by name.
    /// </summary>
    public static readonly string[] PageOrder = { "item", "job", "emblem", "outfit", "skill", "status" };

    private const string TemplateFolder = "templates";
    private const string TintFile = "tints.json";
    private const string TintToken = "{tint}";
    private const string TintAttribute = "data-tint";
    private const string FieldFile = "fields.json";
    private const string FieldToken = "{field}";
    private const string FieldLightToken = "{field_light}";
    private const string FieldDarkToken = "{field_dark}";
    private const string FieldAttribute = "data-field";
    private const string NoJobField = "no_job";
    private const string PaletteFile = "palette.json";

    /// <summary>A named colour of <c>icons/palette.json</c> in a template: <c>{palette.brass}</c>.</summary>
    private static readonly System.Text.RegularExpressions.Regex PaletteToken = new(@"\{palette\.([a-z0-9_]+)\}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The crest of a job, and of a promotion (D-1068 C6 option B: the senior crest, a brass top band and a star).</summary>
    private const string JobTemplate = "job";
    private const string SeniorJobTemplate = "job_senior";

    /// <summary>How many steps up the <c>parent_job_id</c> chain a job is at least to be a promotion: a starting job is 0, a first job 1.</summary>
    public const int PromotionDepth = 2;
    private const string Cream = "#fffaf0";
    private const string Plum = "#4a3a5c";

    /// <summary>The template of each item kind. An item kind not listed sits on the plain item plate.</summary>
    private static readonly IReadOnlyDictionary<ItemKind, string> KindTemplates = new Dictionary<ItemKind, string>
    {
        [ItemKind.Equip] = "equip",
        [ItemKind.Card] = "card",
        [ItemKind.Quest] = "quest",
    };

    private const string PlainItemTemplate = "item";

    /// <summary>The slot mark of each equipment slot: nine marks for ten slots, the two accessory slots share one (D-1047 grammar §5).</summary>
    public static readonly IReadOnlyDictionary<string, string> SlotMarks = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [EquipSlots.Weapon] = "weapon", [EquipSlots.Shield] = "shield", [EquipSlots.HeadTop] = "head_top", [EquipSlots.HeadMid] = "head_mid",
        [EquipSlots.HeadLow] = "head_low", [EquipSlots.Body] = "body", [EquipSlots.Garment] = "garment", [EquipSlots.Footgear] = "footgear",
        [EquipSlots.Accessory1] = "accessory", [EquipSlots.Accessory2] = "accessory",
    };

    /// <summary>The drawings, relative to the repository.</summary>
    public static readonly string SourceFolder = Path.Combine("tools", "themegen", "icons");

    /// <summary>The file of page <paramref name="index"/>, relative to the theme folder.</summary>
    public static string PageFile(int index) => $"{Folder}/page_{index}.png";

    /// <summary>The icons, drawn and packed: the files of the pages (relative to the themes directory), the manifest entries, and what is still to draw.</summary>
    public sealed record Result(
        SortedDictionary<string, byte[]> Files,
        SortedDictionary<string, JsonObject> Entries,
        IReadOnlyList<string> ContentKeys,
        IReadOnlyList<string> Missing);

    /// <summary>
    /// Draws every icon of <paramref name="sourceDir"/> for the keys the content in <paramref name="contentDir"/> uses and packs them. Fails on a drawing no
    /// content uses, on a drawing that is not on the canvas, and on an equipment item whose slot has no mark. A key with no drawing yet is listed in
    /// <see cref="Result.Missing"/> (the client then finds it in <c>default</c>).
    /// </summary>
    public static Result Generate(string contentDir, string sourceDir)
    {
        var content = LoadContent(contentDir);
        var keys = IconKeys(content);
        var tints = LoadTints(sourceDir);
        var drawn = Drawings(sourceDir);
        var unused = drawn.Keys.Where(k => !keys.Contains(k)).ToList();
        if (unused.Count > 0)
            throw new InvalidOperationException($"{unused.Count} icon drawing(s) have no key in the content: {string.Join(", ", unused)}. Delete the file or fix its name (icons/<category>/<name>.svg is icon.<category>.<name>).");

        var order = drawn.Keys.OrderBy(Rank).ThenBy(k => k, StringComparer.Ordinal).ToList();
        var pictures = order.Select(k => (Key: k, Canvas: Draw(k, drawn[k], content, sourceDir, tints))).ToList();

        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var entries = new SortedDictionary<string, JsonObject>(StringComparer.Ordinal);
        for (var page = 0; page * PerPage < pictures.Count; page++)
        {
            var onPage = pictures.Skip(page * PerPage).Take(PerPage).ToList();
            var rows = (onPage.Count + PerRow - 1) / PerRow;
            var height = 64;
            while (height < Margin + (rows - 1) * Pitch + Canvas + Margin) height *= 2;
            var rgba = new byte[PageSize * height * 4];
            for (var i = 0; i < rgba.Length; i += 4) rgba[i] = rgba[i + 1] = rgba[i + 2] = 255;
            for (var i = 0; i < onPage.Count; i++)
            {
                var (x, y) = (Margin + i % PerRow * Pitch, Margin + i / PerRow * Pitch);
                onPage[i].Canvas.CopyTo(rgba, PageSize, x, y);
                entries[onPage[i].Key] = new JsonObject { ["file"] = PageFile(page), ["region"] = new JsonArray(x, y, Canvas, Canvas) };
            }
            files[UiPack.Theme + "/" + PageFile(page)] = UiPng.Write(rgba, PageSize, height);
        }
        var missing = keys.Where(k => !drawn.ContainsKey(k)).OrderBy(Rank).ThenBy(k => k, StringComparer.Ordinal).ToList();
        return new Result(files, entries, keys.OrderBy(k => k, StringComparer.Ordinal).ToList(), missing);
    }

    /// <summary>The category of an icon key: <c>item</c> for <c>icon.item.knife</c>.</summary>
    public static string Category(string key)
    {
        var rest = key.StartsWith(KeyPrefix, StringComparison.Ordinal) ? key[KeyPrefix.Length..] : key;
        var dot = rest.IndexOf('.');
        return dot < 0 ? rest : rest[..dot];
    }

    private static int Rank(string key)
    {
        var at = Array.IndexOf(PageOrder, Category(key));
        return at < 0 ? PageOrder.Length : at;
    }

    /// <summary>The drawing of one key on its template, as a 96 x 96 canvas.</summary>
    internal static UiCanvas Draw(string key, string file, ContentDatabase content, string sourceDir, IReadOnlyDictionary<string, string> tints)
    {
        var source = Path.GetRelativePath(sourceDir, file).Replace('\\', '/');
        var drawing = XElement.Load(file);
        var plate = PlateOf(key, content, source, LoadFields(sourceDir));
        var canvas = new UiCanvas(Canvas, Canvas, 1);
        var templateFile = Path.Combine(sourceDir, TemplateFolder, plate.Template + ".svg");
        var text = File.ReadAllText(templateFile);
        if (text.Contains(TintToken, StringComparison.Ordinal))
        {
            var tintName = (string?)drawing.Attribute(TintAttribute) ?? throw new InvalidOperationException($"{source}: the drawing sits on the '{plate.Template}' plate and needs {TintAttribute}=\"<{string.Join("|", tints.Keys)}>\"");
            if (!tints.TryGetValue(tintName, out var tint)) throw new InvalidOperationException($"{source}: {TintAttribute}=\"{tintName}\" is not one of {string.Join(", ", tints.Keys)} ({TintFile})");
            text = text.Replace(TintToken, tint, StringComparison.Ordinal);
        }
        if (text.Contains(FieldToken, StringComparison.Ordinal))
        {
            var field = plate.Field ?? (string?)drawing.Attribute(FieldAttribute)
                ?? throw new InvalidOperationException($"{source}: the '{plate.Template}' plate needs a colour: the content gives none, so the drawing needs {FieldAttribute}=\"#rrggbb\"");
            text = text.Replace(FieldLightToken, Mix(field, Cream, 0.5f, source), StringComparison.Ordinal)
                .Replace(FieldDarkToken, Mix(field, Plum, 0.4f, source), StringComparison.Ordinal)
                .Replace(FieldToken, Mix(field, field, 0, source), StringComparison.Ordinal);
        }
        if (PaletteToken.IsMatch(text))
        {
            var palette = LoadPalette(sourceDir);
            text = PaletteToken.Replace(text, m => palette.TryGetValue(m.Groups[1].Value, out var colour)
                ? Mix(colour, colour, 0, source)
                : throw new InvalidOperationException($"{TemplateFolder}/{plate.Template}.svg for {source}: {m.Value} is not a colour of {PaletteFile} ({string.Join(", ", palette.Keys)})"));
        }
        var markElements = plate.Mark is null ? null : XElement.Load(Path.Combine(sourceDir, TemplateFolder, "mark." + plate.Mark + ".svg")).Elements().ToList();
        IconSvg.Draw(canvas, XElement.Parse(text), $"{TemplateFolder}/{plate.Template}.svg for {source}", slot => slot switch
        {
            IconSvg.ObjectSlot => drawing.Elements(),
            IconSvg.MarkSlot => markElements,
            _ => null,
        });
        return canvas;
    }

    /// <summary>The plate a key's drawing sits on: its template, the slot mark of an equipment item, and the field colour the content gives (a skill's job, a job).</summary>
    internal sealed record Plate(string Template, string? Mark = null, string? Field = null);

    /// <summary>The plate of a key, from the content: the grammar's one silhouette per category (D-1047 §5).</summary>
    internal static Plate PlateOf(string key, ContentDatabase content, string source, IReadOnlyDictionary<string, string> fields)
    {
        switch (Category(key))
        {
            case "item":
            {
                var item = content.Items.All.First(i => i.IconAssetKey == key);
                var template = KindTemplates.TryGetValue(item.Kind, out var t) ? t : PlainItemTemplate;
                if (item.Kind != ItemKind.Equip) return new Plate(template);
                var slot = item.Equip?.Slots.FirstOrDefault();
                if (slot is null || !SlotMarks.TryGetValue(slot, out var mark))
                    throw new InvalidOperationException($"{source}: {item.Id} is equipment in slot '{slot}', which has no slot mark (IconPack.SlotMarks, icons/templates/mark.*.svg)");
                return new Plate(template, mark);
            }
            case "skill":
            {
                var skill = content.Skills.All.First(s => s.IconAssetKey == key);
                // The field is the colour of the job that teaches the skill; a skill no job teaches (a duo skill) takes the colour of fields.json.
                var job = content.Jobs.All.OrderBy(j => j.Id, StringComparer.Ordinal).FirstOrDefault(j => j.Skills.Any(s => s.SkillId == skill.Id));
                var field = job?.Look.ClothColor ?? fields[NoJobField];
                return new Plate(skill.Passive ? "skill_passive" : "skill_active", Field: field);
            }
            case "status":
                // Two statuses may share a key (Gardening Leave uses Sick Leave's); they must agree on the frame.
                var debuff = content.Statuses.All.Where(s => s.IconAssetKey == key).Select(s => s.Debuff).Distinct().ToList();
                if (debuff.Count != 1) throw new InvalidOperationException($"{source}: the statuses with {key} disagree on buff or debuff");
                return new Plate(debuff[0] ? "status_debuff" : "status_buff");
            case "job":
            {
                var job = content.Jobs.All.First(j => j.IconAssetKey == key);
                return new Plate(Depth(job, content) >= PromotionDepth ? SeniorJobTemplate : JobTemplate, Field: job.Look.ClothColor ?? throw new InvalidOperationException($"{source}: {job.Id} has no look.cloth_color, the colour of its crest"));
            }
            case "emblem":
                return new Plate("emblem");
            case "outfit":
                return new Plate("outfit");
            default:
                throw new InvalidOperationException($"{source}: no plate for the icon category '{Category(key)}' (IconPack.PlateOf)");
        }
    }

    /// <summary>
    /// How many steps a job is from a starting job (one with no <c>parent_job_id</c>): 0 for a starting job, 1 for a first job, 2 for a promotion. The content
    /// loader already refuses a missing parent; a loop is refused here too, by name.
    /// </summary>
    public static int Depth(JobDef job, ContentDatabase content)
    {
        var depth = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal) { job.Id };
        for (var at = job; at.ParentJobId is { } parent; depth++)
        {
            if (!seen.Add(parent)) throw new InvalidOperationException($"{job.Id}: its parent_job_id chain loops at {parent}");
            if (!content.Jobs.TryGet(parent, out var next)) throw new InvalidOperationException($"{at.Id}: parent_job_id {parent} is not a job");
            at = next;
        }
        return depth;
    }

    /// <summary>The named colours templates use (<c>icons/palette.json</c>): the brass of the senior crest.</summary>
    public static IReadOnlyDictionary<string, string> LoadPalette(string sourceDir)
    {
        var path = Path.Combine(sourceDir, PaletteFile);
        if (!File.Exists(path)) throw new InvalidOperationException($"a template names a colour of {PaletteFile}, and {path} does not exist");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? throw new InvalidOperationException(PaletteFile + " is empty");
    }

    /// <summary><paramref name="a"/> moved <paramref name="t"/> of the way to <paramref name="b"/>, as #rrggbb.</summary>
    private static string Mix(string a, string b, float t, string source)
    {
        static bool Valid(string c) => c.Length == 7 && c[0] == '#' && c.Skip(1).All(Uri.IsHexDigit);
        if (!Valid(a) || !Valid(b)) throw new InvalidOperationException($"{source}: colour '{a}' is not #rrggbb");
        int At(string c, int i) => Convert.ToInt32(c.Substring(i, 2), 16);
        var parts = new[] { 1, 3, 5 }.Select(i => (int)MathF.Round(At(a, i) + (At(b, i) - At(a, i)) * t));
        return "#" + string.Concat(parts.Select(v => v.ToString("x2", System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>Field colours the content cannot give (<c>icons/fields.json</c>): the field of a skill no job teaches.</summary>
    public static IReadOnlyDictionary<string, string> LoadFields(string sourceDir) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(sourceDir, FieldFile))) ?? throw new InvalidOperationException(FieldFile + " is empty");

    /// <summary>Every icon key the content uses: items, skills, statuses, jobs, outfits and the guild emblems.</summary>
    public static HashSet<string> IconKeys(ContentDatabase content)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        void Add(string? key)
        {
            if (!string.IsNullOrEmpty(key)) keys.Add(key);
        }
        foreach (var d in content.Items.All) Add(d.IconAssetKey);
        foreach (var d in content.Skills.All) Add(d.IconAssetKey);
        foreach (var d in content.Statuses.All) Add(d.IconAssetKey);
        foreach (var d in content.Jobs.All) Add(d.IconAssetKey);
        foreach (var d in content.Outfits.All) Add(d.IconAssetKey);
        foreach (var e in content.Balance.Guild.Emblems) Add(e);
        return keys;
    }

    /// <summary>Loads the content, or fails with its first errors.</summary>
    public static ContentDatabase LoadContent(string contentDir)
    {
        var loaded = ContentLoader.Load(contentDir);
        if (loaded.Database is null || !loaded.Success)
            throw new InvalidOperationException($"the content in {contentDir} does not load: " + string.Join("; ", loaded.Errors.Take(3).Select(e => e.ToString())));
        return loaded.Database;
    }

    /// <summary>The drawing file of every key that has one, by key.</summary>
    public static SortedDictionary<string, string> Drawings(string sourceDir)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var folder in Directory.GetDirectories(sourceDir).OrderBy(d => d, StringComparer.Ordinal))
        {
            var category = Path.GetFileName(folder);
            if (category == TemplateFolder) continue;
            foreach (var file in Directory.GetFiles(folder, "*.svg").OrderBy(f => f, StringComparer.Ordinal))
                result[KeyPrefix + category + "." + Path.GetFileNameWithoutExtension(file)] = file;
        }
        return result;
    }

    /// <summary>The plate tints by name (<c>icons/tints.json</c>: the pale tints of D-1047 §3).</summary>
    public static IReadOnlyDictionary<string, string> LoadTints(string sourceDir)
    {
        var tints = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(sourceDir, TintFile)))
            ?? throw new InvalidOperationException(TintFile + " is empty");
        return new SortedDictionary<string, string>(tints, StringComparer.Ordinal);
    }
}
