using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
using Game.Client.Core.Risk;
using Game.Shared.Protocol;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The risk modes and the pouch on screen (T-1023, ARCHITECTURE §7.4), in the queue panel's style, opened from the bag's heading:
/// <list type="bullet">
/// <item><b>A row per mode</b>: its name (and ON, in words and in the event marks' gold, while it is on), what it gives in the content's words, and one button:
/// Switch on, Switch off, or the seconds to wait while the server would refuse a switch.</item>
/// <item><b>One confirmation</b> before switching on: the question and the mode's own risk text, with "I accept the risk" and Cancel, in place of the rows.
/// Switching off asks nothing: it takes nothing away.</item>
/// <item><b>The pouch</b>: its name with how many of its item slots are used, the line that says it is lost on death and banked in a safe zone (always shown),
/// and its items as a list with their counts.</item>
/// </list>
/// It only sends the toggle through <see cref="ClientSession"/>; what changes comes back from the server. Words come from <see cref="UiText"/> and the server's
/// message. It redraws only when the book's version moves or a second of the wait passes, and does nothing while closed.
/// </summary>
public sealed class RiskPanel
{
    private const double PanelMaxWidthDp = 460;
    private static readonly Color Gold = UiSkin.C(UiTokens.Navy);   // T-1046: emphasised text on paper (was gold on a dark panel)
    private static readonly Color Muted = UiSkin.C(UiTokens.Mute);   // T-1046: muted text on paper

    private readonly ClientSession _session;
    private readonly RiskBook _risk;
    private readonly DisplayBundle? _bundle;
    private readonly List<Control> _interactive;
    private readonly Action _tap;

