using Game.Client.Core;
using Game.Client.Core.Ui.Kit;
using Godot;

namespace Game.Client.Scene.Kit;

/// <summary>
/// The frame of every redrawn panel (T-1046): paper with a plum outline and a hard shadow, a manila title bar with a glyph, the title, a slot for header buttons
/// and Close, a binder clip over the top edge, and a padded body. At 720p it is 1200 x 656 with 40 at the sides; on a short screen it fills the safe area less 4
/// and the title bar is 44 high (<see cref="Fit"/>). The title bar and what the caller pins never scroll: a panel scrolls inside its body.
/// The binder clip hangs above the panel's top edge, so it is drawn only where there is room above the panel inside the safe area (never on a short screen).
/// </summary>
public partial class PanelFrame : Control, IKitControl
{
    private readonly PanelContainer _frame = new() { MouseFilter = MouseFilterEnum.Stop };
    private readonly VBoxContainer _column = Kit.Column();
    private readonly PanelContainer _bar = new() { ThemeTypeVariation = KitStyle.TitleBar, MouseFilter = MouseFilterEnum.Ignore };
    private readonly HBoxContainer _barRow = Kit.Row();
    private readonly UiGlyph _glyph = new(string.Empty, UiTokens.Ink, 24);
    private readonly Label _title = Kit.Text(KitStyle.PanelTitle);
    private readonly HBoxContainer _header = Kit.Row();
    private readonly KitButton _close = new(UiText.Close, ButtonKind.Secondary, ButtonSize.Small, UiKeys.Glyphs.X);
    private readonly MarginContainer _body = new() { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ExpandFill };
    private readonly UiGlyph _clip = new(UiKeys.PanelClip, UiTokens.White) { Fill = true };
    private bool _clipFits = true;

