using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Game.Content.Themes;

/// <summary>
/// T-1092 (D-1091 choice 2 B, docs/THEMES.md "Effect recipes"): an effect key's manifest entry may be a <b>recipe</b> instead of a scene file: data that says which
/// family of effect plays, in which colours and with which motif from the theme's sprite sheet. The client's one effect batch plays any recipe, so a theme restyles
/// its effects by changing data. Shared by <c>validate</c> and the client (linked into it), so both read a recipe the same way.
/// <code>"vfx.skill.bolt.fire": { "fx": { "family": "bolt", "colors": ["#f7bb30", "#ff7f8c"], "motif": "flame", "size": 1 } }</code>
/// Presentation only: a recipe never says what an effect does in the game.
/// </summary>
public sealed class EffectRecipe
{
    /// <summary>The manifest field that holds a recipe.</summary>
    public const string Field = "fx";

    /// <summary>The key prefix of the entries that may hold a recipe.</summary>
    public const string KeyPrefix = "vfx.";

    /// <summary>
    /// The render role (VOCABULARY "Render roles") of the theme's sprite sheet: one 256x256 picture of <see cref="Motifs"/>.Length white cells with an outline, tinted
    /// by each sprite's colour. The first theme layer whose manifest tags an entry with it gives the sheet.
    /// </summary>
    public const string SheetRole = "fx_sheet";

    /// <summary>The sheet's side in pixels, and the cells across it (4 x 4 cells of 64).</summary>
    public const int SheetSize = 256, SheetCells = 4;

    // Families (VOCABULARY "Effect families"): how an effect moves, where it plays.
    public const string Strike = "strike", Bolt = "bolt", Chain = "chain", Burst = "burst", Zone = "zone", Aura = "aura", Buff = "buff", Debuff = "debuff",
        Heal = "heal", Shield = "shield", Control = "control", Summon = "summon", Warp = "warp", Displace = "displace", Death = "death";

    /// <summary>The 15 families of D-1091.</summary>
    public static readonly IReadOnlyList<string> Families = new[] { Strike, Bolt, Chain, Burst, Zone, Aura, Buff, Debuff, Heal, Shield, Control, Summon, Warp, Displace, Death };

    /// <summary>The motifs (VOCABULARY "Effect motifs"), in the order of the sheet's cells (row by row, from the top left).</summary>
    public static readonly IReadOnlyList<string> Motifs = new[]
    {
        "dot", "spark", "star", "heart", "drop", "chevron", "flame", "feather", "swirl", "ring", "shard", "bubble", "coil", "puff", "slip", "snowflake",
    };

    /// <summary>Where a lasting look stays (D-1091 status rule 2): over the head, round the body, on the ground. Batch c plays them.</summary>
    public static readonly IReadOnlyList<string> LastingPlaces = new[] { LastingHead, LastingBody, LastingGround };

    /// <summary>A lasting look over the head (a stun's stars, a cheat-death ring).</summary>
    public const string LastingHead = "head";

    /// <summary>A lasting look round the body (a shield's bubble).</summary>
    public const string LastingBody = "body";

    /// <summary>A lasting look on the ground at the feet (an aura's ring, a root's coil).</summary>
    public const string LastingGround = "ground";

    /// <summary>The fields a recipe may have.</summary>
    public static readonly IReadOnlyList<string> Fields = new[] { "family", "colors", "motif", "size", "lasting" };

    /// <summary>The most colours a recipe gives (core, edge, accent).</summary>
    public const int MaxColors = 3;

    /// <summary>The smallest and largest <c>size</c> (1: the family's own size).</summary>
    public const double MinSize = 0.25, MaxSize = 3;

    /// <summary>A recipe that is already known good.</summary>
    public EffectRecipe(string family, IReadOnlyList<string> colors, string motif, double size = 1, string? lasting = null)
    {
        Family = family;
        Colors = colors;
        Motif = motif;
        Size = size;
        Lasting = lasting;
    }

    /// <summary>One of <see cref="Families"/>.</summary>
    public string Family { get; }

    /// <summary>One to three <c>#rrggbb</c> colours (core, edge, accent); empty when the recipe gives none (the family draws in white, the sheet's own colour).</summary>
    public IReadOnlyList<string> Colors { get; }

    /// <summary>One of <see cref="Motifs"/>; the family's own when the recipe gives none (<see cref="DefaultMotif"/>).</summary>
    public string Motif { get; }

    /// <summary>The motif's cell on the sheet (0 at the top left).</summary>
    public int Cell => IndexOf(Motifs, Motif);

    /// <summary>A scale on the family's own size, <see cref="MinSize"/> to <see cref="MaxSize"/>.</summary>
    public double Size { get; }

