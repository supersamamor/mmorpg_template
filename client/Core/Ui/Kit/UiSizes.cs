using System;

namespace Game.Client.Core.Ui.Kit;

/// <summary>A size in dp at 100% UI scale, with its value on a short screen (T-1046, design D-1045 "Sizes at 720p and 100%").</summary>
public readonly struct KitSize
{
    /// <summary>A size that is the same on a short screen.</summary>
    public KitSize(double normal) : this(normal, normal) { }

    /// <summary>A size with its own short-screen value.</summary>
    public KitSize(double normal, double onShort)
    {
        Normal = normal;
        Short = onShort;
    }

    /// <summary>The size on an ordinary screen, in dp.</summary>
    public double Normal { get; }

    /// <summary>The size on a short screen, in dp.</summary>
    public double Short { get; }

    /// <summary>The size for a screen.</summary>
    public double For(bool shortScreen) => shortScreen ? Short : Normal;
}

/// <summary>
/// The sizes of the kit's parts in dp at 100% UI scale (T-1046, design D-1045 "Sizes at 720p and 100%"): px at 720p in the design are dp on a phone. Each has its
/// short-screen value. The kit's controls read them through <see cref="KitMetrics"/>, which applies the UI scale and the touch minimum.
/// </summary>
public static class UiSizes
{
    /// <summary>The panel's width.</summary>
    public static readonly KitSize PanelWidth = new KitSize(1200);

    /// <summary>The panel's height.</summary>
    public static readonly KitSize PanelHeight = new KitSize(656);

    /// <summary>The space the panel leaves at each side of the safe area: 40, or 4 on a short screen (where it fills the safe area).</summary>
    public static readonly KitSize PanelSideMargin = new KitSize(40, 4);

    /// <summary>The space a panel keeps from the safe area's top and bottom.</summary>
    public static readonly KitSize PanelEdge = new KitSize(4);

    /// <summary>The title bar's height.</summary>
    public static readonly KitSize TitleBar = new KitSize(56, 44);

    /// <summary>The padding inside a panel's body.</summary>
    public static readonly KitSize PanelPadding = new KitSize(12, 8);

    /// <summary>The gap between the columns of a panel.</summary>
    public static readonly KitSize PanelGap = new KitSize(12, 8);

    /// <summary>A button's height and smallest width.</summary>
    public static readonly KitSize Button = new KitSize(48);

    /// <summary>The small button's height and smallest width (never under the platform's touch minimum).</summary>
    public static readonly KitSize ButtonSmall = new KitSize(44);

    /// <summary>A button's padding at each side of its label.</summary>
    public static readonly KitSize ButtonPadding = new KitSize(16);

    /// <summary>The small button's side padding.</summary>
    public static readonly KitSize ButtonSmallPadding = new KitSize(10);

    /// <summary>How far a pressed button moves down onto its shadow.</summary>
    public static readonly KitSize ButtonPress = new KitSize(3);

    /// <summary>A folder tab's height.</summary>
    public static readonly KitSize Tab = new KitSize(44);

    /// <summary>The chosen tab's height.</summary>
    public static readonly KitSize TabChosen = new KitSize(50);

    /// <summary>A tab's smallest width.</summary>
    public static readonly KitSize TabMinWidth = new KitSize(64);

    /// <summary>A list row's smallest height.</summary>
    public static readonly KitSize Row = new KitSize(56, 48);

    /// <summary>The icon in a list row.</summary>
    public static readonly KitSize RowIcon = new KitSize(44, 40);

    /// <summary>The gap between the parts of a row.</summary>
    public static readonly KitSize RowGap = new KitSize(10, 8);

    /// <summary>An item cell (never under the touch minimum).</summary>
    public static readonly KitSize Cell = new KitSize(62, 50);

    /// <summary>The icon in an item cell.</summary>
    public static readonly KitSize CellIcon = new KitSize(48, 39);

    /// <summary>The gap between item cells.</summary>
    public static readonly KitSize CellGap = new KitSize(6, 5);

    /// <summary>A shop card's width.</summary>
    public static readonly KitSize ShopCardWidth = new KitSize(228, 196);

    /// <summary>A shop card's height.</summary>
    public static readonly KitSize ShopCardHeight = new KitSize(72, 56);

    /// <summary>The icon in a shop card.</summary>
    public static readonly KitSize ShopCardIcon = new KitSize(56, 40);

    /// <summary>The stepper's minus and plus buttons.</summary>
    public static readonly KitSize StepperButton = new KitSize(48);

    /// <summary>The stepper's value box, wide.</summary>
    public static readonly KitSize StepperValue = new KitSize(64);

    /// <summary>The stepper's Max button.</summary>
    public static readonly KitSize StepperMax = new KitSize(44);

    /// <summary>A skill slot's circle.</summary>
    public static readonly KitSize SkillSlot = new KitSize(60, 50);

    /// <summary>The icon in a skill slot.</summary>
    public static readonly KitSize SkillSlotIcon = new KitSize(46, 38);

    /// <summary>The Attack button.</summary>
    public static readonly KitSize AttackButton = new KitSize(92, 80);