    private readonly Control _area = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly PanelContainer _panel = new() { MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly StyleBoxFlat _panelStyle = UiSkin.PaperBox();
    private readonly VBoxContainer _box = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly HBoxContainer _head = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _title = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
    private readonly Button _close = new() { Text = UiText.Close };
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _list = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Label _empty = new() { Text = UiText.RiskNone, AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _modes = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly List<Row> _rows = new();

    // the one confirmation
    private readonly VBoxContainer _ask = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Visible = false };
    private readonly Label _askTitle = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Label _askText = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly HBoxContainer _askRow = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Button _confirm = new() { Text = UiText.RiskConfirm };
    private readonly Button _cancel = new() { Text = UiText.Cancel };

    // the pouch
    private readonly Label _pouchTitle = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Label _pouchRule = new() { Text = UiText.RiskPouchRule, AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Label _pouchList = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };

    private int _shownVersion = -1;
    private int _shownWait = -1;
    private string? _asking;   // the mode the confirmation is about, or null
    private Func<double, float> _dp = dp => (float)dp;
    private float _target = 48;
    private Vector2 _safeSize;
    private bool _samples;

    /// <summary>Builds the panel (closed) into <paramref name="safe"/>. Without a bundle an item shows its id.</summary>
    public RiskPanel(Control safe, ClientSession session, DisplayBundle? bundle, List<Control> interactive, Action tap)
    {
        _session = session;
        _risk = session.Risk;
        _bundle = bundle;
        _interactive = interactive;
        _tap = tap;

        safe.AddChild(_area);
        _area.AddChild(_panel);
        _panel.AddThemeStyleboxOverride("panel", _panelStyle);
        UiSkin.OnPaper(_panel);   // T-1046: ink text on paper
        _panel.AddChild(_box);
        _head.AddChild(_title);
        _head.AddChild(_close);
        _box.AddChild(_head);
        _scroll.AddChild(_list);
        _box.AddChild(_scroll);
        _list.AddChild(_empty);
        _list.AddChild(_modes);
        _askText.AddThemeColorOverride("font_color", Gold);
        _ask.AddChild(_askTitle);
        _ask.AddChild(_askText);
        _askRow.AddChild(_confirm);
        _askRow.AddChild(_cancel);
        _ask.AddChild(_askRow);
        _list.AddChild(_ask);
        _pouchTitle.AddThemeColorOverride("font_color", Gold);
        _pouchRule.AddThemeColorOverride("font_color", Muted);
        _list.AddChild(_pouchTitle);
        _list.AddChild(_pouchRule);
        _list.AddChild(_pouchList);

        _close.Pressed += () => { _tap(); SetOpen(false); };
        _cancel.Pressed += () => { _tap(); Ask(null); };
        _confirm.Pressed += () =>
        {
            _tap();
            if (_asking is { } mode && !_samples) _session.ToggleRisk(mode, true);
            Ask(null);
        };
        foreach (var control in new Control[] { _panel, _close, _confirm, _cancel }) _interactive.Add(control);
    }

    /// <summary>True while the panel is open.</summary>
    public bool Open => _area.Visible;

    /// <summary>Close.</summary>
    public Button CloseButton => _close;

    /// <summary>The confirmation's yes.</summary>
    public Button ConfirmButton => _confirm;

    /// <summary>The confirmation's no.</summary>
    public Button CancelButton => _cancel;

    /// <summary>True while the confirmation shows.</summary>
    public bool Asking => _ask.Visible;

    /// <summary>The confirmation's words (for the scripted run): the question and the risk.</summary>
    public string AskText => _askTitle.Text + " " + _askText.Text;

    /// <summary>The button on the row of the mode <paramref name="id"/>, or null when it has no row now.</summary>
    public Button? ToggleButtonOf(string id) => _rows.FirstOrDefault(r => r.Root.Visible && r.Id == id)?.Toggle;

    /// <summary>The pouch as drawn (for the scripted run): its heading, its rule and its lines.</summary>
    public string PouchText => _pouchTitle.Text + " | " + _pouchRule.Text + " | " + _pouchList.Text.Replace('\n', ',');

    /// <summary>Opens or closes the panel; either way no confirmation is left open.</summary>
    public void SetOpen(bool open)
    {
        if (open == _area.Visible) return;
        _area.Visible = open;
        _asking = null;
        _shownVersion = -1;
        Refresh(ConnectionPhase.Online);
    }

    /// <summary>Lays the panel out for the HUD's safe area (canvas units).</summary>
    public void ApplyMetrics(Func<double, float> dp, float target, Vector2 safeSize)
    {
        _dp = dp;
        _target = target;
        _safeSize = safeSize;
        var gap = Mathf.RoundToInt(dp(6));
        _panelStyle.SetContentMarginAll(dp(8));
        _panelStyle.SetCornerRadiusAll(Mathf.RoundToInt(dp(6)));
        foreach (var box in new BoxContainer[] { _box, _head, _list, _modes, _ask, _askRow }) box.AddThemeConstantOverride("separation", gap);
        _close.CustomMinimumSize = new Vector2(dp(72), target);
        _cancel.CustomMinimumSize = new Vector2(dp(72), target);
        _confirm.CustomMinimumSize = new Vector2(dp(150), target);
        foreach (var row in _rows) row.Apply(dp, target);
        Place();
        _shownVersion = -1;
        if (_samples) ShowSamples();   // the layout check: laid out again for this screen
    }

    /// <summary>Redraws from the book when it changed and keeps the seconds of the wait; closes off line.</summary>
    public void Refresh(ConnectionPhase phase)
    {
        if (_samples) return;
        if (phase != ConnectionPhase.Online && Open) SetOpen(false);
        if (!Open) return;
        var wait = (int)Math.Ceiling(_risk.CooldownLeft(Clocks.Wall()));
        if (_shownVersion == _risk.Version && _shownWait == wait) return;
        _shownVersion = _risk.Version;
        _shownWait = wait;
        if (_asking is not null && (_risk.On is not null || !Has(_risk.Modes, _asking))) _asking = null;   // answered, or gone
        Draw(_risk.Modes, _risk.On?.Id, wait, _risk.Shown, _risk.Pouch, _risk.PouchSlots, _asking);
    }

    /// <summary>Fills the panel with the longest words it shows (the layout check): two modes, the confirmation and a pouch of long names.</summary>
    public void ShowSamples()
    {
        _samples = true;
        _area.Visible = true;
        const string name = "Extraordinarily Long Mode";
        const string text = "A description as long as a quest's: sixty-six characters in all, here.";
        var risk = "A risk text of two lines: everything in the pouch is lost if you die, and it is banked in a safe zone.";
        var modes = new[] { new RiskModeRecord("a", name, text, risk, "Extraordinarily Long Pouch"), new RiskModeRecord("b", name, text, risk, "Extraordinarily Long Pouch") };
        var pouch = new RiskPouchRecord[6];
        for (var i = 0; i < pouch.Length; i++) pouch[i] = new RiskPouchRecord(UiText.LongestMapNameSample, 99999);
        Draw(modes, "a", 30, modes[0], pouch, 100, "b");
        Place();
    }

    /// <summary>Ends <see cref="ShowSamples"/>.</summary>
    public void ClearSamples()
    {
        _samples = false;
        _area.Visible = false;
        _asking = null;
        _shownVersion = -1;
    }

    /// <summary>True when the list has the mode. A loop, not a lambda: a captured variable here would allocate in every call of <see cref="Refresh"/>, open or not (ARCHITECTURE §9).</summary>
    private static bool Has(IReadOnlyList<RiskModeRecord> modes, string id)
    {
        for (var i = 0; i < modes.Count; i++)
            if (modes[i].Id == id) return true;
        return false;
    }

    private void Ask(string? mode)
    {
        _asking = mode;
        _shownVersion = -1;
        if (_samples) return;
        Refresh(ConnectionPhase.Online);
    }

    private void Draw(IReadOnlyList<RiskModeRecord> modes, string? on, int wait, RiskModeRecord? shown, IReadOnlyList<RiskPouchRecord> pouch, int slots, string? asking)
    {
        _title.Text = shown?.Name ?? UiText.RiskButton;
        _empty.Visible = modes.Count == 0;
        var asked = asking is null ? null : modes.FirstOrDefault(m => m.Id == asking);
        _ask.Visible = asked is not null;
        if (asked is not null)
        {
            _askTitle.Text = UiText.RiskAsk(asked.Name);
            _askText.Text = asked.RiskText;
        }
        _modes.Visible = modes.Count > 0 && (asked is null || _samples);   // the samples show both at once: the fullest panel
        while (_rows.Count < modes.Count)
        {
            var row = new Row(this, _tap, _interactive);
            row.Apply(_dp, _target);
            _modes.AddChild(row.Root);
            _rows.Add(row);
        }
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            row.Root.Visible = i < modes.Count;
            if (i >= modes.Count) continue;
            var mode = modes[i];
            var isOn = mode.Id == on;
            row.Id = mode.Id;
            row.On = isOn;
            row.Name.Text = mode.Name;
            row.State.Visible = isOn;
            row.Line.Text = mode.Description;
            row.Toggle.Visible = isOn || on is null;   // one mode at a time: the others have nothing to press
            row.Toggle.Disabled = wait > 0;
            row.Toggle.Text = wait > 0 ? UiText.RiskWait(wait) : isOn ? UiText.RiskSwitchOff : UiText.RiskSwitchOn;
        }
        _pouchTitle.Visible = _pouchRule.Visible = _pouchList.Visible = shown is not null;
        if (shown is null) return;
        _pouchTitle.Text = UiText.RiskPouchTitle(shown.PouchName, pouch.Count, slots);
        if (pouch.Count == 0)
        {
            _pouchList.Text = UiText.RiskPouchEmpty;
            return;
        }
        var lines = new System.Text.StringBuilder();
        for (var i = 0; i < pouch.Count; i++)
        {
            if (i > 0) lines.Append('\n');
            lines.Append(UiText.RiskPouchLine(_bundle?.NameOf(pouch[i].ItemId) ?? pouch[i].ItemId, pouch[i].Quantity));
        }
        _pouchList.Text = lines.ToString();
    }

