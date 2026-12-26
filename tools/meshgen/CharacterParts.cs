using Game.Content.Themes;

namespace Game.MeshGen;

/// <summary>
/// T-1103 (after the T-1098 pilot): the generated player parts on the character image (docs/THEMES.md §7, "Generated base bodies"): one base body per gender on a
/// <see cref="BodySide"/> square region, and generated hairstyles on 128 cells, taken from the end of the page; the worn pieces fill the cells left in order from the start.
/// The bodies are the game's <c>model.char.body_*</c>; the face and hairstyle parts sit on their plain heads.
/// </summary>
public static class CharacterParts
{
    /// <summary>Where the packed generated parts go, inside the theme.</summary>
    public const string Folder = ThemeContract.CharacterFolder + "/parts/";

    /// <summary>
    /// A base body's region on the character image: a 3 x 3 block of 128 cells (the pilot's 2 x 2 was soft up close). Two bodies take 18 of the 64 cells, which
    /// leaves room for every worn piece in the game today; a second image would cost a draw call a character (ADR-006, "the squeeze").
    /// </summary>
    public const int BodySide = 384;

    /// <summary>The generated player parts in the theme (records of <c>char</c> assets): bodies first, then hairstyles, each by key.</summary>
    public static List<AssetSpec> Parts(AssetList list, IEnumerable<ModelRecord> records) =>
        records.Select(r => list.Assets.FirstOrDefault(a => a.Key == r.Key)).OfType<AssetSpec>().Where(s => s.Kind == AssetSpec.CharKind)
            .OrderBy(s => s.Body ? 0 : 1).ThenBy(s => s.Key, StringComparer.Ordinal).ToList();

    /// <summary>Where everything goes: the generated parts from the end of the page (a body on an aligned block), the worn pieces in the cells left, in order from cell 1.</summary>
    public sealed record Placement(IReadOnlyList<(int X, int Y)> Pieces, IReadOnlyList<(AssetSpec Spec, CharacterImage.Region Region)> Parts);

    public static Placement Layout(int pieces, IReadOnlyList<AssetSpec> parts)
    {
        const int per = CharacterImage.Side / CharacterImage.Cell;
        var taken = new bool[per * per];
        taken[CharacterImage.WhiteCell] = true;
        var regions = new List<(AssetSpec, CharacterImage.Region)>();
        foreach (var spec in parts)
        {
            var span = spec.Body ? BodySide / CharacterImage.Cell : 1;
            var placed = false;
            for (var row = per - span; row >= 0 && !placed; row -= span)
                for (var column = per - span; column >= 0 && !placed; column -= span)
                {
                    var cells = Enumerable.Range(0, span).SelectMany(dy => Enumerable.Range(0, span).Select(dx => (row + dy) * per + column + dx)).ToList();
                    if (cells.Any(c => taken[c])) continue;
                    foreach (var c in cells) taken[c] = true;
                    regions.Add((spec, new CharacterImage.Region(spec.Key, column * CharacterImage.Cell, row * CharacterImage.Cell, span * CharacterImage.Cell)));
                    placed = true;
                }
            if (!placed) throw new MeshGenException($"{spec.Key}: no room left on the {CharacterImage.Side}x{CharacterImage.Side} character image");
        }
        var free = Enumerable.Range(0, per * per).Where(c => !taken[c]).ToList();
        if (pieces > free.Count)
            throw new MeshGenException($"{pieces} worn pieces do not fit the {CharacterImage.Side}x{CharacterImage.Side} character image at {CharacterImage.Cell}x{CharacterImage.Cell} a piece ({free.Count} cells left{(parts.Count > 0 ? " beside the generated bodies and hairstyles" : "")})");
        return new Placement(free.Take(pieces).Select(CharacterImage.CellAt).ToList(), regions);
    }
}
