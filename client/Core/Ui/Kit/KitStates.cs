using System;
using System.Collections.Generic;

namespace Game.Client.Core.Ui.Kit;

/// <summary>What a kit button is for (T-1046). One primary per view; a danger button always has a glyph and words.</summary>
public enum ButtonKind
{
    /// <summary>An ordinary action: cream.</summary>
    Secondary,

    /// <summary>The view's main action: sun yellow.</summary>
    Primary,

    /// <summary>An action that loses something: red, with a glyph and words.</summary>
    Danger,
}

/// <summary>A kit button's size.</summary>
public enum ButtonSize
{
    /// <summary>48 dp high, 16 dp side padding, 15 dp label.</summary>
    Normal,

    /// <summary>44 dp high (never under the touch minimum), 10 dp side padding, 13 dp label.</summary>
    Small,

    /// <summary>A square 48 dp button holding one glyph.</summary>
    Icon,
}

/// <summary>Which bar a <c>KitBar</c> draws. Fills differ by pattern as well as colour, and every bar has its label and value in words (the caller's).</summary>
public enum BarKind
{
    /// <summary>HP: red.</summary>
    Hp,

    /// <summary>SP: blue, striped.</summary>
    Sp,

    /// <summary>EXP: yellow, 8 dp high.</summary>
    Exp,

    /// <summary>Weight: mint.</summary>
    Weight,

    /// <summary>Weight while heavy: yellow, striped.</summary>
    Heavy,

    /// <summary>KPI: mint, with ticks at the caller's marks.</summary>
    Kpi,

    /// <summary>A cast: yellow.</summary>
    Cast,

    /// <summary>A boss's HP: red, 22 dp high.</summary>
    Boss,
}

/// <summary>What a message line says.</summary>
public enum MessageKind
{
    /// <summary>Something happened: solid outline and a tick.</summary>
    Toast,

    /// <summary>Something was refused: dashed outline and a warning sign.</summary>
    Refusal,

    /// <summary>The server's announcement: a navy band.</summary>
    Announcement,
}

/// <summary>A tag's look. The tag's words carry the meaning; the colour only repeats it.</summary>
public enum TagKind
{
    /// <summary>Ink: a plain fact.</summary>
    Dark,

    /// <summary>Green: done, claimed, at its maximum.</summary>
    Ok,

    /// <summary>Red: short, missing.</summary>
    Danger,

    /// <summary>Yellow: can be done now.</summary>
    Sun,

    /// <summary>An outline only.</summary>
    Outlined,
}

/// <summary>A list row's state.</summary>
public enum RowState
{
    /// <summary>An ordinary row.</summary>
    Normal,

    /// <summary>The chosen row.</summary>
    Selected,

    /// <summary>A row that cannot be used yet.</summary>
    Locked,
}

/// <summary>A skill slot's state on the HUD. Each state other than <see cref="Ready"/> shows words or a shape, never a colour alone.</summary>
public enum SlotState
{
    /// <summary>Can be used now.</summary>
    Ready,

    /// <summary>On cooldown: a sweep and the seconds left.</summary>
    Cooldown,

    /// <summary>Not enough SP: the cost badge turns dashed.</summary>
    NoSp,

    /// <summary>The target is out of range: a label above.</summary>
    TooFar,

    /// <summary>Needs a target first: a label above.</summary>
    NeedsTarget,

    /// <summary>Chosen, waiting for the player to tap a target: a dashed ring.</summary>
    Waiting,

    /// <summary>Nothing in the slot: a dashed circle.</summary>
    Empty,
}

/// <summary>How a number compares with what is worn, for a detail sheet's comparison line.</summary>
public enum CompareKind
{
    /// <summary>The same.</summary>
    Same,

    /// <summary>More than worn: an up arrow, green, and words.</summary>
    Better,

    /// <summary>Less than worn: a down arrow, red, and words.</summary>
    Worse,
}

/// <summary>A mark a control draws for a state, other than a colour: a shape, a glyph or words. A test checks every state has one.</summary>
public enum KitMark
{
    /// <summary>A ring around the control.</summary>
    Ring,

    /// <summary>A tick in a dot at the corner.</summary>
    Tick,

    /// <summary>A dashed outline in place of the solid one.</summary>
    DashedFrame,

    /// <summary>The padlock glyph.</summary>
    LockGlyph,

    /// <summary>The cannot-trade glyph.</summary>
    NoTradeGlyph,

    /// <summary>The count, as a number.</summary>
    CountNumber,

    /// <summary>The refine level, as "+n".</summary>
    RefineNumber,

    /// <summary>The word for "worn".</summary>
    WornWord,

    /// <summary>Words under the control saying why it cannot be used.</summary>
    CaptionWords,

    /// <summary>A greyed icon. Colour only: never the only mark of a state.</summary>
    GreyIcon,

    /// <summary>A label above the control.</summary>
    StateWords,