    /// <summary>A panel frame with its title; <paramref name="glyphKey"/> is the glyph before the title, or null.</summary>
    public PanelFrame(string title, string? glyphKey = null)
    {
        MouseFilter = MouseFilterEnum.Ignore;
        UiSkin.OnPaper(this);
        _frame.SetAnchorsPreset(LayoutPreset.FullRect);
        _frame.AddThemeStyleboxOverride("panel", UiSkin.Current.Box(UiKeys.PanelFrame, 3, 3, 3, 3));
        AddChild(_frame);
        _frame.AddChild(_column);
        _column.AddThemeConstantOverride("separation", 0);
        _column.AddChild(_bar);
        _bar.AddChild(_barRow);
        _glyph.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _glyph.Key = glyphKey ?? string.Empty;
        _glyph.Visible = glyphKey is not null;
        _title.Text = title;
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _title.ClipText = true; // a title is the client's own short word; the body never clips
        _header.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _barRow.AddChild(_glyph);
        _barRow.AddChild(_title);
        _barRow.AddChild(_header);
        _barRow.AddChild(_close);
        _column.AddChild(_body);
        _close.Pressed += () => CloseRequested?.Invoke();
        AddChild(_clip);
        _frame.MinimumSizeChanged += Refit;
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>A panel frame with no title yet.</summary>
    public PanelFrame() : this(string.Empty) { }

    /// <summary>The player tapped Close.</summary>
    public event Action? CloseRequested;

    /// <summary>The title.</summary>
    public string Title
    {
        get => _title.Text;
        set
        {
            if (_title.Text != value) _title.Text = value;
        }
    }

    /// <summary>The title's label (for the layout check).</summary>
    public Label TitleLabel => _title;

    /// <summary>The slot for header buttons, left of Close: add small <see cref="KitButton"/>s or a <see cref="CoinAmount"/>.</summary>
    public HBoxContainer HeaderSlot => _header;

    /// <summary>The Close button (for the scripted runs and the HUD's list of touchable controls).</summary>
    public KitButton CloseButton => _close;

    /// <summary>The padded body: add one child, the panel's content. It fills the frame under the title bar.</summary>
    public MarginContainer Body => _body;

    /// <summary>The frame that takes the touches (add it to the HUD's list of controls that block the world).</summary>
    public Control Surface => _frame;

    /// <summary>
    /// Places the panel inside a safe area (its top left and size in canvas units): 1200 x 656 dp centred with 40 at the sides, or on a short screen the safe area
    /// less 4. Call it after <see cref="ApplyScale"/> on every layout.
    /// </summary>
    public void Fit(KitMetrics metrics, Vector2 safeOrigin)
    {
        var unit = metrics.Px(1);
        var (x, y, width, height) = KitRules.PanelRect(metrics.SafeWidth / unit, metrics.SafeHeight / unit, metrics.Short);
        _fitPosition = safeOrigin + new Vector2((float)(x * unit), (float)(y * unit));
        _fitSize = new Vector2((float)(width * unit), (float)(height * unit));
        _fitted = true;
        Position = _fitPosition;
        Size = _fitSize;
        _clipFits = !metrics.Short && y * unit >= metrics.Px(ClipRiseDp);
        _clip.Visible = _clipFits;
    }

    private Vector2 _fitPosition;
    private Vector2 _fitSize;
    private bool _fitted;

    // The engine grows a control to what its content needs and never shrinks it again. While a layout settles (another scale, another number of columns) the
    // content may need more for a moment, so the rectangle of the last Fit is put back whenever what the content needs changes.
    private void Refit()
    {
        UpdateMinimumSize();
        if (!_fitted) return;
        Position = _fitPosition;
        Size = _fitSize;
    }

    private const double ClipRiseDp = 24; // how far the binder clip stands above the panel's top edge

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        _bar.CustomMinimumSize = new Vector2(0, (float)metrics.Px(UiSizes.TitleBar));
        _barRow.AddThemeConstantOverride("separation", Mathf.RoundToInt((float)metrics.Px(10)));
        _header.AddThemeConstantOverride("separation", Mathf.RoundToInt((float)metrics.Px(8)));
        _glyph.SizeDp = metrics.Short ? 20 : 24;
        var pad = Mathf.RoundToInt((float)metrics.Px(UiSizes.PanelPadding));
        foreach (var side in new[] { "margin_left", "margin_top", "margin_right", "margin_bottom" }) _body.AddThemeConstantOverride(side, pad);
        // The clip: 54 x 34 dp, at 44% of the width, its wire 24 dp above the top edge.
        _clip.AnchorLeft = _clip.AnchorRight = 0.44f;
        _clip.AnchorTop = _clip.AnchorBottom = 0;
        _clip.OffsetLeft = 0;
        _clip.OffsetRight = (float)metrics.Px(54);
        _clip.OffsetTop = -(float)metrics.Px(ClipRiseDp);
        _clip.OffsetBottom = (float)metrics.Px(34 - ClipRiseDp);
        _clip.Visible = _clipFits && !metrics.Short;
        UpdateMinimumSize();
    }

    /// <inheritdoc />
    public override Vector2 _GetMinimumSize() => _frame.GetCombinedMinimumSize();
}

/// <summary>One fact of a detail sheet: a name and its value.</summary>
public readonly record struct KitFact(string Key, string Value);

/// <summary>One comparison line of a detail sheet: a stat, its value, how it compares with what is worn, and the words that say so ("more than worn").</summary>
public readonly record struct KitComparison(string Label, string Value, CompareKind Kind, string Words);

