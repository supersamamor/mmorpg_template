using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
using Game.Client.Core.War;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// Guild wars on screen (T-1026, ARCHITECTURE §7.4), in the queue panel's style:
/// <list type="bullet">
/// <item><b>The panel</b>, opened by Guild war in the guild panel: whose guild this character fights for and whether it may sign it up; then a row per war: its
/// name, where it stands (the time until the sign-up, the sign-up's or the match's time left, counted by the second while it shows), the guild's own part (signed
/// up or not, the other guild, the team by name and shape, how many of each side are inside), and one button: Sign up or Withdraw for the leader during the
/// sign-up, Join while the guild's match runs, Leave inside it. The server is asked again every few seconds while the panel is open.</item>
/// <item><b>The score line</b>, at the top of the safe area while the character is inside a match: both scores with each team's name and shape, the score that
/// wins, the time left, and who holds each capture point (a letter and the holder's shape; "!" when both teams stand in it). It takes no touch.</item>
/// <item><b>The result</b>, in the score line's place when the match has ended: the outcome, the score and what the character was paid, with OK.</item>
/// </list>
/// A team is always named with its shape (Blue ●, Orange ■): never by colour alone. Words come from <see cref="UiText"/>. It redraws only when the war book's
/// version moves or a second passes.
/// </summary>
public sealed class WarPanel
{
    private const double PanelMaxWidthDp = 460;
    private const double LookEverySeconds = 4;
    private static readonly Color Gold = UiSkin.C(UiTokens.Navy);   // T-1046: emphasised text on paper (was gold on a dark panel)
    private static readonly Color Muted = UiSkin.C(UiTokens.Mute);   // T-1046: muted text on paper

    private readonly ClientSession _session;
    private readonly WarBook _war;
    private readonly DisplayBundle? _bundle;
    private readonly List<Control> _interactive;
    private readonly Action _tap;