    /// <summary>A sweep over the control with the seconds left as a number.</summary>
    SweepAndSeconds,

    /// <summary>An arrow glyph, up or down.</summary>
    ArrowGlyph,
}

/// <summary>What an item cell shows (T-1046). The caller fills it from its own view model; the cell draws it and nothing else.</summary>
public struct ItemCellView : IEquatable<ItemCellView>
{
    /// <summary>The icon's asset key (<c>icon.*</c>), or null.</summary>
    public string? IconKey;

    /// <summary>The name, for the first-letter fallback when the key has no picture.</summary>
    public string? Name;

    /// <summary>How many; a count above 1 is shown at the bottom right.</summary>
    public int Count;

    /// <summary>The refine level; above 0 it is shown at the top left as "+n".</summary>
    public int Refine;

    /// <summary>Worn now: the word at the bottom left.</summary>
    public bool Worn;

    /// <summary>Cannot be traded: the glyph at the top right.</summary>
    public bool NoTrade;

    /// <summary>The chosen cell: a ring and a tick.</summary>
    public bool Selected;

    /// <summary>Cannot be used here: a grey icon, and <see cref="Caption"/> under the cell says why.</summary>
    public bool Unusable;

    /// <summary>The words under an unusable cell.</summary>
    public string? Caption;

    /// <summary>An empty cell: dashed, nothing else.</summary>
    public bool Empty;

    /// <inheritdoc />
    public bool Equals(ItemCellView other) =>
        IconKey == other.IconKey && Name == other.Name && Count == other.Count && Refine == other.Refine && Worn == other.Worn && NoTrade == other.NoTrade &&
        Selected == other.Selected && Unusable == other.Unusable && Caption == other.Caption && Empty == other.Empty;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ItemCellView other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => (IconKey, Name, Count, Refine, Worn, NoTrade, Selected, Unusable, Caption, Empty).GetHashCode();
}

/// <summary>The marks each state is drawn with (T-1046). The kit's controls draw exactly these, so the rule "never colour alone" is one table a test can read.</summary>
public static class KitMarks
{
    /// <summary>True for a mark that is a shape, a glyph or words: something a player who cannot tell the colours apart still sees.</summary>
    public static bool IsNotColourOnly(KitMark mark) => mark != KitMark.GreyIcon;

    /// <summary>The marks of an item cell. An empty cell shows only its dashed frame.</summary>
    public static IReadOnlyList<KitMark> Of(ItemCellView cell)
    {
        var marks = new List<KitMark>();
        if (cell.Empty)
        {
            marks.Add(KitMark.DashedFrame);
            return marks;
        }
        if (cell.Count > 1) marks.Add(KitMark.CountNumber);
        if (cell.Refine > 0) marks.Add(KitMark.RefineNumber);
        if (cell.Worn) marks.Add(KitMark.WornWord);
        if (cell.NoTrade) marks.Add(KitMark.NoTradeGlyph);
        if (cell.Selected)
        {
            marks.Add(KitMark.Ring);
            marks.Add(KitMark.Tick);
        }
        if (cell.Unusable)
        {
            marks.Add(KitMark.GreyIcon);
            marks.Add(KitMark.CaptionWords);
        }
        return marks;
    }

    /// <summary>The marks of a list row.</summary>
    public static IReadOnlyList<KitMark> Of(RowState state) => state switch
    {
        RowState.Selected => new[] { KitMark.Ring },
        RowState.Locked => new[] { KitMark.DashedFrame, KitMark.LockGlyph, KitMark.GreyIcon },
        _ => Array.Empty<KitMark>(),
    };

    /// <summary>The marks of a skill slot.</summary>
    public static IReadOnlyList<KitMark> Of(SlotState state) => state switch
    {
        SlotState.Cooldown => new[] { KitMark.SweepAndSeconds, KitMark.GreyIcon },
        SlotState.NoSp => new[] { KitMark.DashedFrame, KitMark.GreyIcon },
        SlotState.TooFar => new[] { KitMark.StateWords, KitMark.GreyIcon },
        SlotState.NeedsTarget => new[] { KitMark.StateWords },
        SlotState.Waiting => new[] { KitMark.Ring },
        SlotState.Empty => new[] { KitMark.DashedFrame },
        _ => Array.Empty<KitMark>(),
    };

    /// <summary>The marks of a comparison line: an arrow and the caller's words ("more than worn").</summary>
    public static IReadOnlyList<KitMark> Of(CompareKind kind) => kind == CompareKind.Same ? Array.Empty<KitMark>() : new[] { KitMark.ArrowGlyph, KitMark.StateWords };

    /// <summary>The glyph of a message line: a tick for a toast, a warning sign for a refusal, none on an announcement's band.</summary>
    public static string? GlyphOf(MessageKind kind) => kind switch
    {
        MessageKind.Toast => UiKeys.Glyphs.Check,
        MessageKind.Refusal => UiKeys.Glyphs.Warn,
        _ => null,
    };