/// <summary>
/// The detail sheet beside a list or a grid (T-1046): a header (icon, name, a line under it), then a middle that scrolls (the description, facts as name and
/// value, comparison lines with an arrow and words), and the actions pinned at the bottom. Rows are made once and updated in place.
/// </summary>
public partial class DetailSheet : PanelContainer, IKitControl
{
    private readonly VBoxContainer _column = Kit.Column();
    private readonly HBoxContainer _head = Kit.Row();
    private readonly UiIcon _icon = new(UiSizes.CellIcon.Normal) { Framed = true };
    private readonly VBoxContainer _names = Kit.Column();
    private readonly Label _name = Kit.Text(KitStyle.Heading, wrap: true);
    private readonly Label _kind = Kit.Text(KitStyle.Caption, wrap: true);
    private readonly HBoxContainer _marks = Kit.Row();
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
    private readonly VBoxContainer _middle = Kit.Column();
    private readonly Label _text = Kit.Text(KitStyle.Body, wrap: true);
    private readonly GridContainer _facts = new() { Columns = 2, MouseFilter = MouseFilterEnum.Ignore };
    private readonly VBoxContainer _compare = Kit.Column();
    private readonly VBoxContainer _pinned = Kit.Column();
    private readonly HBoxContainer _actions = Kit.Row();
    private readonly List<(Label Key, Label Value)> _factRows = new();
    private readonly List<(HBoxContainer Row, Label Label, Label Value, UiGlyph Arrow, Label Words)> _compareRows = new();