    /// <summary>T-1082: the skill arc's page button (the page's number over a pip per page), beside the outer ring's first slot.</summary>
    public static readonly KitSize SkillPageButton = new KitSize(48, 44);

    /// <summary>A HUD button (Menu, Bag).</summary>
    public static readonly KitSize HudButton = new KitSize(54, 48);

    /// <summary>The HUD's Chat button.</summary>
    public static readonly KitSize HudChatButton = new KitSize(44);

    /// <summary>The ID card's width.</summary>
    public static readonly KitSize IdCardWidth = new KitSize(262, 214);

    /// <summary>The ID card's height.</summary>
    public static readonly KitSize IdCardHeight = new KitSize(88, 68);

    /// <summary>The portrait in the ID card.</summary>
    public static readonly KitSize Portrait = new KitSize(70, 52);

    /// <summary>The job emblem before the name on the ID card (T-1061, design D-1047: 20 px).</summary>
    public static readonly KitSize JobEmblem = new KitSize(20, 16);

    /// <summary>The gap between the job emblem and the name.</summary>
    public static readonly KitSize JobEmblemGap = new KitSize(4, 3);

    /// <summary>A status icon.</summary>
    public static readonly KitSize StatusIcon = new KitSize(30, 26);

    /// <summary>The target frame's width.</summary>
    public static readonly KitSize TargetFrameWidth = new KitSize(280, 220);

    /// <summary>The target frame's height.</summary>
    public static readonly KitSize TargetFrameHeight = new KitSize(44);

    /// <summary>The boss frame's width.</summary>
    public static readonly KitSize BossFrameWidth = new KitSize(520, 300);

    /// <summary>The boss frame's height.</summary>
    public static readonly KitSize BossFrameHeight = new KitSize(84, 62);

    /// <summary>The corner map.</summary>
    public static readonly KitSize Minimap = new KitSize(132, 92);

    /// <summary>The tracker note's width.</summary>
    public static readonly KitSize TrackerWidth = new KitSize(230, 214);

    /// <summary>The tracker note's height.</summary>
    public static readonly KitSize TrackerHeight = new KitSize(60, 44);

    /// <summary>The DTR chip's height (its width is the tracker's).</summary>
    public static readonly KitSize DtrChipHeight = new KitSize(44);

    /// <summary>A party row's width.</summary>
    public static readonly KitSize PartyRowWidth = new KitSize(214);

    /// <summary>A party row's height; on a short screen the block is a 2 x 2 grid this tall.</summary>
    public static readonly KitSize PartyRowHeight = new KitSize(44, 64);

    /// <summary>A message line's smallest height.</summary>
    public static readonly KitSize MessageLine = new KitSize(36);

    /// <summary>A progress bar's height.</summary>
    public static readonly KitSize Bar = new KitSize(14);

    /// <summary>The EXP bar's height.</summary>
    public static readonly KitSize BarExp = new KitSize(8);

    /// <summary>The boss bar's height.</summary>
    public static readonly KitSize BarBoss = new KitSize(22);

    /// <summary>The widest a tooltip sheet gets.</summary>
    public static readonly KitSize TooltipMaxWidth = new KitSize(280);

    /// <summary>A pip.</summary>
    public static readonly KitSize Pip = new KitSize(12);

    /// <summary>A UI glyph beside text.</summary>
    public static readonly KitSize Glyph = new KitSize(20, 18);

    /// <summary>The narrowest a panel column may be before the detail becomes a sheet over the grid.</summary>
    public static readonly KitSize MinColumn = new KitSize(300);
}

/// <summary>Screen rules of the kit (T-1046): what counts as a short screen, and where parts stop growing with the UI scale.</summary>
public static class KitRules
{
    /// <summary>
    /// A safe area lower than this, in dp before the UI scale, is a short screen: every phone in landscape (360 to 430 dp tall) is one, a tablet or the 720p desktop
    /// window is not. The design's short-screen column was drawn for a 390 dp phone.
    /// </summary>
    public const double ShortScreenDp = 480;

    /// <summary>On a short screen the ID card stops growing at this UI scale.</summary>
    public const double IdCardShortCap = 1.25;

    /// <summary>On a short screen the skill arc and the Attack button stop growing at this UI scale.</summary>
    public const double ArcShortCap = 1.2;

    /// <summary>True when a safe area of <paramref name="safeHeightDp"/> (dp, before the UI scale) is a short screen.</summary>
    public static bool IsShort(double safeHeightDp) => safeHeightDp < ShortScreenDp;

    /// <summary>The scale a part is drawn at: the UI scale, but on a short screen no more than the part's <paramref name="shortCap"/>.</summary>
    public static double CappedScale(double uiScale, bool shortScreen, double shortCap) => shortScreen ? Math.Min(uiScale, shortCap) : uiScale;

    /// <summary>
    /// How many columns a panel shows in a body <paramref name="bodyWidthDp"/> wide (dp at the scale it is drawn at): the <paramref name="wanted"/> number while
    /// each stays at least <see cref="UiSizes.MinColumn"/> wide, fewer below that, never under one. With one column the detail becomes a sheet over the grid.
    /// </summary>
    public static int Columns(double bodyWidthDp, int wanted) => Math.Max(1, Math.Min(wanted, (int)Math.Floor(bodyWidthDp / UiSizes.MinColumn.Normal)));

