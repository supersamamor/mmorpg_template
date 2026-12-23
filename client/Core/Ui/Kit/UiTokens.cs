using System;
using System.Collections.Generic;
using System.Globalization;

namespace Game.Client.Core.Ui.Kit;

/// <summary>An sRGB colour with alpha, each channel 0 to 255 (T-1046). Pure, so the engine layer turns it into its own colour type and the tests can compute contrast.</summary>
public readonly struct UiColor : IEquatable<UiColor>
{
    /// <summary>A colour from channels 0 to 255.</summary>
    public UiColor(byte r, byte g, byte b, byte a = 255)
    {
        R = r;
        G = g;
        B = b;
        A = a;
    }

    /// <summary>Red, 0 to 255.</summary>
    public byte R { get; }

    /// <summary>Green, 0 to 255.</summary>
    public byte G { get; }

    /// <summary>Blue, 0 to 255.</summary>
    public byte B { get; }

    /// <summary>Alpha, 0 (clear) to 255 (solid).</summary>
    public byte A { get; }

    /// <summary>Reads <c>#rrggbb</c> or <c>#rrggbbaa</c>. Throws on anything else: the tokens are written in code, so a typo must not pass.</summary>
    public static UiColor Hex(string text)
    {
        if (text.Length != 7 && text.Length != 9 || text[0] != '#') throw new FormatException("not a colour: " + text);
        byte At(int i) => byte.Parse(text.Substring(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new UiColor(At(1), At(3), At(5), text.Length == 9 ? At(7) : (byte)255);
    }

    /// <summary>The same colour with another alpha, 0 to 1.</summary>
    public UiColor WithAlpha(double alpha) => new UiColor(R, G, B, (byte)Math.Round(Math.Max(0, Math.Min(1, alpha)) * 255));

    /// <summary>This colour drawn over an opaque <paramref name="background"/>: what the eye sees.</summary>
    public UiColor Over(UiColor background)
    {
        var a = A / 255.0;
        byte Mix(byte top, byte under) => (byte)Math.Round(top * a + under * (1 - a));
        return new UiColor(Mix(R, background.R), Mix(G, background.G), Mix(B, background.B));
    }

    /// <summary>Channel by channel product, as the engine's <c>Modulate</c> tints.</summary>
    public UiColor Times(UiColor tint) => new UiColor((byte)(R * tint.R / 255), (byte)(G * tint.G / 255), (byte)(B * tint.B / 255), (byte)(A * tint.A / 255));

    /// <summary>Relative luminance (WCAG 2.1), 0 (black) to 1 (white). Alpha is ignored: draw it <see cref="Over"/> its background first.</summary>
    public double Luminance
    {
        get
        {
            static double Linear(byte channel)
            {
                var c = channel / 255.0;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B);
        }
    }

    /// <summary><c>#rrggbb</c>, or <c>#rrggbbaa</c> when not solid.</summary>
    public override string ToString() => "#" + R.ToString("x2", CultureInfo.InvariantCulture) + G.ToString("x2", CultureInfo.InvariantCulture) + B.ToString("x2", CultureInfo.InvariantCulture)
        + (A == 255 ? string.Empty : A.ToString("x2", CultureInfo.InvariantCulture));

    /// <inheritdoc />
    public bool Equals(UiColor other) => R == other.R && G == other.G && B == other.B && A == other.A;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is UiColor other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => (R << 24) | (G << 16) | (B << 8) | A;
}

/// <summary>Text contrast as WCAG 2.1 computes it (T-1046): the kit's text and background pairs must reach <see cref="Minimum"/>.</summary>
public static class UiContrast
{
    /// <summary>The smallest ratio body text may have (WCAG AA).</summary>
    public const double Minimum = 4.5;

    /// <summary>The contrast ratio of <paramref name="text"/> on <paramref name="background"/>, 1 to 21. A see-through text colour is first drawn over the background.</summary>
    public static double Ratio(UiColor text, UiColor background)
    {
        var a = text.Over(background).Luminance;
        var b = background.Luminance;
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>True when the pair reaches <see cref="Minimum"/>.</summary>
    public static bool Passes(UiColor text, UiColor background) => Ratio(text, background) >= Minimum;
}

/// <summary>One text colour on one background, as the design lists them ("Text contrast (computed)").</summary>
public readonly struct UiTextPair
{
    /// <summary>A pair with the place it is used.</summary>
    public UiTextPair(string where, UiColor text, UiColor background)
    {
        Where = where;
        Text = text;
        Background = background;
    }

    /// <summary>Where the pair is used.</summary>
    public string Where { get; }

    /// <summary>The text colour.</summary>
    public UiColor Text { get; }

    /// <summary>The colour behind it.</summary>
    public UiColor Background { get; }
}

/// <summary>
/// The look of the game's UI in direction A, office stationery (T-1046, design D-1045 "Component kit" sections 4 and 5): colour tokens and type sizes. These are the
/// client's own look-and-feel constants, not game content. The textures of <c>themes/office</c> are drawn in the same colours (<c>tools/themegen</c>, checked by a test).
/// </summary>
public static class UiTokens
{
    /// <summary>Text on paper and cream; outlines of read-outs.</summary>
    public static readonly UiColor Ink = UiColor.Hex("#33263f");

    /// <summary>Outlines; the darkest colour, never black.</summary>
    public static readonly UiColor Plum = UiColor.Hex("#4a3a5c");

    /// <summary>Secondary text, captions.</summary>
    public static readonly UiColor Mute = UiColor.Hex("#665a73");

    /// <summary>Cells, wells, HUD chips: never white.</summary>
    public static readonly UiColor Cream = UiColor.Hex("#fffaf0");

    /// <summary>The panel.</summary>
    public static readonly UiColor Paper = UiColor.Hex("#fbf1dc");

    /// <summary>Title bar and folder tabs.</summary>
    public static readonly UiColor Manila = UiColor.Hex("#f3cf7a");

    /// <summary>A folder tab that is not chosen.</summary>
    public static readonly UiColor TabOff = UiColor.Hex("#e9d6ac");

    /// <summary>The quest tracker note.</summary>
    public static readonly UiColor Sticky = UiColor.Hex("#ffe98a");

    /// <summary>Primary button, EXP, "can learn", refine badge.</summary>
    public static readonly UiColor Sun = UiColor.Hex("#f7bb30");

    /// <summary>Selection ring, announcements, emphasised text on paper.</summary>
    public static readonly UiColor Navy = UiColor.Hex("#3d5288");

    /// <summary>HP fill.</summary>
    public static readonly UiColor Hp = UiColor.Hex("#e2495b");

    /// <summary>SP fill (striped).</summary>
    public static readonly UiColor Sp = UiColor.Hex("#3f8fd0");

    /// <summary>Weight and KPI fill.</summary>
    public static readonly UiColor Mint = UiColor.Hex("#8fe3bf");

    /// <summary>Buff frame, "Max", "Claimed", better than worn.</summary>
    public static readonly UiColor Ok = UiColor.Hex("#17694a");

    /// <summary>Danger button, debuff frame, "Short", worse than worn, count badges.</summary>
    public static readonly UiColor Danger = UiColor.Hex("#c2283a");

    /// <summary>Painted accents in icons.</summary>
    public static readonly UiColor Coral = UiColor.Hex("#ff7f8c");

    /// <summary>Painted accents, party marks.</summary>
    public static readonly UiColor Water = UiColor.Hex("#5fb9ea");

    /// <summary>Binder clip, metal in icons.</summary>
    public static readonly UiColor Steel = UiColor.Hex("#aab4c6");

    /// <summary>Greyed icons.</summary>
    public static readonly UiColor Soot = UiColor.Hex("#7d7990");

    /// <summary>Text of a warning line.</summary>
    public static readonly UiColor WarnText = UiColor.Hex("#8c1a2a");

    /// <summary>Background of a warning line.</summary>
    public static readonly UiColor WarnBack = UiColor.Hex("#ffe3e3");

    /// <summary>Text of a button that is off.</summary>
    public static readonly UiColor OffText = UiColor.Hex("#5d5368");

    /// <summary>Face of a button that is off.</summary>
    public static readonly UiColor OffBack = UiColor.Hex("#ddd5c6");

    /// <summary>The SP cost badge.</summary>
    public static readonly UiColor SpBadge = UiColor.Hex("#2f6fa8");

    /// <summary>The Attack button's face.</summary>
    public static readonly UiColor Attack = UiColor.Hex("#c9324a");

    /// <summary>Text on a dark fill (danger, ok, navy, the SP badge, the Attack button).</summary>
    public static readonly UiColor White = UiColor.Hex("#ffffff");

    /// <summary>The outline of a well.</summary>
    public static readonly UiColor WellLine = UiColor.Hex("#cdbb99");

    /// <summary>The outline of a cell or a row.</summary>
    public static readonly UiColor CellLine = UiColor.Hex("#b9a888");

    /// <summary>Dashed lines: an empty cell, a locked row, a divider.</summary>
    public static readonly UiColor Line = UiColor.Hex("#d9c8a6");

    /// <summary>The dashed outline of a refusal line.</summary>
    public static readonly UiColor RefusalLine = UiColor.Hex("#ffb3b3");

    /// <summary>The veil behind a sheet: ink at 55%.</summary>
    public static readonly UiColor Veil = Ink.WithAlpha(0.55);

    /// <summary>Text drawn straight over the world: cream, with <see cref="Plum"/> on every side.</summary>
    public static readonly UiColor WorldText = Cream;

    /// <summary>Panel title, in dp at 100% (extra bold).</summary>
    public const double TitleDp = 20;

    /// <summary>Panel title on a short screen.</summary>
    public const double TitleShortDp = 17;

    /// <summary>An item or skill name in a detail sheet (extra bold).</summary>
    public const double HeadingDp = 18;

    /// <summary>Button labels, totals, key numbers (extra bold).</summary>
    public const double ButtonDp = 15;

    /// <summary>Body text: names in rows, descriptions (bold).</summary>
    public const double BodyDp = 14;

    /// <summary>The label of a small button, and a tab on a short screen.</summary>
    public const double SmallDp = 13;

    /// <summary>The smallest text: tags, captions, timers, cost badges. Nothing is smaller at 100%.</summary>
    public const double CaptionDp = 12;

    /// <summary>The stepper's number.</summary>
    public const double StepperDp = 18;

    /// <summary>Every text and background pair of the design's contrast table that direction A uses. A test holds each to <see cref="UiContrast.Minimum"/>.</summary>
    public static readonly IReadOnlyList<UiTextPair> TextPairs = new[]
    {
        new UiTextPair("text on the paper panel", Ink, Paper),
        new UiTextPair("text on cream cells and chips", Ink, Cream),
        new UiTextPair("muted text on paper", Mute, Paper),
        new UiTextPair("muted text on cream", Mute, Cream),
        new UiTextPair("title on manila", Ink, Manila),
        new UiTextPair("primary button, 'can learn' tag", Ink, Sun),
        new UiTextPair("announcement band, selection", White, Navy),
        new UiTextPair("danger button, count badge", White, Danger),
        new UiTextPair("'Max', 'Claimed' tags", White, Ok),
        new UiTextPair("more than worn", Ok, Cream),
        new UiTextPair("'Short', less than worn", Danger, Cream),
        new UiTextPair("warning line", WarnText, WarnBack),
        new UiTextPair("off button", OffText, OffBack),
        new UiTextPair("tags, toasts", Cream, Ink),
        new UiTextPair("SP cost badge", White, SpBadge),
        new UiTextPair("Attack button label", White, Attack),
        new UiTextPair("tracker note", Ink, Sticky),
        new UiTextPair("a tab that is not chosen", Ink, TabOff),
        new UiTextPair("emphasised text on paper", Navy, Paper),
        new UiTextPair("emphasised text on cream", Navy, Cream),
        new UiTextPair("more than worn, on paper", Ok, Paper),
        new UiTextPair("less than worn, on paper", Danger, Paper),
    };
}
