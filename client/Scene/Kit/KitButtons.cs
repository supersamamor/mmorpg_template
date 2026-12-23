using Game.Client.Core;
using Game.Client.Core.Ui.Kit;
using Godot;

namespace Game.Client.Scene.Kit;

/// <summary>
/// A stamp button (T-1046): primary (one per view), secondary or danger; normal (48 dp), small (44 dp, never under the touch minimum) or a square icon button. A
/// pressed button moves down 3 dp onto its shadow. A glyph sits before the words; an icon button shows only its glyph, and its words where the theme has no
/// picture. A button that is off is dashed, and says why in <see cref="ReasonLabel"/>, which the caller puts nearby.
/// </summary>
public partial class KitButton : Button, IKitControl
{
    private string _words;
    private ButtonKind _kind;
    private ButtonSize _size;
    private string? _glyph;
    private Label? _reason;
    private string _reasonText = string.Empty;

    /// <summary>A button. <paramref name="text"/> is always given: an icon button shows it only when the theme has no picture for <paramref name="glyphKey"/>.</summary>
    public KitButton(string text, ButtonKind kind = ButtonKind.Secondary, ButtonSize size = ButtonSize.Normal, string? glyphKey = null)
    {
        _words = text;
        _kind = kind;
        _size = size;
        _glyph = glyphKey;
        FocusMode = FocusModeEnum.None; // touch first: no focus ring is left behind after a tap
        Restyle();
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>A secondary button with no words yet.</summary>
    public KitButton() : this(string.Empty) { }

    /// <summary>What the button is for.</summary>
    public ButtonKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value) return;
            _kind = value;
            Restyle();
        }
    }

    /// <summary>The glyph before the words (a <c>ui.glyph.*</c> key), or null.</summary>
    public string? Glyph
    {
        get => _glyph;
        set
        {
            if (_glyph == value) return;
            _glyph = value;
            Restyle();
        }
    }

    /// <summary>Changes the words (an icon button keeps showing its glyph).</summary>
    public void SetWords(string text)
    {
        _words = text;
        var shown = _size == ButtonSize.Icon && Icon is not null ? string.Empty : text;
        if (Text != shown) Text = shown;
    }

    /// <summary>
    /// Turns the button off or on. Off, it is dashed and takes no touch, and <paramref name="reason"/> (why it is off, in the client's words) shows in
    /// <see cref="ReasonLabel"/>.
    /// </summary>
    public void SetOff(bool off, string? reason = null)
    {
        if (Disabled != off) Disabled = off;
        _reasonText = off ? reason ?? string.Empty : string.Empty;
        if (_reason is null) return;
        if (_reason.Text != _reasonText) _reason.Text = _reasonText;
        _reason.Visible = _reasonText.Length > 0;
    }

    /// <summary>The label that says why the button is off; hidden while it is on. Made on first use; the caller adds it to its layout beside the button.</summary>
    public Label ReasonLabel
    {
        get
        {
            if (_reason is not null) return _reason;
            _reason = Kit.Text(KitStyle.Caption, _reasonText, wrap: true);
            _reason.Visible = _reasonText.Length > 0;
            return _reason;
        }
    }

    private void Restyle()
    {
        ThemeTypeVariation = KitStyle.Button(_kind, _size);
        Icon = _glyph is null ? null : UiSkin.Current.Texture(_glyph);
        Text = _size == ButtonSize.Icon && Icon is not null ? string.Empty : _words;
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        var side = (float)metrics.Target(_size == ButtonSize.Small ? UiSizes.ButtonSmall : UiSizes.Button);
        CustomMinimumSize = new Vector2(side, side);
    }
}

/// <summary>One folder tab of a <see cref="KitTabBar"/>: the chosen one is taller and its words are underlined, so the choice does not rest on colour.</summary>
public partial class KitTab : Button
{
    private float _line = 3;
    private float _under = 5;
    private float _wordsWidth;
    private int _fontPx = 14;

    /// <summary>A tab that is not chosen.</summary>
    public KitTab()
    {
        ThemeTypeVariation = KitStyle.TabOff;
        FocusMode = FocusModeEnum.None;
        SizeFlagsVertical = SizeFlags.ShrinkEnd;
    }

    /// <summary>True for the chosen tab.</summary>
    public bool Chosen { get; private set; }

    internal void Show(string text, bool chosen, KitMetrics metrics)
    {
        if (Text != text) Text = text;
        Chosen = chosen;
        ThemeTypeVariation = chosen ? KitStyle.TabOn : KitStyle.TabOff;
        _fontPx = metrics.Font(metrics.Short ? UiTokens.SmallDp : UiTokens.BodyDp);
        _wordsWidth = UiSkin.Current.Bold.GetStringSize(text, HorizontalAlignment.Left, -1, _fontPx).X;
        _line = Math.Max(2, (float)metrics.Px(3));
        _under = (float)metrics.Px(5);
        CustomMinimumSize = new Vector2((float)metrics.Target(UiSizes.TabMinWidth), (float)metrics.Target(chosen ? UiSizes.TabChosen : UiSizes.Tab));
        QueueRedraw();
    }

    /// <inheritdoc />
    public override void _Draw()
    {
        if (!Chosen) return;
        var font = UiSkin.Current.Bold;
        var width = Mathf.Min(_wordsWidth, Size.X);
        var y = Mathf.Min(Size.Y - _line, (Size.Y + font.GetHeight(_fontPx)) / 2 - font.GetDescent(_fontPx) + _under);
        DrawRect(new Rect2((Size.X - width) / 2, y, width, _line), UiSkin.C(UiTokens.Ink));
    }
}

