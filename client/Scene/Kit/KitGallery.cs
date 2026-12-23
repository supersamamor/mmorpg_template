using Game.Client.Core;
using Game.Client.Core.Ui.Kit;
using Godot;

namespace Game.Client.Scene.Kit;

/// <summary>
/// Every control of the kit in its states, filled with the longest words (T-1046): the layout check's view of the kit (<c>run-e2e.ps1 -Run ui</c> lays it out on
/// every screen shape and UI scale and wants nothing cut off or under the touch minimum), and the picture a reviewer compares with the design. Never shown to a
/// player; built on first use, so a game costs nothing for it.
/// </summary>
public sealed class KitGallery
{
    private readonly PanelFrame _frame = new(UiText.KitSample.Title, UiKeys.Glyphs.Bag) { Visible = false, Name = "KitGallery" };
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, Name = "KitGalleryScroll" };
    private readonly GridContainer _columns = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _left = Kit.Column();
    private readonly VBoxContainer _right = Kit.Column();
    private readonly KitTabBar _tabs = new() { Name = "KitGalleryTabs" };
    private readonly HFlowContainer _buttons = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly HFlowContainer _cells = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly HFlowContainer _parts = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly HFlowContainer _icons = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly HFlowContainer _chips = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly GridContainer _bars = new() { Columns = 3, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly List<ListRow> _rows = new();
    private readonly List<ItemCell> _cellList = new();
    private readonly List<Control> _touchable = new();
    private readonly Stepper _stepper = new() { Name = "KitGalleryStepper" };
    private readonly DetailSheet _detail = new() { Name = "KitGalleryDetail" };
    private readonly ConfirmSheet _confirm = new() { Name = "KitGalleryConfirm" };
    private readonly TooltipSheet _tooltip = new() { Name = "KitGalleryTooltip" };
    private readonly KitButton _off = new(UiText.KitSample.Off, ButtonKind.Primary) { Name = "KitGalleryOff" };
    private readonly Control _captionRoom = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private KitMetrics _metrics = UiSkin.Current.Metrics;

    /// <summary>Builds the gallery (hidden) under the HUD's safe-area root; what it makes touchable goes into <paramref name="interactive"/>.</summary>
    public KitGallery(Control parent, List<Control> interactive)
    {
        parent.AddChild(_frame);
        _frame.Body.AddChild(_scroll);
        _scroll.AddChild(_columns);
        _left.SizeFlagsHorizontal = _right.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _columns.AddChild(_left);
        _columns.AddChild(_right);
        _frame.HeaderSlot.AddChild(new KitButton(UiText.KitSample.Header, ButtonKind.Secondary, ButtonSize.Small));
        _frame.CloseRequested += Close;

        // Left: tabs, buttons, rows, cells, the small parts.
        _tabs.SetTabs(UiText.KitSample.Tabs);
        _tabs.Chosen += _tabs.Select;
        _left.AddChild(_tabs);
        _left.AddChild(new SectionHeading(UiText.KitSample.Buttons));
        _buttons.AddChild(new KitButton(UiText.KitSample.Primary, ButtonKind.Primary));
        _buttons.AddChild(new KitButton(UiText.KitSample.Secondary));
        _buttons.AddChild(new KitButton(UiText.KitSample.Danger, ButtonKind.Danger, ButtonSize.Normal, UiKeys.Glyphs.Trash));
        _off.SetOff(true, UiText.KitSample.OffReason);
        _buttons.AddChild(_off);
        _buttons.AddChild(new KitButton(UiText.KitSample.Small, ButtonKind.Secondary, ButtonSize.Small));
        _buttons.AddChild(new KitButton(UiText.Close, ButtonKind.Secondary, ButtonSize.Icon, UiKeys.Glyphs.X));
        _left.AddChild(_buttons);
        _left.AddChild(_off.ReasonLabel);
        _left.AddChild(new SectionHeading(UiText.KitSample.Rows));
        for (var i = 0; i < 3; i++)
        {
            var row = new ListRow();
            _rows.Add(row);
            _left.AddChild(row);
        }
        _left.AddChild(new SectionHeading(UiText.KitSample.Cells));
        for (var i = 0; i < 9; i++)
        {
            var cell = new ItemCell();
            _cellList.Add(cell);
            _cells.AddChild(cell);
        }
        _left.AddChild(_cells);
        _left.AddChild(_captionRoom);   // the words under the last row of cells hang below it
        _left.AddChild(new SectionHeading(UiText.KitSample.Parts));
        _left.AddChild(_stepper);
        var coins = new CoinAmount();
        coins.Set(12_345_678);
        var owed = new CoinAmount();
        owed.Set(1_480, isShort: true);
        _parts.AddChild(coins);
        _parts.AddChild(owed);
        _parts.AddChild(new Pips(5, 3));
        _parts.AddChild(new Tag(UiText.KitSample.TagDark));
        _parts.AddChild(new Tag(UiText.KitSample.TagMax, TagKind.Ok));
        _parts.AddChild(new Tag(UiText.KitSample.TagShort, TagKind.Danger));
        _parts.AddChild(new Tag(UiText.KitSample.TagCanLearn, TagKind.Sun));
        _parts.AddChild(new Tag(UiText.KitSample.TagPlain, TagKind.Outlined));
        _parts.AddChild(new Stamp(UiText.KitSample.StampBoss, UiTokens.Danger));
        _parts.AddChild(new Stamp(UiText.KitSample.StampPhase, UiTokens.Navy));
        _left.AddChild(_parts);
        _left.AddChild(new SectionHeading(UiText.KitSample.Icons));
        _left.AddChild(_icons);

        // Right: bars, messages, surfaces, the detail sheet.
        _right.AddChild(new SectionHeading(UiText.KitSample.Bars));
        var kinds = Enum.GetValues<BarKind>();
        for (var i = 0; i < kinds.Length; i++)
        {
            var bar = new KitBar(kinds[i]);
            bar.Set(i == 0 ? 71 : 30 + 8 * i, 100);
            if (kinds[i] == BarKind.Kpi) bar.SetTicks(new[] { 0.25, 0.5, 0.75 });
            _bars.AddChild(Kit.Text(KitStyle.Caption, UiText.KitSample.BarLabels[i]));
            _bars.AddChild(bar);
            _bars.AddChild(Kit.Text(KitStyle.Caption, UiText.KitSample.BarValues[i]));
        }
        _right.AddChild(_bars);
        _right.AddChild(new SectionHeading(UiText.KitSample.Messages));
        _right.AddChild(new MessageLine(MessageKind.Toast, UiText.KitSample.Toast));
        _right.AddChild(new MessageLine(MessageKind.Refusal, UiText.KitSample.Refusal));
        _right.AddChild(new MessageLine(MessageKind.Announcement, UiText.LongestAnnouncement));
        _right.AddChild(new SectionHeading(UiText.KitSample.Surfaces));
        var well = new Well();
        well.AddChild(Kit.Text(KitStyle.Body, UiText.KitSample.WellText, wrap: true));
        _right.AddChild(well);
        var chip = new Chip();
        chip.AddChild(Kit.Text(KitStyle.BodyBold, UiText.KitSample.ChipText));
        var chipOff = new Chip(dashed: true);
        chipOff.AddChild(Kit.Text(KitStyle.Muted, UiText.KitSample.ChipOff));
        var note = new PanelContainer { ThemeTypeVariation = KitStyle.Note, MouseFilter = Control.MouseFilterEnum.Ignore };
        UiSkin.OnPaper(note);
        note.AddChild(Kit.Text(KitStyle.BodyBold, UiText.KitSample.TagCanLearn));
        _chips.AddChild(chip);
        _chips.AddChild(chipOff);
        _chips.AddChild(note);
        _right.AddChild(_chips);
        _right.AddChild(new WarnLine(UiText.KitSample.Warning));
        _right.AddChild(new SectionHeading(UiText.KitSample.Detail));
        _detail.Actions.AddChild(new KitButton(UiText.KitSample.Secondary));
        _detail.Actions.AddChild(new KitButton(UiText.KitSample.Primary, ButtonKind.Primary));
        _detail.Marks.AddChild(new Tag(UiText.KitSample.TagPlain, TagKind.Outlined));
        _detail.Marks.AddChild(new Pips(5, 2));
        _right.AddChild(_detail);

        // The sheets open over the panel.
        parent.AddChild(_confirm);
        parent.AddChild(_tooltip);
        _confirm.Visible = false;

        Collect(_frame);
        Collect(_confirm);
        _touchable.Add(_frame.Surface);
        _touchable.Add(_confirm);
        _touchable.Add(_tooltip);
        interactive.AddRange(_touchable);
    }

    private void Collect(Node node)
    {
        if (node is Button or ScrollContainer) _touchable.Add((Control)node);
        var count = node.GetChildCount(true);
        for (var i = 0; i < count; i++) Collect(node.GetChild(i, true));
    }

    /// <summary>True while the gallery is shown.</summary>
    public bool Open => _frame.Visible;

    /// <summary>The panel frame (for the scripted run).</summary>
    public PanelFrame Frame => _frame;

    /// <summary>The stepper (for the scripted run).</summary>
    public Stepper Stepper => _stepper;

    /// <summary>The tab bar (for the scripted run).</summary>
    public KitTabBar Tabs => _tabs;

    /// <summary>The confirmation (for the scripted run).</summary>
    public ConfirmSheet Confirm => _confirm;

    /// <summary>The tooltip (for the scripted run).</summary>
    public TooltipSheet Tooltip => _tooltip;

    /// <summary>The item cells (for the scripted run).</summary>
    public IReadOnlyList<ItemCell> Cells => _cellList;

    /// <summary>The gallery's top nodes under its parent: freeing them frees the gallery.</summary>
    public IReadOnlyList<Node> Nodes => new Node[] { _frame, _confirm, _tooltip };

    /// <summary>How many controls the gallery holds (for the scripted run's cost line).</summary>
    public int NodeCount => Count(_frame) + Count(_confirm) + Count(_tooltip);

    private static int Count(Node node)
    {
        var total = 1;
        var count = node.GetChildCount(true);
        for (var i = 0; i < count; i++) total += Count(node.GetChild(i, true));
        return total;
    }

    /// <summary>
    /// Shows the gallery with <paramref name="longName"/> as every name. With <paramref name="sheets"/> the confirmation and the tooltip are open over it, as the
    /// layout check wants them; without, the picture shows the panel alone.
    /// </summary>
    public void ShowSamples(string longName, bool sheets)
    {
        _rows[0].Set(null, longName, UiText.Grouped(1_480));
        _rows[0].SetTags((UiText.KitSample.TagDark, TagKind.Dark));
        _rows[1].Set(string.Empty, longName, UiText.Grouped(12_345_678));
        _rows[1].SetTags((UiText.KitSample.TagCanLearn, TagKind.Sun), (UiText.KitSample.TagMax, TagKind.Ok));
        _rows[1].State = RowState.Selected;
        _rows[2].Set(string.Empty, longName);
        _rows[2].SetTags((UiText.KitSample.TagLocked, TagKind.Dark), (UiText.KitSample.TagShort, TagKind.Danger));
        _rows[2].State = RowState.Locked;

        var name = longName;
        _cellList[0].Set(new ItemCellView { Name = name, Count = 1 });
        _cellList[1].Set(new ItemCellView { Name = name, Count = 12 });
        _cellList[2].Set(new ItemCellView { Name = name, Count = 1, Refine = 4 });
        _cellList[3].Set(new ItemCellView { Name = name, Count = 1, Worn = true });
        _cellList[4].Set(new ItemCellView { Name = name, Count = 14, Selected = true });
        _cellList[5].Set(new ItemCellView { Name = name, Count = 1, NoTrade = true });
        _cellList[6].Set(new ItemCellView { Name = name, Count = 5, Unusable = true, Caption = UiText.KitSample.NotBought });
        _cellList[7].Set(new ItemCellView { Name = name, Count = 99_999, Refine = 10, NoTrade = true, Selected = true, Unusable = true, Caption = UiText.KitSample.SoldOut });
        _cellList[8].Set(new ItemCellView { Empty = true });

        _stepper.SetMax(99_999);
        _stepper.SetValue(5);
        if (_icons.GetChildCount() == 0)
        {
            var lettered = new UiIcon(UiSizes.CellIcon.Normal) { Framed = true };
            lettered.SetIcon(string.Empty, longName);
            var grey = new UiIcon(UiSizes.CellIcon.Normal) { Framed = true, Greyed = true };
            grey.SetIcon(string.Empty, longName);
            _icons.AddChild(lettered);
            _icons.AddChild(grey);
            foreach (var glyph in UiKeys.GlyphNames) _icons.AddChild(new UiGlyph(UiKeys.Glyph(glyph), UiTokens.Ink, 22));
            UiSkin.ApplyScale(_icons, _metrics);
        }

        _detail.SetHeader(string.Empty, longName, UiText.KitSample.DetailKind);
        _detail.SetText(UiText.KitSample.DetailText);
        var facts = new List<KitFact>();
        for (var i = 0; i < UiText.KitSample.FactKeys.Length; i++) facts.Add(new KitFact(UiText.KitSample.FactKeys[i], UiText.KitSample.FactValues[i]));
        _detail.SetFacts(facts);
        _detail.SetComparisons(new[]
        {
            new KitComparison(UiText.KitSample.FactKeys[0], UiText.Grouped(1_480), CompareKind.Better, UiText.KitSample.MoreThanWorn),
            new KitComparison(UiText.KitSample.FactKeys[1], UiText.Grouped(120), CompareKind.Worse, UiText.KitSample.LessThanWorn),
            new KitComparison(UiText.KitSample.FactKeys[2], UiText.Grouped(12_345_678), CompareKind.Same, UiText.KitSample.SameAsWorn),
        });

        _frame.Visible = true;
        if (sheets)
        {
            _confirm.Ask(UiText.KitSample.Drop(longName), UiText.KitSample.Consequence, UiText.KitSample.Keep, UiText.KitSample.Danger, UiKeys.Glyphs.Trash);
            _tooltip.ShowAt(_tooltip.Size, longName, UiText.KitSample.TooltipKind, UiText.KitSample.TooltipText);
        }
        else
        {
            _confirm.Close();
            _tooltip.Close();
        }
    }

    /// <summary>Hides the gallery and its sheets.</summary>
    public void Close()
    {
        _frame.Visible = false;
        _confirm.Close();
        _tooltip.Close();
    }

    /// <summary>Lays the gallery out for a screen and UI scale, inside its parent (the safe-area root).</summary>
    public void ApplyMetrics(KitMetrics metrics)
    {
        _metrics = metrics;
        int Px(double dp) => Mathf.RoundToInt((float)metrics.Px(dp));
        // Two columns while each stays at least 300 dp wide; one below that (the design's rule for every panel). The content first, the frame's place last.
        var bodyDp = metrics.SafeWidth / metrics.Px(1) - 2 * UiSizes.PanelSideMargin.For(metrics.Short) - 2 * UiSizes.PanelPadding.For(metrics.Short) - 16;
        _columns.Columns = KitRules.Columns(bodyDp, 2);
        UiSkin.ApplyScale(_frame, metrics);
        UiSkin.ApplyScale(_confirm, metrics);
        UiSkin.ApplyScale(_tooltip, metrics);
        _columns.AddThemeConstantOverride("h_separation", Px(UiSizes.PanelGap.For(metrics.Short)));
        _columns.AddThemeConstantOverride("v_separation", Px(8));
        foreach (var column in new[] { _left, _right }) column.AddThemeConstantOverride("separation", Px(8));
        foreach (var flow in new[] { _buttons, _parts, _icons, _chips })
        {
            flow.AddThemeConstantOverride("h_separation", Px(8));
            flow.AddThemeConstantOverride("v_separation", Px(8));
        }
        _cells.AddThemeConstantOverride("h_separation", Px(UiSizes.CellGap.For(metrics.Short)));
        _cells.AddThemeConstantOverride("v_separation", Px(ItemCell.CaptionRoomDp + 2));
        _bars.AddThemeConstantOverride("h_separation", Px(8));
        _bars.AddThemeConstantOverride("v_separation", Px(4));
        _captionRoom.CustomMinimumSize = new Vector2(0, (float)metrics.Px(ItemCell.CaptionRoomDp));
        _detail.CustomMinimumSize = new Vector2(0, (float)metrics.Px(260));
        _frame.Fit(metrics, Vector2.Zero);
    }
}
