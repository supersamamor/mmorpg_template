using System;
using Game.Client.Core.Theme;
using Game.Content.Themes;

namespace Game.Client.Core.Fx;

/// <summary>The effect families of D-1091 (VOCABULARY "Effect families"): how an effect moves and where it plays. Batch a (T-1092) plays the first seven.</summary>
public enum FxFamily
{
    /// <summary>A close blow lands on the target: an arc across it, an impact star and sparks.</summary>
    Strike,

    /// <summary>A thing flies from the caster to one target and splashes.</summary>
    Bolt,

    /// <summary>A line that hits and hops (batch b).</summary>
    Chain,

    /// <summary>Everything in a square round a point is hit: the edge grows to the area's real square.</summary>
    Burst,

    /// <summary>The accent of a ground zone (batch b).</summary>
    Zone,

    /// <summary>A ring at a bearer's feet (batch b).</summary>
    Aura,

    /// <summary>Something good starts: a ring at the feet, motifs rise.</summary>
    Buff,

    /// <summary>Something bad starts: a blot over the head, drips sink to a splat at the feet.</summary>
    Debuff,

    /// <summary>HP or SP comes back: hearts (or motes) rise past the body, a soft glow.</summary>
    Heal,

    /// <summary>Damage is soaked (batch c).</summary>
    Shield,

    /// <summary>A target cannot act (batch c).</summary>
    Control,

    /// <summary>Helpers appear (batch b).</summary>
    Summon,

    /// <summary>Someone vanishes and appears (batch b).</summary>
    Warp,

    /// <summary>A target is dragged or thrown (batch b).</summary>
    Displace,

    /// <summary>A body falls: a soot puff and stars that rise.</summary>
    Death,
}

/// <summary>
/// A theme recipe (<see cref="EffectRecipe"/>, the manifest's <c>fx</c>) ready to play: the family, the sheet cell of its motif, its colours and size. Made once per
/// key and kept, so playing it allocates nothing. Presentation only.
/// </summary>
public sealed class FxLook
{
    private FxLook? _bodyStar;

    /// <summary>A look from plain values (tests, and the body star of an area).</summary>
    public FxLook(FxFamily family, int cell, ThemeColor core, ThemeColor edge, ThemeColor accent, float size = 1, string? lasting = null)
    {
        Family = family;
        Cell = cell;
        Core = core;
        Edge = edge;
        Accent = accent;
        Size = size;
        Lasting = lasting;
    }

    /// <summary>The family.</summary>
    public FxFamily Family { get; }

    /// <summary>The motif's cell on the sheet (0 at the top left, row by row).</summary>
    public int Cell { get; }

    /// <summary>The first colour (white when the recipe gives none).</summary>
    public ThemeColor Core { get; }

    /// <summary>The second colour (the first when the recipe gives one).</summary>
    public ThemeColor Edge { get; }

    /// <summary>The third colour (the second when the recipe gives fewer).</summary>
    public ThemeColor Accent { get; }

    /// <summary>A scale on the family's own size.</summary>
    public float Size { get; }

    /// <summary>Where a lasting look stays (<c>head</c>, <c>body</c>, <c>ground</c>), or null for a one-shot. Batch c plays lasting looks; batch a plays them once.</summary>
    public string? Lasting { get; }

    /// <summary>True for the families whose one use covers an area: played once per use, with a small star on each body hit (<see cref="BodyStar"/>).</summary>
    public bool IsArea => Family == FxFamily.Burst;

    /// <summary>The small strike an area's hit leaves on each body: the same motif and colours, smaller. Made once.</summary>
    public FxLook BodyStar => _bodyStar ??= new FxLook(FxFamily.Strike, Cell, Core, Edge, Accent, Size * 0.6f);

    /// <summary>The look of a recipe; null for a family the client does not know (a newer theme).</summary>
    public static FxLook? From(EffectRecipe recipe)
    {
        if (!Enum.TryParse<FxFamily>(recipe.Family, ignoreCase: true, out var family)) return null;
        var core = recipe.Colors.Count > 0 && ThemeColor.TryParse(recipe.Colors[0], out var c0) ? c0 : ThemeColor.White;
        var edge = recipe.Colors.Count > 1 && ThemeColor.TryParse(recipe.Colors[1], out var c1) ? c1 : core;
        var accent = recipe.Colors.Count > 2 && ThemeColor.TryParse(recipe.Colors[2], out var c2) ? c2 : edge;
        return new FxLook(family, recipe.Cell, core, edge, accent, (float)recipe.Size, recipe.Lasting);
    }
}