    /// <summary>An empty sheet.</summary>
    public DetailSheet()
    {
        ThemeTypeVariation = KitStyle.Well;
        MouseFilter = MouseFilterEnum.Stop;
        UiSkin.OnPaper(this);
        AddChild(_column);
        _icon.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        _names.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _names.AddChild(_name);
        _names.AddChild(_kind);
        _names.AddChild(_marks);
        _head.AddChild(_icon);
        _head.AddChild(_names);
        _column.AddChild(_head);
        _middle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _scroll.AddChild(_middle);
        _middle.AddChild(_text);
        _middle.AddChild(_facts);
        _middle.AddChild(_compare);
        _column.AddChild(_scroll);
        _pinned.AddChild(_actions);
        _column.AddChild(_pinned);
        _actions.Alignment = BoxContainer.AlignmentMode.End;
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>Where the caller's action buttons go, pinned under the scrolling middle: the primary one last (rightmost).</summary>
    public HBoxContainer Actions => _actions;

    /// <summary>Above the actions and also pinned: add a <see cref="Stepper"/>, a total, a <see cref="WarnLine"/> or a button's reason label.</summary>
    public VBoxContainer Pinned => _pinned;

    /// <summary>Under the name: add <see cref="Tag"/>s, a <see cref="Stamp"/> or <see cref="Pips"/>.</summary>
    public HBoxContainer Marks => _marks;

    /// <summary>The scrolling middle (add it to the HUD's list of controls that block the world).</summary>
    public ScrollContainer Scroll => _scroll;

    /// <summary>
    /// The column inside the scrolling middle (T-1046): a panel adds its own parts there (a cost table, a heading over the comparison, the stepper on a short
    /// screen), after or between the description, the facts and the comparison lines, which are its first three children.
    /// </summary>
    public VBoxContainer Middle => _middle;

    /// <summary>The box of the comparison lines, for a panel that puts a heading over it in <see cref="Middle"/>.</summary>
    public Control Comparisons => _compare;

    /// <summary>
    /// True puts the header (icon, name, marks) at the top of the scrolling middle, so only the actions stay pinned: for a short screen, where a fixed header
    /// and the pinned actions would leave the middle no height. Everything is still reached by scrolling.
    /// </summary>
    public bool HeaderScrolls
    {
        get => _head.GetParent() == _middle;
        set
        {
            if (value == HeaderScrolls) return;
            _head.GetParent().RemoveChild(_head);
            if (value)
            {
                _middle.AddChild(_head);
                _middle.MoveChild(_head, 0);
            }
            else
            {
                _column.AddChild(_head);
                _column.MoveChild(_head, 0);
            }
        }
    }

    /// <summary>The name's label (for the scripted runs).</summary>
    public Label NameLabel => _name;

    /// <summary>The description's label (for the scripted runs).</summary>
    public Label TextLabel => _text;

    /// <summary>The header: the icon (with the name as its letter fallback), the name and the line under it (kind, level, time).</summary>
    public void SetHeader(string? iconKey, string name, string? kind = null)
    {
        _icon.SetIcon(iconKey, name);
        _icon.Visible = iconKey is not null || name.Length > 0;
        if (_name.Text != name) _name.Text = name;
        var line = kind ?? string.Empty;
        if (_kind.Text != line) _kind.Text = line;
        _kind.Visible = line.Length > 0;
    }

    /// <summary>The description (the bundle's words); empty hides it.</summary>
    public void SetText(string text)
    {
        if (_text.Text != text) _text.Text = text;
        _text.Visible = text.Length > 0;
    }

    /// <summary>The facts, as name and value. Rows are reused.</summary>
    public void SetFacts(IReadOnlyList<KitFact> facts)
    {
        while (_factRows.Count < facts.Count)
        {
            var key = Kit.Text(KitStyle.Muted);
            var value = Kit.Text(KitStyle.BodyBold, wrap: true);
            value.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _facts.AddChild(key);
            _facts.AddChild(value);
            _factRows.Add((key, value));
        }
        for (var i = 0; i < _factRows.Count; i++)
        {
            var (key, value) = _factRows[i];
            key.Visible = value.Visible = i < facts.Count;
            if (i >= facts.Count) continue;
            if (key.Text != facts[i].Key) key.Text = facts[i].Key;
            if (value.Text != facts[i].Value) value.Text = facts[i].Value;
        }
        _facts.Visible = facts.Count > 0;
    }

    /// <summary>The comparison lines: each has an arrow and words as well as its colour. Rows are reused.</summary>
    public void SetComparisons(IReadOnlyList<KitComparison> lines)
    {
        while (_compareRows.Count < lines.Count)
        {
            var row = Kit.Row();
            var label = Kit.Text(KitStyle.Muted);
            var value = Kit.Text(KitStyle.BodyBold);
            var arrow = new UiGlyph(UiKeys.Glyphs.Up, UiTokens.Ok, 16) { SizeFlagsVertical = SizeFlags.ShrinkCenter };
            var words = Kit.Text(KitStyle.Better, wrap: true);
            words.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(label);
            row.AddChild(value);
            row.AddChild(arrow);
            row.AddChild(words);
            row.AddThemeConstantOverride("separation", Mathf.RoundToInt((float)UiSkin.Current.Metrics.Px(6)));
            _compare.AddChild(row);
            _compareRows.Add((row, label, value, arrow, words));
        }
        for (var i = 0; i < _compareRows.Count; i++)
        {
            var (row, label, value, arrow, words) = _compareRows[i];
            row.Visible = i < lines.Count;
            if (i >= lines.Count) continue;
            var line = lines[i];
            if (label.Text != line.Label) label.Text = line.Label;
            if (value.Text != line.Value) value.Text = line.Value;
            if (words.Text != line.Words) words.Text = line.Words;
            arrow.Visible = line.Kind != CompareKind.Same;
            arrow.Key = line.Kind == CompareKind.Worse ? UiKeys.Glyphs.Down : UiKeys.Glyphs.Up;
            arrow.Tint = UiSkin.C(line.Kind == CompareKind.Worse ? UiTokens.Danger : UiTokens.Ok);
            words.ThemeTypeVariation = line.Kind == CompareKind.Worse ? KitStyle.Worse : line.Kind == CompareKind.Better ? KitStyle.Better : KitStyle.Muted;
        }
        _compare.Visible = lines.Count > 0;
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        int Px(double dp) => Mathf.RoundToInt((float)metrics.Px(dp));
        _column.AddThemeConstantOverride("separation", Px(8));
        _head.AddThemeConstantOverride("separation", Px(10));
        _names.AddThemeConstantOverride("separation", Px(2));
        _marks.AddThemeConstantOverride("separation", Px(4));
        _middle.AddThemeConstantOverride("separation", Px(8));
        _facts.AddThemeConstantOverride("h_separation", Px(12));
        _facts.AddThemeConstantOverride("v_separation", Px(3));
        _compare.AddThemeConstantOverride("separation", Px(3));
        _pinned.AddThemeConstantOverride("separation", Px(6));
        _actions.AddThemeConstantOverride("separation", Px(8));
        foreach (var (row, _, _, _, _) in _compareRows) row.AddThemeConstantOverride("separation", Px(6));
        _icon.SizeDp = UiSizes.CellIcon.For(metrics.Short);
    }
}

/// <summary>
/// A confirmation (T-1046): what will happen and its consequence in one or two sentences, the safe choice on the left and the named action on the right in the
/// danger style with a glyph. Used for drop, log out, break a bond, change job, vouchers. It covers its parent with a veil; a touch on the veil is the safe choice.
/// </summary>
public partial class ConfirmSheet : Control, IKitControl
{
    private readonly CenterContainer _center = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly PanelContainer _sheet = new() { ThemeTypeVariation = KitStyle.Chip, MouseFilter = MouseFilterEnum.Stop };
    private readonly VBoxContainer _column = Kit.Column();
    private readonly Label _sentence = Kit.Text(KitStyle.Heading, wrap: true);
    private readonly Label _consequence = Kit.Text(KitStyle.Body, wrap: true);
    private readonly HBoxContainer _buttons = Kit.Row();
    private readonly KitButton _keep = new(UiText.Back, ButtonKind.Secondary);
    private readonly KitButton _go = new(UiText.Close, ButtonKind.Danger, ButtonSize.Normal, UiKeys.Glyphs.Warn);