/// <summary>
/// Folder tabs (T-1046): a row of tabs with the chosen one taller and underlined. A count belongs in the tab's words ("Quests 3"). The tabs are made once and
/// updated in place; <see cref="Chosen"/> fires when the player taps another tab, and the owner calls <see cref="Select"/> (or sets its own state and calls it).
/// </summary>
public partial class KitTabBar : HBoxContainer, IKitControl
{
    private readonly List<KitTab> _tabs = new();
    private readonly List<string> _texts = new();
    private int _selected;
    private KitMetrics _metrics = UiSkin.Current.Metrics;

    /// <summary>An empty tab bar.</summary>
    public KitTabBar()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        Alignment = AlignmentMode.Begin;
    }

    /// <summary>The player tapped the tab with this index.</summary>
    public event Action<int>? Chosen;

    /// <summary>The tabs shown now (for the scripted runs and the HUD's list of touchable controls).</summary>
    public IReadOnlyList<KitTab> Tabs => _tabs;

    /// <summary>The chosen tab's index.</summary>
    public int Selected => _selected;

    /// <summary>Shows these tabs, in order. Tabs are reused; extra ones are hidden.</summary>
    public void SetTabs(IReadOnlyList<string> texts)
    {
        _texts.Clear();
        _texts.AddRange(texts);
        while (_tabs.Count < _texts.Count)
        {
            var index = _tabs.Count;
            var tab = new KitTab();
            tab.Pressed += () => Chosen?.Invoke(index);
            _tabs.Add(tab);
            AddChild(tab);
        }
        if (_selected >= _texts.Count) _selected = 0;
        Refresh();
    }

    /// <summary>Marks a tab as the chosen one.</summary>
    public void Select(int index)
    {
        if (index < 0 || index >= _texts.Count || index == _selected) return;
        _selected = index;
        Refresh();
    }

    private void Refresh()
    {
        for (var i = 0; i < _tabs.Count; i++)
        {
            _tabs[i].Visible = i < _texts.Count;
            if (i < _texts.Count) _tabs[i].Show(_texts[i], i == _selected, _metrics);
        }
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        _metrics = metrics;
        AddThemeConstantOverride("separation", Mathf.RoundToInt((float)metrics.Px(4)));
        Refresh();
    }
}

/// <summary>
/// The stepper (T-1046): minus, the number, plus and Max. Minus and plus stop at 1 and at the most allowed, where they turn off; Max jumps to the most allowed.
/// The numbers are a <see cref="StepperModel"/>; <see cref="Changed"/> fires when the player changes the value.
/// </summary>
public partial class Stepper : HBoxContainer, IKitControl
{
    private readonly StepperModel _model = new();
    private readonly KitButton _minus = new(UiText.QuantityLess, ButtonKind.Secondary, ButtonSize.Icon, UiKeys.Glyphs.Minus);
    private readonly KitButton _plus = new(UiText.QuantityMore, ButtonKind.Secondary, ButtonSize.Icon, UiKeys.Glyphs.Plus);
    private readonly KitButton _max = new(UiText.QuantityMax, ButtonKind.Secondary, ButtonSize.Small);
    private readonly PanelContainer _box = new() { ThemeTypeVariation = KitStyle.Field, MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _value = Kit.Text(KitStyle.Stepper);
    private int _shown = -1;

    /// <summary>A stepper at 1 with nothing more to choose.</summary>
    public Stepper()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _value.HorizontalAlignment = HorizontalAlignment.Center;
        UiSkin.OnPaper(_box);
        _box.AddChild(_value);
        AddChild(_minus);
        AddChild(_box);
        AddChild(_plus);
        AddChild(_max);
        _minus.Pressed += () => Did(_model.Minus());
        _plus.Pressed += () => Did(_model.Plus());
        _max.Pressed += () => Did(_model.ToMax());
        Refresh();
        ApplyScale(UiSkin.Current.Metrics);
    }

    /// <summary>The player changed the value to this.</summary>
    public event Action<int>? Changed;

    /// <summary>The value now.</summary>
    public int Value => _model.Value;

    /// <summary>The buttons: minus, plus, Max (for the scripted runs and the HUD's list of touchable controls).</summary>
    public (KitButton Minus, KitButton Plus, KitButton Max) Buttons => (_minus, _plus, _max);

    /// <summary>The number's label (for the layout check).</summary>
    public Label ValueLabel => _value;

    /// <summary>Sets the most allowed (the stock, what the purse affords); the value is held inside it. Does not fire <see cref="Changed"/>.</summary>
    public void SetMax(int max)
    {
        _model.SetMax(max);
        Refresh();
    }

    /// <summary>Sets the value (held between 1 and the most allowed). Does not fire <see cref="Changed"/>.</summary>
    public void SetValue(int value)
    {
        _model.Set(value);
        Refresh();
    }

    private void Did(bool changed)
    {
        if (!changed) return;
        Refresh();
        Changed?.Invoke(_model.Value);
    }

    private void Refresh()
    {
        if (_shown != _model.Value)
        {
            _shown = _model.Value;
            _value.Text = UiText.Grouped(_shown);
        }
        _minus.SetOff(!_model.CanMinus);
        _plus.SetOff(!_model.CanPlus);
        _max.SetOff(!_model.CanMax);
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        AddThemeConstantOverride("separation", Mathf.RoundToInt((float)metrics.Px(6)));
        _box.CustomMinimumSize = new Vector2((float)metrics.Px(UiSizes.StepperValue), (float)metrics.Target(UiSizes.StepperButton));
    }
}
