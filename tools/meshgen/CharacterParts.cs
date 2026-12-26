using Game.Content.Themes;

namespace Game.MeshGen;

/// <summary>
/// T-1103 (after the T-1098 pilot): the generated player parts on the character image (docs/THEMES.md §7, "Generated base bodies"): one base body per gender on a
/// <see cref="BodySide"/> square region taken from the end of the page; generated hairstyles and the worn pieces on cells sized by
/// <see cref="CharacterImage.CellFor"/> (T-1106: 128, or a 64 small cell), filling the cells left in order from the start.
/// The bodies are the game's <c>model.char.body_*</c>; the face and hairstyle parts sit on their plain heads.
/// </summary>
public static class CharacterParts
{
    /// <summary>Where the packed generated parts go, inside the theme.</summary>
    public const string Folder = ThemeContract.CharacterFolder + "/parts/";

    /// <summary>
    /// A base body's region on the character image: a 3 x 3 block of 128 cells (the pilot's 2 x 2 was soft up close). Two bodies take 18 of the 64 cells; the
    /// small pieces share cells four to one (T-1106), so the job pieces and hairstyles fit; a second image would cost a draw call a character (ADR-006, "the squeeze").
    /// </summary>
    public const int BodySide = 384;

    /// <summary>The generated player parts in the theme (records of <c>char</c> assets): bodies first, then hairstyles, each by key.</summary>
    public static List<AssetSpec> Parts(AssetList list, IEnumerable<ModelRecord> records) =>
        records.Select(r => list.Assets.FirstOrDefault(a => a.Key == r.Key)).OfType<AssetSpec>().Where(s => s.Kind == AssetSpec.CharKind)
            .OrderBy(s => s.Body ? 0 : 1).ThenBy(s => s.Key, StringComparer.Ordinal).ToList();

    /// <summary>
    /// T-1106: where everything goes, one region for each of <paramref name="items"/> (a key and its side: <see cref="BodySide"/>, <see cref="CharacterImage.Cell"/>
    /// or <see cref="CharacterImage.SmallCell"/>), in the same order. The bodies take aligned 3 x 3 blocks from the end of the page; the 128 pieces take the free
    /// cells in order from cell 1; the small pieces take the quarters of cell 0 (its first quarter is the white cell) and then the quarters of each next free cell,
    /// left to right and top to bottom. Each size is placed in the items' order, so the same items always give the same page.
    /// </summary>
    public sealed record Placement(IReadOnlyList<CharacterImage.Region> Regions, int FreeCells, int FreeSmallCells)
    {
        /// <summary>The room left counted in small cells: four to each free 128 cell, and the free quarters of the cells already split.</summary>
        public int FreeAsSmallCells => FreeCells * CharacterImage.SmallPerCell + FreeSmallCells;
    }

    public static Placement Layout(IReadOnlyList<(string Key, int Side)> items)
    {
        const int per = CharacterImage.Side / CharacterImage.Cell;
        const int quarter = CharacterImage.SmallCell;
        var taken = new bool[per * per];
        taken[CharacterImage.WhiteCell] = true;
        var regions = new CharacterImage.Region?[items.Count];
        foreach (var side in items.Select(i => i.Side).Distinct())
            if (side != BodySide && side != CharacterImage.Cell && side != quarter)
                throw new MeshGenException($"a region of {side} is not a size of the character image ({BodySide}, {CharacterImage.Cell} or {quarter})");

        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Side != BodySide) continue;
            const int span = BodySide / CharacterImage.Cell;
            var placed = false;
            for (var row = per - span; row >= 0 && !placed; row -= span)
                for (var column = per - span; column >= 0 && !placed; column -= span)
                {
                    var cells = Enumerable.Range(0, span).SelectMany(dy => Enumerable.Range(0, span).Select(dx => (row + dy) * per + column + dx)).ToList();
                    if (cells.Any(c => taken[c])) continue;
                    foreach (var c in cells) taken[c] = true;
                    regions[i] = new CharacterImage.Region(items[i].Key, column * CharacterImage.Cell, row * CharacterImage.Cell, BodySide);
                    placed = true;
                }
            if (!placed) throw new MeshGenException($"{items[i].Key}: no room left on the {CharacterImage.Side}x{CharacterImage.Side} character image");
        }

        var free = new Queue<int>(Enumerable.Range(0, per * per).Where(c => !taken[c]));
        var big = items.Count(i => i.Side == CharacterImage.Cell);
        var small = items.Count(i => i.Side == quarter);
        var whiteRoom = CharacterImage.SmallPerCell - 1;
        var cellsForSmall = Math.Max(0, (small - whiteRoom + CharacterImage.SmallPerCell - 1) / CharacterImage.SmallPerCell);
        if (big + cellsForSmall > free.Count)
            throw new MeshGenException($"{big} pieces at {CharacterImage.Cell}x{CharacterImage.Cell} and {small} at {quarter}x{quarter} do not fit the {CharacterImage.Side}x{CharacterImage.Side} character image ({free.Count} cells of {CharacterImage.Cell} left beside the white cell{(items.Any(i => i.Side == BodySide) ? " and the generated bodies" : "")})");

        for (var i = 0; i < items.Count; i++)
            if (items[i].Side == CharacterImage.Cell)
            {
                var (x, y) = CharacterImage.CellAt(free.Dequeue());
                regions[i] = new CharacterImage.Region(items[i].Key, x, y, CharacterImage.Cell);
            }

        // The small cells: the white cell's three neighbours in cell 0, then four in each next free cell.
        var quarters = new Queue<(int X, int Y)>(Quarters(CharacterImage.WhiteCell).Skip(1));
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Side != quarter) continue;
            if (quarters.Count == 0) foreach (var q in Quarters(free.Dequeue())) quarters.Enqueue(q);
            var (x, y) = quarters.Dequeue();
            regions[i] = new CharacterImage.Region(items[i].Key, x, y, quarter);
        }
        return new Placement(regions.Select(r => r!).ToList(), free.Count, quarters.Count);
    }

    /// <summary>The four small cells of 128 cell <paramref name="cell"/>: top left, top right, bottom left, bottom right.</summary>
    public static IEnumerable<(int X, int Y)> Quarters(int cell)
    {
        var (x, y) = CharacterImage.CellAt(cell);
        for (var dy = 0; dy < CharacterImage.Cell; dy += CharacterImage.SmallCell)
            for (var dx = 0; dx < CharacterImage.Cell; dx += CharacterImage.SmallCell)
                yield return (x + dx, y + dy);
    }
}
