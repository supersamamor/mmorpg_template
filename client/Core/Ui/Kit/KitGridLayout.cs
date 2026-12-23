using System;

namespace Game.Client.Core.Ui.Kit;

/// <summary>What a shop card shows (T-1046). The caller fills it from its own view model; the painted grid draws it and nothing else.</summary>
public struct ShopCardView : IEquatable<ShopCardView>
{
    /// <summary>The icon's asset key (<c>icon.*</c>), or null.</summary>
    public string? IconKey;

    /// <summary>The name; it wraps and is never cut.</summary>
    public string? Name;

    /// <summary>The price as written (<c>1,480</c>), after the coin glyph.</summary>
    public string? Price;

    /// <summary>The words of the danger tag beside the price when the balance does not cover one (<c>Short</c>); null for none.</summary>
    public string? ShortWord;

    /// <summary>The chosen card: a ring and a tick.</summary>
    public bool Selected;

    /// <inheritdoc />
    public bool Equals(ShopCardView other) =>
        IconKey == other.IconKey && Name == other.Name && Price == other.Price && ShortWord == other.ShortWord && Selected == other.Selected;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ShopCardView other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => (IconKey, Name, Price, ShortWord, Selected).GetHashCode();
}

/// <summary>The marks a shop card draws for its states (T-1046): never a colour alone.</summary>
public static class ShopCardMarks
{
    /// <summary>The marks of a card: a ring and a tick when chosen, words when the balance is short.</summary>
    public static System.Collections.Generic.IReadOnlyList<KitMark> Of(ShopCardView card)
    {
        var marks = new System.Collections.Generic.List<KitMark>();
        if (card.Selected)
        {
            marks.Add(KitMark.Ring);
            marks.Add(KitMark.Tick);
        }
        if (!string.IsNullOrEmpty(card.ShortWord)) marks.Add(KitMark.StateWords);
        return marks;
    }
}

/// <summary>
/// Where the cells of a painted grid go (T-1046): as many columns as fit the width, rows as they fill, in any unit (the grid passes canvas units). Pure, so the
/// rule is tested without a screen. With <c>stretch</c> the cells widen to fill the row (shop cards); without, they keep their width and the row starts at the left
/// (item cells).
/// </summary>
public readonly struct KitGridLayout
{
    private KitGridLayout(int count, int columns, double cellWidth, double cellHeight, double gapX, double gapY)
    {
        Count = count;
        Columns = columns;
        CellWidth = cellWidth;
        CellHeight = cellHeight;
        GapX = gapX;
        GapY = gapY;
    }

    /// <summary>How many cells.</summary>
    public int Count { get; }

    /// <summary>Cells in a row: at least one.</summary>
    public int Columns { get; }

    /// <summary>A cell's width as laid out.</summary>
    public double CellWidth { get; }

    /// <summary>A cell's height (with the room under it for a caption, when the grid has captions).</summary>
    public double CellHeight { get; }

    /// <summary>The gap between cells in a row.</summary>
    public double GapX { get; }

    /// <summary>The gap between rows.</summary>
    public double GapY { get; }

    /// <summary>How many rows.</summary>
    public int Rows => Count == 0 ? 0 : (Count + Columns - 1) / Columns;

    /// <summary>The height of all rows.</summary>
    public double Height => Rows == 0 ? 0 : Rows * CellHeight + (Rows - 1) * GapY;

    /// <summary>The width of a full row.</summary>
    public double Width => Columns * CellWidth + (Columns - 1) * GapX;

    /// <summary>
    /// Lays <paramref name="count"/> cells out in <paramref name="width"/>: columns of at least <paramref name="cellWidth"/> with <paramref name="gapX"/> between
    /// them, never fewer than one (a width under one cell still shows one, cut by nothing: the caller scrolls or shrinks).
    /// </summary>
    public static KitGridLayout Compute(int count, double width, double cellWidth, double cellHeight, double gapX, double gapY, bool stretch)
    {
        count = Math.Max(0, count);
        cellWidth = Math.Max(1, cellWidth);
        var columns = Math.Max(1, (int)Math.Floor((width + gapX + 0.01) / (cellWidth + gapX)));
        var laid = cellWidth;
        if (stretch && width > 0) laid = Math.Max(1, (width - (columns - 1) * gapX) / columns);
        else if (columns == 1 && width > 0 && width < cellWidth) laid = width;
        return new KitGridLayout(count, columns, laid, cellHeight, gapX, gapY);
    }

    /// <summary>The left edge of cell <paramref name="index"/>.</summary>
    public double X(int index) => index % Columns * (CellWidth + GapX);

    /// <summary>The top edge of cell <paramref name="index"/>.</summary>
    public double Y(int index) => index / Columns * (CellHeight + GapY);

    /// <summary>The cell under a point, or -1 (a gap, or outside).</summary>
    public int IndexAt(double x, double y)
    {
        if (x < 0 || y < 0 || Count == 0) return -1;
        var column = (int)Math.Floor(x / (CellWidth + GapX));
        var row = (int)Math.Floor(y / (CellHeight + GapY));
        if (column >= Columns || x - column * (CellWidth + GapX) > CellWidth || y - row * (CellHeight + GapY) > CellHeight) return -1;
        var index = row * Columns + column;
        return index < Count ? index : -1;
    }

    /// <summary>The first and one past the last cell that may show between <paramref name="top"/> and <paramref name="bottom"/>: the grid paints only these.</summary>
    public (int First, int End) Visible(double top, double bottom)
    {
        if (Count == 0 || bottom < top) return (0, 0);
        var step = CellHeight + GapY;
        var first = Math.Max(0, (int)Math.Floor(top / step)) * Columns;
        var end = Math.Min(Count, ((int)Math.Floor(Math.Max(0, bottom) / step) + 1) * Columns);
        return (Math.Min(first, Count), Math.Max(Math.Min(first, Count), end));
    }
}