    /// <summary>A closed confirmation. Add it over the panel it belongs to; it fills its parent.</summary>
    public ConfirmSheet()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        _center.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_center);
        UiSkin.OnPaper(_sheet);
        _center.AddChild(_sheet);
        _sheet.AddChild(_column);
        _column.AddChild(_sentence);
        _column.AddChild(_consequence);
        _column.AddChild(_buttons);
        _keep.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _go.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _buttons.AddChild(_keep);
        _buttons.AddChild(_go);
        _keep.Pressed += () => Finish(false);
        _go.Pressed += () => Finish(true);
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>The player chose the named action.</summary>
    public event Action? Confirmed;

    /// <summary>The player chose the safe choice (or touched the veil).</summary>
    public event Action? Cancelled;

    /// <summary>True while it is shown.</summary>
    public bool Open => Visible;

    /// <summary>The two buttons: the safe choice and the named action (for the scripted runs and the HUD's list of touchable controls).</summary>
    public (KitButton Safe, KitButton Action) Buttons => (_keep, _go);

    /// <summary>The sheet (for the layout check and the list of controls that block the world).</summary>
    public Control Sheet => _sheet;

    /// <summary>
    /// Asks. <paramref name="sentence"/> names what will happen, <paramref name="consequence"/> what it costs; <paramref name="safeText"/> is the left button
    /// ("Keep it") and <paramref name="actionText"/> the right one, which names the action ("Yes, drop it") and has <paramref name="actionGlyph"/>.
    /// </summary>
    public void Ask(string sentence, string consequence, string safeText, string actionText, string actionGlyph = UiKeys.Glyphs.Warn)
    {
        if (_sentence.Text != sentence) _sentence.Text = sentence;
        if (_consequence.Text != consequence) _consequence.Text = consequence;
        _consequence.Visible = consequence.Length > 0;
        _keep.SetWords(safeText);
        _go.Glyph = actionGlyph;
        _go.SetWords(actionText);
        Visible = true;
    }

    /// <summary>Closes it without an answer.</summary>
    public void Close() => Visible = false;

    private void Finish(bool confirmed)
    {
        Visible = false;
        if (confirmed) Confirmed?.Invoke();
        else Cancelled?.Invoke();
    }

    /// <inheritdoc />
    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton { Pressed: true } or InputEventScreenTouch { Pressed: true })
        {
            AcceptEvent();
            Finish(false);
        }
    }

    /// <inheritdoc />
    public override void _Draw() => DrawRect(new Rect2(Vector2.Zero, Size), UiSkin.C(UiTokens.Veil));

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        var width = Math.Min(metrics.Px(380), Math.Max(0, metrics.SafeWidth - metrics.Px(24)));
        _sheet.CustomMinimumSize = new Vector2((float)width, 0);
        _column.AddThemeConstantOverride("separation", Mathf.RoundToInt((float)metrics.Px(10)));
        _buttons.AddThemeConstantOverride("separation", Mathf.RoundToInt((float)metrics.Px(10)));
    }
}