    private void Pressed(Row row)
    {
        if (_samples || row.Id is not { } id) return;
        if (row.On) _session.ToggleRisk(id, false);   // nothing is taken by switching off: no question
        else Ask(id);
    }

    /// <summary>The panel centred in the safe area, as the queue panel is.</summary>
    private void Place()
    {
        var margin = _dp(8);
        var width = Mathf.Min(_dp(PanelMaxWidthDp), _safeSize.X - 2 * margin);
        var height = Mathf.Max(2 * _target + 3 * _dp(6) + 2 * _dp(8) + _dp(40), _safeSize.Y - 2 * margin);
        _area.Position = new Vector2((_safeSize.X - width) / 2, margin);
        _area.Size = new Vector2(width, height);
        _panel.CustomMinimumSize = new Vector2(width, height);
        _panel.Position = Vector2.Zero;
        _panel.Size = new Vector2(width, height);
    }

    /// <summary>One mode: its name with ON beside it, what it gives, and the switch.</summary>
    private sealed class Row
    {
        public readonly HBoxContainer Root = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
        public readonly VBoxContainer Text = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        public readonly HBoxContainer Top = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
        public readonly Label Name = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        public readonly Label State = new() { Text = UiText.RiskOn, Visible = false };
        public readonly Label Line = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        public readonly Button Toggle = new() { Text = UiText.RiskSwitchOn };
        public string? Id;
        public bool On;

        public Row(RiskPanel panel, Action tap, List<Control> interactive)
        {
            Line.AddThemeColorOverride("font_color", Muted);
            State.AddThemeColorOverride("font_color", Gold);
            Top.AddChild(Name);
            Top.AddChild(State);
            Text.AddChild(Top);
            Text.AddChild(Line);
            Root.AddChild(Text);
            Root.AddChild(Toggle);
            Toggle.Pressed += () => { tap(); panel.Pressed(this); };
            interactive.Add(Toggle);
        }

        public void Apply(Func<double, float> dp, float target)
        {
            Root.AddThemeConstantOverride("separation", Mathf.RoundToInt(dp(6)));
            Top.AddThemeConstantOverride("separation", Mathf.RoundToInt(dp(6)));
            Text.AddThemeConstantOverride("separation", 0);
            Name.CustomMinimumSize = new Vector2(dp(60), 0);
            Toggle.CustomMinimumSize = new Vector2(dp(112), target);
        }
    }
}
