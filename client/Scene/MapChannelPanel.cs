using Game.Client.Core;
using Game.Client.Core.Channels;
using Game.Client.Core.Net;
using Game.Shared.Protocol;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The channels of a hub map on screen (T-1025, ARCHITECTURE §7.4), in the dungeon queue panel's style. Opened by the channel button in the full map's
/// heading, which shows on a map with channels only: where the character is and how long until it may switch again; then a row per open channel: its
/// name, how full it is, who of the reader's party and whether its duo partner is on it (in words and in the event marks' gold, never by colour alone), and
/// Switch, or "You are here" or "Full" in the button's place. The server is asked again every few seconds while the panel is open, so the counts follow the
/// crowd. It only sends the two intents through <see cref="ClientSession"/>: the server decides, and what changes comes back from it. Words come from
/// <see cref="UiText"/>. It redraws only when the book's version moves or a second of the wait passes, does nothing while closed, and closes when the
/// character leaves the channeled map.
/// </summary>
public sealed class MapChannelPanel
{
    private const double PanelMaxWidthDp = 420;
    private const double LookEverySeconds = 4;
    private static readonly Color Gold = UiSkin.C(UiTokens.Navy);   // T-1046: emphasised text on paper (was gold on a dark panel)
    private static readonly Color Muted = UiSkin.C(UiTokens.Mute);   // T-1046: muted text on paper

    private readonly ClientSession _session;
    private readonly ChannelBook _channels;
    private readonly List<Control> _interactive;
    private readonly Action _tap;