    /// <summary>
    /// The panel's rectangle inside a safe area of the given size, in dp at the scale the panel is drawn at: 1200 x 656 centred with at least 40 at the sides, or on a
    /// short screen the safe area less 4 on every side. Returned as offsets from the safe area's top left.
    /// </summary>
    public static (double X, double Y, double Width, double Height) PanelRect(double safeWidthDp, double safeHeightDp, bool shortScreen)
    {
        var side = UiSizes.PanelSideMargin.For(shortScreen);
        var edge = UiSizes.PanelEdge.For(shortScreen);
        var width = shortScreen ? safeWidthDp - 2 * side : Math.Min(UiSizes.PanelWidth.Normal, safeWidthDp - 2 * side);
        var height = shortScreen ? safeHeightDp - 2 * edge : Math.Min(UiSizes.PanelHeight.Normal, safeHeightDp - 2 * edge);
        width = Math.Max(0, width);
        height = Math.Max(0, height);
        return ((safeWidthDp - width) / 2, (safeHeightDp - height) / 2, width, height);
    }
}

/// <summary>
/// What a kit control needs to size itself (T-1046): canvas units per dp, the UI scale, the platform (for the touch minimum) and whether the screen is short. Built
/// from the HUD's <see cref="ScreenMetrics"/> on every layout and handed to each control's <c>ApplyScale</c>.
/// </summary>
public readonly struct KitMetrics
{
    /// <summary>Metrics from plain numbers.</summary>
    public KitMetrics(double unitsPerDp, double scale, UiPlatform platform, bool shortScreen, double safeWidth, double safeHeight)
    {
        UnitsPerDp = unitsPerDp > 0 ? unitsPerDp : 1;
        Scale = scale > 0 ? scale : 1;
        Platform = platform;
        Short = shortScreen;
        SafeWidth = safeWidth;
        SafeHeight = safeHeight;
    }

    /// <summary>Metrics for a screen at a UI scale.</summary>
    public static KitMetrics From(ScreenMetrics screen, double scale)
    {
        var safe = screen.Safe;
        return new KitMetrics(screen.UnitsPerDp, scale, screen.Platform, KitRules.IsShort(screen.SafeHeightDp), safe.Width, safe.Height);
    }

    /// <summary>Metrics for a desktop canvas at 100%, for a control used before the first layout.</summary>
    public static KitMetrics Default => new KitMetrics(1, 1, UiPlatform.Desktop, false, 1280, 720);

    /// <summary>Canvas units in one dp.</summary>
    public double UnitsPerDp { get; }

    /// <summary>The UI scale.</summary>
    public double Scale { get; }

    /// <summary>The device family.</summary>
    public UiPlatform Platform { get; }

    /// <summary>True on a short screen (<see cref="KitRules.IsShort"/>).</summary>
    public bool Short { get; }

    /// <summary>The safe area's width, in canvas units.</summary>
    public double SafeWidth { get; }

    /// <summary>The safe area's height, in canvas units.</summary>
    public double SafeHeight { get; }

    /// <summary>The same metrics at another UI scale (a part with a cap: <see cref="Capped"/>).</summary>
    public KitMetrics WithScale(double scale) => new KitMetrics(UnitsPerDp, scale, Platform, Short, SafeWidth, SafeHeight);

    /// <summary>The same metrics with the scale capped on a short screen (<see cref="KitRules.CappedScale"/>): the ID card passes 1.25, the arc 1.2.</summary>
    public KitMetrics Capped(double shortCap) => WithScale(KitRules.CappedScale(Scale, Short, shortCap));

    /// <summary>Canvas units for <paramref name="dp"/> at the UI scale.</summary>
    public double Px(double dp) => dp * Scale * UnitsPerDp;

    /// <summary>Canvas units for a size of the table, on this screen, at the UI scale.</summary>
    public double Px(KitSize size) => Px(size.For(Short));

    /// <summary>Canvas units for a touch target that should be <paramref name="dp"/>: scaled, never under the platform's minimum.</summary>
    public double Target(double dp) => TouchTargetRules.TargetDp(Platform, dp, Scale) * UnitsPerDp;

    /// <summary>Canvas units for a touch target of the table, on this screen.</summary>
    public double Target(KitSize size) => Target(size.For(Short));

    /// <summary>A font size in whole canvas units for <paramref name="dp"/> at the UI scale, never under 8.</summary>
    public int Font(double dp) => Math.Max(8, (int)Math.Round(Px(dp)));

    /// <summary>True when every number is equal: a control lays out again only when this is false.</summary>
    public bool Same(KitMetrics other) =>
        Math.Abs(UnitsPerDp - other.UnitsPerDp) < 1e-9 && Math.Abs(Scale - other.Scale) < 1e-9 && Platform == other.Platform && Short == other.Short &&
        Math.Abs(SafeWidth - other.SafeWidth) < 1e-6 && Math.Abs(SafeHeight - other.SafeHeight) < 1e-6;
}