    /// <summary>The frame of a message line.</summary>
    public static string FrameOf(MessageKind kind) => kind switch
    {
        MessageKind.Refusal => UiKeys.ToastDashed,
        MessageKind.Announcement => UiKeys.ToastBand,
        _ => UiKeys.ToastSolid,
    };

    /// <summary>The fill of a bar.</summary>
    public static string FillOf(BarKind kind) => kind switch
    {
        BarKind.Hp => UiKeys.BarHp,
        BarKind.Sp => UiKeys.BarSp,
        BarKind.Exp => UiKeys.BarExp,
        BarKind.Weight => UiKeys.BarWeight,
        BarKind.Heavy => UiKeys.BarHeavy,
        BarKind.Kpi => UiKeys.BarKpi,
        BarKind.Cast => UiKeys.BarCast,
        _ => UiKeys.BarBoss,
    };

    /// <summary>A bar's height in dp at 100%.</summary>
    public static double HeightOf(BarKind kind) => kind == BarKind.Exp ? UiSizes.BarExp.Normal : kind == BarKind.Boss ? UiSizes.BarBoss.Normal : UiSizes.Bar.Normal;

    /// <summary>The colour a bar's fill has where the theme has no picture for it.</summary>
    public static UiColor ColourOf(BarKind kind) => kind switch
    {
        BarKind.Hp or BarKind.Boss => UiTokens.Hp,
        BarKind.Sp => UiTokens.Sp,
        BarKind.Weight or BarKind.Kpi => UiTokens.Mint,
        _ => UiTokens.Sun,
    };

    /// <summary>A tag's fill and text colours. An outlined tag has no fill: its text and outline are ink.</summary>
    public static (UiColor? Fill, UiColor Text) ColoursOf(TagKind kind) => kind switch
    {
        TagKind.Ok => (UiTokens.Ok, UiTokens.White),
        TagKind.Danger => (UiTokens.Danger, UiTokens.White),
        TagKind.Sun => (UiTokens.Sun, UiTokens.Ink),
        TagKind.Outlined => (null, UiTokens.Ink),
        _ => (UiTokens.Ink, UiTokens.Cream),
    };

    /// <summary>The face and label colours of a button.</summary>
    public static (UiColor Face, UiColor Text) ColoursOf(ButtonKind kind) => kind switch
    {
        ButtonKind.Primary => (UiTokens.Sun, UiTokens.Ink),
        ButtonKind.Danger => (UiTokens.Danger, UiTokens.White),
        _ => (UiTokens.Cream, UiTokens.Ink),
    };

    /// <summary>The fraction of a bar that is filled: <paramref name="value"/> of <paramref name="max"/>, 0 to 1; an empty or broken maximum gives 0.</summary>
    public static double Fraction(double value, double max) => max > 0 && !double.IsNaN(value) ? Math.Max(0, Math.Min(1, value / max)) : 0;
}

/// <summary>
/// The stepper's numbers (T-1046): a value between 1 and the most allowed. Minus and plus stop at the ends; Max jumps to the most allowed. Pure, so the rule is
/// tested without a screen; the control only draws it. A maximum under 1 leaves nothing to choose: the value stays at <see cref="Min"/> and every button is off.
/// </summary>
public sealed class StepperModel
{
    /// <summary>The smallest value.</summary>
    public const int Min = 1;

    /// <summary>A stepper at 1 with the given maximum.</summary>
    public StepperModel(int max = Min)
    {
        Max = Math.Max(0, max);
        Value = Min;
    }

    /// <summary>The value now.</summary>
    public int Value { get; private set; }

    /// <summary>The most allowed; under <see cref="Min"/> when nothing can be chosen.</summary>
    public int Max { get; private set; }

    /// <summary>True when minus would change the value.</summary>
    public bool CanMinus => Value > Min;

    /// <summary>True when plus would change the value.</summary>
    public bool CanPlus => Value < Max;

    /// <summary>True when Max would change the value.</summary>
    public bool CanMax => Value < Max;

    /// <summary>One less. True when the value changed.</summary>
    public bool Minus() => Set(Value - 1);

    /// <summary>One more. True when the value changed.</summary>
    public bool Plus() => Set(Value + 1);

    /// <summary>The most allowed. True when the value changed.</summary>
    public bool ToMax() => Set(Max);

    /// <summary>Sets the value, held between <see cref="Min"/> and <see cref="Max"/>. True when the value changed.</summary>
    public bool Set(int value)
    {
        var held = Math.Max(Min, Math.Min(Math.Max(Min, Max), value));
        if (held == Value) return false;
        Value = held;
        return true;
    }

    /// <summary>Changes the most allowed (the stock moved, the purse changed) and holds the value inside it. True when the value changed.</summary>
    public bool SetMax(int max)
    {
        Max = Math.Max(0, max);
        return Set(Value);
    }
}