    /// <summary>One of <see cref="LastingPlaces"/> for a look that stays while its status lasts, or null for a one-shot.</summary>
    public string? Lasting { get; }

    /// <summary>The motif a family draws when its recipe names none.</summary>
    public static string DefaultMotif(string family) => family switch
    {
        Strike => "star",
        Bolt => "dot",
        Chain => "spark",
        Burst => "puff",
        Zone => "spark",
        Aura => "ring",
        Buff => "chevron",
        Debuff => "drop",
        Heal => "heart",
        Shield => "bubble",
        Control => "star",
        Summon => "ring",
        Warp => "swirl",
        Displace => "puff",
        _ => "puff",
    };

    /// <summary>True when <paramref name="entry"/> (a manifest entry) has a <see cref="Field"/>.</summary>
    public static bool Has(JsonElement entry) => entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(Field, out _);

    /// <summary>
    /// Reads the recipe of a manifest entry. Null without an <c>fx</c> field. With one that is not a valid recipe, null and <paramref name="error"/> says why (validate
    /// reports it; the client plays nothing and warns once).
    /// </summary>
    public static EffectRecipe? Read(JsonElement entry, out string? error)
    {
        error = null;
        if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty(Field, out var fx)) return null;
        if (fx.ValueKind != JsonValueKind.Object)
        {
            error = "'fx' must be an object (family, colors, motif, size, lasting)";
            return null;
        }
        foreach (var property in fx.EnumerateObject())
        {
            if (IndexOf(Fields, property.Name) >= 0) continue;
            error = "'fx' has an unknown field '" + property.Name + "'; a recipe has " + string.Join(", ", Fields);
            return null;
        }
        if (!fx.TryGetProperty("family", out var familyValue) || familyValue.ValueKind != JsonValueKind.String || IndexOf(Families, familyValue.GetString()!) < 0)
        {
            error = "'fx.family' must be one of " + string.Join(", ", Families);
            return null;
        }
        var family = familyValue.GetString()!;
        var colors = new List<string>();
        if (fx.TryGetProperty("colors", out var colorList))
        {
            if (colorList.ValueKind != JsonValueKind.Array || colorList.GetArrayLength() < 1 || colorList.GetArrayLength() > MaxColors)
            {
                error = "'fx.colors' must be a list of 1 to " + MaxColors + " colours";
                return null;
            }
            foreach (var color in colorList.EnumerateArray())
            {
                if (color.ValueKind != JsonValueKind.String || !IsColor(color.GetString()!))
                {
                    error = "'fx.colors' holds '" + color + "', which is not a #rrggbb colour";
                    return null;
                }
                colors.Add(color.GetString()!.ToLowerInvariant());
            }
        }
        var motif = DefaultMotif(family);
        if (fx.TryGetProperty("motif", out var motifValue))
        {
            if (motifValue.ValueKind != JsonValueKind.String || IndexOf(Motifs, motifValue.GetString()!) < 0)
            {
                error = "'fx.motif' must be one of the sheet's motifs: " + string.Join(", ", Motifs);
                return null;
            }
            motif = motifValue.GetString()!;
        }
        var size = 1.0;
        if (fx.TryGetProperty("size", out var sizeValue))
        {
            if (sizeValue.ValueKind != JsonValueKind.Number || sizeValue.GetDouble() < MinSize || sizeValue.GetDouble() > MaxSize)
            {
                error = "'fx.size' must be a number from " + MinSize + " to " + MaxSize;
                return null;
            }
            size = sizeValue.GetDouble();
        }
        string? lasting = null;
        if (fx.TryGetProperty("lasting", out var lastingValue))
        {
            if (lastingValue.ValueKind != JsonValueKind.String || IndexOf(LastingPlaces, lastingValue.GetString()!) < 0)
            {
                error = "'fx.lasting' must be one of " + string.Join(", ", LastingPlaces) + " (or left out: the effect plays once)";
                return null;
            }
            lasting = lastingValue.GetString();
        }
        return new EffectRecipe(family, colors, motif, size, lasting);
    }

    /// <summary>True for <c>#rrggbb</c>.</summary>
    public static bool IsColor(string text)
    {
        if (text.Length != 7 || text[0] != '#') return false;
        for (var i = 1; i < 7; i++)
            if (!Uri.IsHexDigit(text[i])) return false;
        return true;
    }

    private static int IndexOf(IReadOnlyList<string> list, string value)
    {
        for (var i = 0; i < list.Count; i++)
            if (string.Equals(list[i], value, StringComparison.Ordinal)) return i;
        return -1;
    }
}