/// <summary>
/// The tooltip sheet (T-1046): opened by a long press or a tap on a status: a name, a line for kind and time left, then the bundle's text. At most 280 dp wide.
/// It closes on the next touch anywhere. Add it last under the HUD's safe-area root; it fills its parent while open and keeps the sheet inside it.
/// </summary>
public partial class TooltipSheet : Control, IKitControl
{
    private readonly PanelContainer _sheet = new() { ThemeTypeVariation = KitStyle.Chip, MouseFilter = MouseFilterEnum.Ignore };
    private readonly VBoxContainer _column = Kit.Column();
    private readonly Label _name = Kit.Text(KitStyle.BodyBold, wrap: true);
    private readonly Label _kind = Kit.Text(KitStyle.Caption, wrap: true);
    private readonly Label _text = Kit.Text(KitStyle.Body, wrap: true);
    private Vector2 _anchor;

    /// <summary>A closed tooltip.</summary>
    public TooltipSheet()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        UiSkin.OnPaper(_sheet);
        AddChild(_sheet);
        _sheet.AddChild(_column);
        _column.AddChild(_name);
        _column.AddChild(_kind);
        _column.AddChild(_text);
        _sheet.Resized += Place;
        // A sheet grows to what its words need and never shrinks by itself: when they need less (they wrapped at their real width), fit it again.
        _sheet.MinimumSizeChanged += () => _sheet.Size = new Vector2(_sheet.CustomMinimumSize.X, 0);
        Resized += Place;   // the safe area changed: stay inside it
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>The player touched the screen and the tooltip closed.</summary>
    public event Action? Closed;

    /// <summary>True while it is shown.</summary>
    public bool Open => Visible;

    /// <summary>The sheet (for the layout check).</summary>
    public Control Sheet => _sheet;

    /// <summary>
    /// Shows the tooltip near <paramref name="anchor"/> (in this control's own coordinates: the thing pressed), kept inside this control. <paramref name="kind"/>
    /// is the line under the name ("Debuff · 6 s left"); the caller updates it by calling again.
    /// </summary>
    public void ShowAt(Vector2 anchor, string name, string kind, string text)
    {
        if (_name.Text != name) _name.Text = name;
        if (_kind.Text != kind) _kind.Text = kind;
        if (_text.Text != text) _text.Text = text;
        _kind.Visible = kind.Length > 0;
        _text.Visible = text.Length > 0;
        _anchor = anchor;
        Visible = true;
        _sheet.ResetSize();
        Place();
    }

    /// <summary>Closes it.</summary>
    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        Closed?.Invoke();
    }

    private void Place()
    {
        var size = _sheet.Size;
        var gap = (float)UiSkin.Current.Metrics.Px(8);
        var x = Mathf.Clamp(_anchor.X - size.X / 2, 0, Mathf.Max(0, Size.X - size.X));
        var y = _anchor.Y + gap + size.Y <= Size.Y ? _anchor.Y + gap : Mathf.Max(0, _anchor.Y - gap - size.Y);
        y = Mathf.Clamp(y, 0, Mathf.Max(0, Size.Y - size.Y));
        _sheet.Position = new Vector2(x, y);
    }

    /// <inheritdoc />
    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton { Pressed: true } or InputEventScreenTouch { Pressed: true })
        {
            AcceptEvent();
            Close();
        }
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        var width = Math.Min(metrics.Px(UiSizes.TooltipMaxWidth), Math.Max(0, metrics.SafeWidth - metrics.Px(8)));
        _sheet.CustomMinimumSize = new Vector2((float)width, 0);
        _sheet.Size = new Vector2((float)width, 0);
        _column.AddThemeConstantOverride("separation", Mathf.RoundToInt((float)metrics.Px(3)));
        if (Visible) Place();
    }
}