    private readonly Control _area = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly PanelContainer _panel = new() { MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly StyleBoxFlat _panelStyle = UiSkin.PaperBox();
    private readonly VBoxContainer _box = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly HBoxContainer _head = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _title = new() { Text = UiText.WarTitle, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
    private readonly Button _close = new() { Text = UiText.Close };
    private readonly Label _status = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _list = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Label _empty = new() { Text = UiText.WarLoading, AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly List<Row> _rows = new();

    private readonly PanelContainer _strip = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly StyleBoxFlat _stripStyle = UiSkin.CreamBox();
    private readonly HBoxContainer _stripRow = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _stripText = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Button _ok = new() { Text = UiText.WarResultOk, Visible = false };

    private int _shownVersion = -1;
    private long _shownSecond = -1;
    private int _stripVersion = -1;
    private long _stripSecond = -1;
    private double _lookedAt = double.MinValue;
    private Func<double, float> _dp = dp => (float)dp;
    private float _target = 48;
    private float _stripTop;
    private Vector2 _safeSize;
    private bool _samples;

    /// <summary>Builds the panel (closed) and the score line (hidden) into <paramref name="safe"/>; <paramref name="bundle"/> names the items and the currency of a reward.</summary>
    public WarPanel(Control safe, ClientSession session, DisplayBundle? bundle, List<Control> interactive, Action tap)
    {
        _session = session;
        _war = session.War;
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
        _box.AddChild(_status);
        _scroll.AddChild(_list);
        _box.AddChild(_scroll);
        _list.AddChild(_empty);

        safe.AddChild(_strip);
        _strip.AddThemeStyleboxOverride("panel", _stripStyle);
        UiSkin.OnPaper(_strip);   // T-1046: ink text on paper
        _strip.AddChild(_stripRow);
        _stripRow.AddChild(_stripText);
        _stripRow.AddChild(_ok);

        _close.Pressed += () => { _tap(); SetOpen(false); };
        _ok.Pressed += () => { _tap(); _war.DismissResult(); };
        foreach (var control in new Control[] { _panel, _close, _ok }) _interactive.Add(control);
    }

    /// <summary>True while the panel is open.</summary>
    public bool Open => _area.Visible;

    /// <summary>Close.</summary>
    public Button CloseButton => _close;

    /// <summary>The result's OK.</summary>
    public Button OkButton => _ok;

    /// <summary>True while the score line (or the result) shows.</summary>
    public bool StripShown => _strip.Visible;

    /// <summary>How tall the score line is, for what is placed under it (canvas units); 0 while hidden.</summary>
    public float StripHeight => _strip.Visible ? _strip.Size.Y + _dp(6) : 0;

    /// <summary>The score line's words (for the scripted run).</summary>
    public string StripText => _stripText.Text;

    /// <summary>The button on the row of war <paramref name="id"/>, or null when that row has none now.</summary>
    public Button? ActionOf(string id) => _rows.FirstOrDefault(r => r.Root.Visible && r.Id == id && r.Action.Visible)?.Action;

    /// <summary>What that button does now: its words.</summary>
    public string? ActionTextOf(string id) => ActionOf(id)?.Text;

    /// <summary>The panel as drawn (for the scripted run): the status and each row's lines.</summary>
    public string Text => string.Join(" | ", new[] { _status.Text }
        .Concat(_rows.Where(r => r.Root.Visible).Select(r => r.Name.Text + ": " + r.Line.Text + (r.Own.Visible ? " [" + r.Own.Text + "]" : string.Empty) + (r.Action.Visible ? " <" + r.Action.Text + ">" : string.Empty)))
        .Where(t => t.Length > 0));

    /// <summary>Where the score line's top is, below the safe area's (canvas units): under the prompts above it.</summary>
    public void SetStripTop(float top)
    {
        if (Mathf.IsEqualApprox(top, _stripTop)) return;
        _stripTop = top;
        Place();
    }

    /// <summary>Opens or closes the panel; opening asks the server how the wars stand.</summary>
    public void SetOpen(bool open)
    {
        if (open == _area.Visible) return;
        _area.Visible = open;
        _shownVersion = -1;
        if (open && !_samples)
        {
            _session.LookAtWars();
            _lookedAt = Clocks.Wall();
        }
        Refresh(ConnectionPhase.Online);
    }

    /// <summary>Lays the panel and the score line out for the HUD's safe area (canvas units).</summary>
    public void ApplyMetrics(Func<double, float> dp, float target, Vector2 safeSize)
    {
        _dp = dp;
        _target = target;
        _safeSize = safeSize;
        var gap = Mathf.RoundToInt(dp(6));
        foreach (var style in new[] { _panelStyle, _stripStyle })
        {
            style.SetContentMarginAll(dp(8));
            style.SetCornerRadiusAll(Mathf.RoundToInt(dp(6)));
        }
        foreach (var box in new BoxContainer[] { _box, _head, _list, _stripRow }) box.AddThemeConstantOverride("separation", gap);
        foreach (var button in new[] { _close, _ok }) button.CustomMinimumSize = new Vector2(dp(72), target);
        foreach (var row in _rows) row.Apply(dp, target);
        Place();
        _shownVersion = -1;
        _stripVersion = -1;
        if (_samples) ShowSamples();   // the layout check: laid out again for this screen
    }

    /// <summary>Redraws from the war book when it changed, keeps the seconds, and asks again now and then while open; hides everything off line.</summary>
    public void Refresh(ConnectionPhase phase)
    {
        var online = phase == ConnectionPhase.Online || _samples;
        if (!online && Open) SetOpen(false);
        if (_samples) return;
        var now = Clocks.Wall();
        var shown = online && (_war.InMatch || _war.Result is not null);
        if (shown != _strip.Visible)
        {
            _strip.Visible = shown;
            _stripVersion = -1;
        }
        if (shown)
        {
            var left = _war.SecondsLeft(now);
            if (_stripVersion != _war.Version || _stripSecond != left)
            {
                _stripVersion = _war.Version;
                _stripSecond = left;
                var result = _war.Result;
                _ok.Visible = result is not null;
                _stripText.Text = result is null
                    ? UiText.WarScore(_war.Team, _war.First, _war.Second, _war.Target, left, _war.Points)
                    : UiText.WarResult(result.Outcome, result.Team, result.First, result.Second, result.Reward, result.Currency, _bundle?.CurrencyName ?? string.Empty, ItemsOf(result));
            }
        }
        if (!Open) return;
        if (now - _lookedAt >= LookEverySeconds)
        {
            _lookedAt = now;
            _session.LookAtWars();
        }
        var second = (long)now;
        if (_shownVersion == _war.Version && _shownSecond == second) return;
        _shownVersion = _war.Version;
        _shownSecond = second;
        DrawBook(now);
    }

    /// <summary>Apart from <see cref="Refresh"/>, so the closure over the time is made only when the panel is drawn again, not on every frame (ARCHITECTURE section 9).</summary>
    private void DrawBook(double now) => Draw(_war.Known, _war.Guild, _war.Leader, _war.Wars, i => _war.PhaseSeconds(i, now), _war.InMatch);

    private IReadOnlyList<string> ItemsOf(WarResultMessage result)
    {
        if (result.Items.Count == 0) return [];
        var names = new string[result.Items.Count];
        for (var i = 0; i < names.Length; i++)
            names[i] = result.Items[i].Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + (_bundle?.Item(result.Items[i].ItemId)?.Name ?? result.Items[i].ItemId);
        return names;
    }

    /// <summary>Fills the panel and the score line with the longest words they show (the layout check): three wars of the longest names, one in each phase, and a result.</summary>
    public void ShowSamples()
    {
        _samples = true;
        _area.Visible = true;
        var name = UiText.LongestMapNameSample;
        var guild = UiText.LongestGuildNameSample;
        var wars = new[]
        {
            new WarRecord("a", name, string.Empty, name, WarPhases.SignUp, 86_399, 20, 99, true),
            new WarRecord("b", name, string.Empty, name, WarPhases.Match, 86_399, 20, 99, false, new WarMatchRecord(guild, WarTeams.Second, 20, 20, true)),
            new WarRecord("c", name, string.Empty, name, WarPhases.Idle, 86_399, 20, 0),
        };
        Draw(true, guild, true, wars, _ => 86_399, true);
        _strip.Visible = true;
        _ok.Visible = true;
        _stripText.Text = UiText.WarResult(WarOutcomes.Loss, WarTeams.Second, 999_999, 999_999, WarRewardStates.BagFull, 999_999, "pesos", ["99 " + UiText.LongestMapNameSample]);
        Place();
    }

    /// <summary>Ends <see cref="ShowSamples"/>.</summary>
    public void ClearSamples()
    {
        _samples = false;
        _area.Visible = false;
        _strip.Visible = false;
        _ok.Visible = false;
        _shownVersion = -1;
        _stripVersion = -1;
    }

    private void Draw(bool known, string? guild, bool leader, IReadOnlyList<WarRecord> wars, Func<int, long> seconds, bool inMatch)
    {
        _status.Text = known ? UiText.WarGuildLine(guild, leader) : string.Empty;
        _empty.Visible = !known || wars.Count == 0;
        _empty.Text = known ? UiText.WarNone : UiText.WarLoading;
        var count = known ? wars.Count : 0;
        while (_rows.Count < count)
        {
            var row = new Row(this, _tap, _interactive);
            row.Apply(_dp, _target);
            _list.AddChild(row.Root);
            _rows.Add(row);
        }
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            row.Root.Visible = i < count;
            if (i >= count) continue;
            var war = wars[i];
            row.Id = war.Id;
            row.Name.Text = war.Name;
            row.Line.Text = UiText.WarPhaseLine(war.Phase, seconds(i), war.Guilds, war.TeamSize, war.MapName);
            row.Own.Text = UiText.WarOwnLine(war, guild is not null);
            row.Own.Visible = row.Own.Text.Length > 0;
            var action = ActionFor(war, guild is not null, leader, inMatch);
            row.Action.Visible = action is not null;
            if (action is not null) row.Action.Text = action;
        }
    }

    /// <summary>The one thing the row's button does now, by its words; null when there is nothing to do. The server decides whether it is done.</summary>
    private static string? ActionFor(WarRecord war, bool inGuild, bool leader, bool inMatch)
    {
        if (!inGuild) return null;
        if (war.Phase == WarPhases.SignUp) return !leader ? null : war.SignedUp ? UiText.WarWithdraw : UiText.WarSignUp;
        if (war.Match is not { Over: false } match) return null;
        return match.Inside ? UiText.WarLeave : inMatch ? null : UiText.WarJoin;
    }

    private void Pressed(string id, string action)
    {
        if (action == UiText.WarSignUp) _session.SignUpForWar(id);
        else if (action == UiText.WarWithdraw) _session.WithdrawFromWar(id);
        else if (action == UiText.WarJoin) _session.JoinWar(id);
        else if (action == UiText.WarLeave) _session.LeaveWar();
        _lookedAt = Clocks.Wall() - LookEverySeconds + 0.5;   // the answer changes the row: ask again in half a second
    }

    /// <summary>The panel centred in the safe area, as the queue panel is; the score line at the top, under the prompts above it.</summary>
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
        _strip.CustomMinimumSize = new Vector2(width, 0);
        _strip.Position = new Vector2((_safeSize.X - width) / 2, margin + _stripTop);
        _strip.Size = new Vector2(width, 0);
    }

    /// <summary>One row: the war's name, where it stands and the guild's part in a column, then the one button.</summary>
    private sealed class Row
    {
        public readonly HBoxContainer Root = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
        public readonly VBoxContainer Text = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        public readonly Label Name = new() { ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        public readonly Label Line = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        public readonly Label Own = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        public readonly Button Action = new() { ClipText = true };
        public string Id = string.Empty;

        public Row(WarPanel panel, Action tap, List<Control> interactive)
        {
            Line.AddThemeColorOverride("font_color", Muted);
            Own.AddThemeColorOverride("font_color", Gold);
            Text.AddChild(Name);
            Text.AddChild(Line);
            Text.AddChild(Own);
            Root.AddChild(Text);
            Root.AddChild(Action);
            Action.Pressed += () => { tap(); panel.Pressed(Id, Action.Text); };
            interactive.Add(Action);
        }

        public void Apply(Func<double, float> dp, float target)
        {
            Root.AddThemeConstantOverride("separation", Mathf.RoundToInt(dp(6)));
            Text.AddThemeConstantOverride("separation", 0);
            Name.CustomMinimumSize = new Vector2(dp(60), 0);
            Action.CustomMinimumSize = new Vector2(dp(96), target);
        }
    }
}