    private readonly Control _area = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly PanelContainer _panel = new() { MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly StyleBoxFlat _panelStyle = UiSkin.PaperBox();
    private readonly VBoxContainer _box = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly HBoxContainer _head = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _title = new() { Text = UiText.ChannelTitle, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
    private readonly Button _close = new() { Text = UiText.Close };
    private readonly Label _status = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _list = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly List<Row> _rows = new();

    private int _shownVersion = -1;
    private int _shownWait = -1;
    private double _lookedAt = double.MinValue;
    private Func<double, float> _dp = dp => (float)dp;
    private float _target = 48;
    private Vector2 _safeSize;
    private bool _samples;

    /// <summary>Builds the panel (closed) into <paramref name="safe"/>.</summary>
    public MapChannelPanel(Control safe, ClientSession session, List<Control> interactive, Action tap)
    {
        _session = session;
        _channels = session.Channels;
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
        _box.AddChild(_status);
        _scroll.AddChild(_list);
        _box.AddChild(_scroll);

        _close.Pressed += () => { _tap(); SetOpen(false); };
        foreach (var control in new Control[] { _panel, _close }) _interactive.Add(control);
    }

    /// <summary>True while the panel is open.</summary>
    public bool Open => _area.Visible;

    /// <summary>Close.</summary>
    public Button CloseButton => _close;

    /// <summary>Switch on the row of channel <paramref name="number"/>, or null when that row has none now (it is the own channel, full, or not listed).</summary>
    public Button? SwitchButtonOf(int number) => _rows.FirstOrDefault(r => r.Root.Visible && r.Number == number && r.Switch.Visible)?.Switch;

    /// <summary>The panel as drawn (for the scripted run): the status and each row's lines.</summary>
    public string Text => string.Join(" | ", new[] { _status.Text }
        .Concat(_rows.Where(r => r.Root.Visible).Select(r => r.Name.Text + ": " + r.Line.Text + (r.Mark.Visible ? " [" + r.Mark.Text + "]" : string.Empty) + (r.State.Visible ? " (" + r.State.Text + ")" : string.Empty)))
        .Where(t => t.Length > 0));

    /// <summary>Opens or closes the panel; opening asks the server how the channels stand. It opens on a map with channels only.</summary>
    public void SetOpen(bool open)
    {
        open &= _channels.Channeled || _samples;
        if (open == _area.Visible) return;
        _area.Visible = open;
        _shownVersion = -1;
        if (open && !_samples)
        {
            _session.LookAtChannels();
            _lookedAt = Clocks.Wall();
        }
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
        foreach (var box in new BoxContainer[] { _box, _head, _list }) box.AddThemeConstantOverride("separation", gap);
        _close.CustomMinimumSize = new Vector2(dp(72), target);
        foreach (var row in _rows) row.Apply(dp, target);
        Place();
        _shownVersion = -1;
        if (_samples) ShowSamples();   // the layout check: laid out again for this screen
    }

    /// <summary>Redraws from the book when it changed, keeps the seconds of the wait, and asks again now and then while open; closes off line and off a channeled map.</summary>
    public void Refresh(ConnectionPhase phase)
    {
        if (_samples) return;
        if ((phase != ConnectionPhase.Online || !_channels.Channeled) && Open) SetOpen(false);
        if (!Open) return;
        var now = Clocks.Wall();
        if (now - _lookedAt >= LookEverySeconds)
        {
            _lookedAt = now;
            _session.LookAtChannels();   // the counts follow the crowd
        }
        var wait = (int)Math.Ceiling(_channels.CooldownLeft(now));
        if (_shownVersion == _channels.Version && _shownWait == wait) return;
        if (_shownVersion != _channels.Version) Draw(_channels.Channels, _channels.Current, _channels.Capacity);
        _shownVersion = _channels.Version;
        _shownWait = wait;
        _status.Text = UiText.ChannelStatus(_channels.Current, wait);
    }

    /// <summary>Fills the panel with the most it shows (the layout check): six channels with the longest lines, one the own, one full, the wait running.</summary>
    public void ShowSamples()
    {
        _samples = true;
        _area.Visible = true;
        var channels = new ChannelRecord[Game.Shared.World.ChannelRules.MaxChannels];
        for (var i = 0; i < channels.Length; i++) channels[i] = new ChannelRecord(i + 1, i == 2 ? 1000 : 999, 49, true);
        Draw(channels, 2, 1000);
        _status.Text = UiText.ChannelStatus(20, 86_400);
        Place();
    }

    /// <summary>Ends <see cref="ShowSamples"/>.</summary>
    public void ClearSamples()
    {
        _samples = false;
        _area.Visible = false;
        _shownVersion = -1;
    }

    private void Draw(IReadOnlyList<ChannelRecord> channels, int current, int capacity)
    {
        while (_rows.Count < channels.Count)
        {
            var row = new Row(_session, _tap, _interactive);
            row.Apply(_dp, _target);
            _list.AddChild(row.Root);
            _rows.Add(row);
        }
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            row.Root.Visible = i < channels.Count;
            if (i >= channels.Count) continue;
            var channel = channels[i];
            var here = channel.Number == current;
            var full = !here && channel.Players >= capacity;
            row.Number = channel.Number;
            row.Name.Text = UiText.ChannelName(channel.Number);
            row.Line.Text = UiText.ChannelLoad(channel.Players, capacity);
            row.Mark.Text = UiText.ChannelFriends(channel.Party, channel.Duo);
            row.Mark.Visible = row.Mark.Text.Length > 0;
            row.Switch.Visible = !here && !full;
            row.State.Text = here ? UiText.ChannelHere : full ? UiText.ChannelFull : string.Empty;
            row.State.Visible = row.State.Text.Length > 0;
        }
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

    /// <summary>One row: the name, how full and who is there in a column, then Switch or the word that says why not.</summary>
    private sealed class Row
    {
        public readonly HBoxContainer Root = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
        public readonly VBoxContainer Text = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        public readonly Label Name = new() { ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        public readonly Label Line = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        public readonly Label Mark = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        public readonly Label State = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        public readonly Button Switch = new() { Text = UiText.ChannelSwitch };
        public int Number;

        public Row(ClientSession session, Action tap, List<Control> interactive)
        {
            Line.AddThemeColorOverride("font_color", Muted);
            Mark.AddThemeColorOverride("font_color", Gold);
            Text.AddChild(Name);
            Text.AddChild(Line);
            Text.AddChild(Mark);
            Root.AddChild(Text);
            Root.AddChild(State);
            Root.AddChild(Switch);
            Switch.Pressed += () => { tap(); session.SwitchChannel(Number); };
            interactive.Add(Switch);
        }

        public void Apply(Func<double, float> dp, float target)
        {
            Root.AddThemeConstantOverride("separation", Mathf.RoundToInt(dp(6)));
            Text.AddThemeConstantOverride("separation", 0);
            Name.CustomMinimumSize = new Vector2(dp(60), 0);
            State.CustomMinimumSize = new Vector2(dp(112), 0);   // "You are here" on one line
            Switch.CustomMinimumSize = new Vector2(dp(112), target);
        }
    }
}
