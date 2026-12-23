using Game.Client.Core;
using Game.Client.Core.DungeonQueue;
using Game.Client.Core.Net;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The dungeon queue on screen (T-1021, ARCHITECTURE §7.4), in the party panel's style:
/// <list type="bullet">
/// <item><b>The panel</b>, opened by Queue in the party panel: the role this character's job fills and where it stands in the queue (the time waited, counted by the
/// second while it shows); what a role in short supply gets, in the content's words; then a row for "any dungeon" and one per dungeon: its name, what a full
/// group is made of and from which level, the roles that are short there now (in words and in the event marks' gold, never by colour alone), and Queue up.
/// A row this character cannot queue for says why instead of the button; while queued the rows say which it is queued for, and Leave queue is in the heading.
/// The server is asked again every few seconds while the panel is open, so the marks follow the queue.</item>
/// <item><b>The match prompt</b>: the dungeon, the seconds left and, for a short role, the bonus's name, with Enter and No; at the top of the safe area, under a
/// party invite and a duo ask; it comes up by itself, and the panel closes for it.</item>
/// </list>
/// Words come from <see cref="UiText"/>. It redraws only when the queue's version moves or a second passes while waiting.
/// </summary>
public sealed class QueuePanel
{
    private const double PanelMaxWidthDp = 460;
    private const double LookEverySeconds = 4;
    private static readonly Color Gold = UiSkin.C(UiTokens.Navy);   // T-1046: emphasised text on paper (was gold on a dark panel)
    private static readonly Color Muted = UiSkin.C(UiTokens.Mute);   // T-1046: muted text on paper

    private readonly ClientSession _session;
    private readonly QueueBook _queue;
    private readonly List<Control> _interactive;
    private readonly Action _tap;

    private readonly Control _area = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly PanelContainer _panel = new() { MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly StyleBoxFlat _panelStyle = UiSkin.PaperBox();
    private readonly VBoxContainer _box = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly HBoxContainer _head = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _title = new() { Text = UiText.QueueTitle, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
    private readonly Button _leave = new() { Text = UiText.QueueLeave };
    private readonly Button _close = new() { Text = UiText.Close };
    private readonly Label _status = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Label _offer = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _list = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Label _empty = new() { Text = UiText.QueueLoading, AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly List<Row> _rows = new();

    private readonly PanelContainer _prompt = new() { MouseFilter = Control.MouseFilterEnum.Stop, Visible = false };
    private readonly StyleBoxFlat _promptStyle = UiSkin.CreamBox();
    private readonly HBoxContainer _promptRow = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _promptText = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Button _accept = new() { Text = UiText.QueueAccept };
    private readonly Button _decline = new() { Text = UiText.QueueDecline };

    private int _shownVersion = -1;
    private long _shownSecond = -1;
    private int _promptSecond = -1;
    private double _lookedAt = double.MinValue;
    private Func<double, float> _dp = dp => (float)dp;
    private float _target = 48;
    private float _promptTop;
    private Vector2 _safeSize;
    private bool _samples;

    /// <summary>Builds the panel (closed) and the prompt (hidden) into <paramref name="safe"/>.</summary>
    public QueuePanel(Control safe, ClientSession session, List<Control> interactive, Action tap)
    {
        _session = session;
        _queue = session.DungeonQueue;
        _interactive = interactive;
        _tap = tap;

        safe.AddChild(_area);
        _area.AddChild(_panel);
        _panel.AddThemeStyleboxOverride("panel", _panelStyle);
        UiSkin.OnPaper(_panel);   // T-1046: ink text on paper
        _panel.AddChild(_box);
        _head.AddChild(_title);
        _head.AddChild(_leave);
        _head.AddChild(_close);
        _box.AddChild(_head);
        _box.AddChild(_status);
        _offer.AddThemeColorOverride("font_color", Gold);
        _box.AddChild(_offer);
        _scroll.AddChild(_list);
        _box.AddChild(_scroll);
        _list.AddChild(_empty);

        safe.AddChild(_prompt);
        _prompt.AddThemeStyleboxOverride("panel", _promptStyle);
        UiSkin.OnPaper(_prompt);   // T-1046: ink text on paper
        _prompt.AddChild(_promptRow);
        _promptRow.AddChild(_promptText);
        _promptRow.AddChild(_accept);
        _promptRow.AddChild(_decline);

        _close.Pressed += () => { _tap(); SetOpen(false); };
        _leave.Pressed += () => { _tap(); _session.LeaveQueue(); };
        _accept.Pressed += () => { _tap(); _session.AnswerQueue(true); };
        _decline.Pressed += () => { _tap(); _session.AnswerQueue(false); };
        foreach (var control in new Control[] { _panel, _close, _leave, _prompt, _accept, _decline }) _interactive.Add(control);
    }

    /// <summary>True while the panel is open.</summary>
    public bool Open => _area.Visible;

    /// <summary>Close.</summary>
    public Button CloseButton => _close;

    /// <summary>Leave queue, in the heading.</summary>
    public Button LeaveButton => _leave;

    /// <summary>The match prompt's Enter.</summary>
    public Button AcceptButton => _accept;

    /// <summary>The match prompt's No.</summary>
    public Button DeclineButton => _decline;

    /// <summary>True while the match prompt shows.</summary>
    public bool PromptShown => _prompt.Visible;

    /// <summary>The prompt's words (for the scripted run).</summary>
    public string PromptText => _promptText.Text;

    /// <summary>Queue up on the row of the dungeon <paramref name="id"/> (null: the "any dungeon" row), or null when that row has none now.</summary>
    public Button? JoinButtonOf(string? id) => _rows.FirstOrDefault(r => r.Root.Visible && r.Id == id && r.Join.Visible)?.Join;

    /// <summary>The panel as drawn (for the scripted run): the status, the offer and each row's lines.</summary>
    public string Text => string.Join(" | ", new[] { _status.Text, _offer.Visible ? _offer.Text : string.Empty }
        .Concat(_rows.Where(r => r.Root.Visible).Select(r => r.Name.Text + ": " + r.Line.Text + (r.Mark.Visible ? " [" + r.Mark.Text + "]" : string.Empty)))
        .Where(t => t.Length > 0));

    /// <summary>Where the prompt's top is, below the safe area's (canvas units): under a party invite's and a duo ask's prompt.</summary>
    public void SetPromptTop(float top)
    {
        if (Mathf.IsEqualApprox(top, _promptTop)) return;
        _promptTop = top;
        Place();
    }

    /// <summary>Opens or closes the panel; opening asks the server how the queue stands.</summary>
    public void SetOpen(bool open)
    {
        if (open == _area.Visible) return;
        _area.Visible = open;
        _shownVersion = -1;
        if (open && !_samples)
        {
            _session.LookAtQueue();
            _lookedAt = Clocks.Wall();
        }
        Refresh(ConnectionPhase.Online);
    }

    /// <summary>Lays the panel and the prompt out for the HUD's safe area (canvas units).</summary>
    public void ApplyMetrics(Func<double, float> dp, float target, Vector2 safeSize)
    {
        _dp = dp;
        _target = target;
        _safeSize = safeSize;
        var gap = Mathf.RoundToInt(dp(6));
        foreach (var style in new[] { _panelStyle, _promptStyle })
        {
            style.SetContentMarginAll(dp(8));
            style.SetCornerRadiusAll(Mathf.RoundToInt(dp(6)));
        }
        foreach (var box in new BoxContainer[] { _box, _head, _list, _promptRow }) box.AddThemeConstantOverride("separation", gap);
        foreach (var button in new[] { _close, _accept, _decline }) button.CustomMinimumSize = new Vector2(dp(72), target);
        _leave.CustomMinimumSize = new Vector2(dp(104), target);
        foreach (var row in _rows) row.Apply(dp, target);
        Place();
        _shownVersion = -1;
        _promptSecond = -1;
        if (_samples) ShowSamples();   // the layout check: laid out again for this screen
    }

    /// <summary>Redraws from the queue when it changed, keeps the waiting time and the prompt's seconds, and asks again now and then while open; hides everything off line.</summary>
    public void Refresh(ConnectionPhase phase)
    {
        var online = phase == ConnectionPhase.Online || _samples;
        if (!online && Open) SetOpen(false);
        var match = _queue.Match;
        _prompt.Visible = online && (match is not null || _samples);
        if (_samples) return;
        var now = Clocks.Wall();
        if (match is not null)
        {
            if (Open) SetOpen(false);   // the prompt takes the panel's place: the question is the one thing to answer now
            var left = (int)Math.Ceiling(match.EndsAt - now);
            if (left != _promptSecond)
            {
                _promptSecond = left;
                _promptText.Text = UiText.QueueMatch(match.Name, left, match.Bonus ? _queue.Offer?.Name : null);
            }
        }
        if (!Open) return;
        if (now - _lookedAt >= LookEverySeconds)
        {
            _lookedAt = now;
            _session.LookAtQueue();   // the marks follow the queue: a short role is short only while few of it wait
        }
        var second = _queue.Queued ? (long)_queue.Waited(now) : -1;
        if (_shownVersion == _queue.Version && _shownSecond == second) return;
        if (_shownVersion != _queue.Version) Draw(_queue.Known, _queue.State, _queue.Dungeons, _queue.Offer);
        _shownVersion = _queue.Version;
        _shownSecond = second;
        _status.Text = _queue.Known ? UiText.QueueStatus(_queue.Role, _queue.State, _queue.Waited(now)) : string.Empty;
    }

    /// <summary>Fills the panel and the prompt with the longest words they show (the layout check): three dungeons of the longest names, every role short, one closed, queued.</summary>
    public void ShowSamples()
    {
        _samples = true;
        _area.Visible = true;
        var name = UiText.LongestMapNameSample;
        var needs = new[] { new QueueSlotRecord(JobRoles.Tank, 1), new QueueSlotRecord(JobRoles.Healer, 1), new QueueSlotRecord(JobRoles.Support, 1), new QueueSlotRecord(QueueSlotRoles.Any, 2) };
        var every = JobRoles.All.Ordered.ToArray();
        var offer = new QueueBonusRecord("Hazard Pay", "Urgent hiring: +30% pay and loot on this run.");
        Draw(true, QueueStates.Idle, new[]
        {
            new QueueDungeonRecord("a", name, needs, 10, 99, every, false, null),
            new QueueDungeonRecord("b", name, needs, 10, 99, every, false, QueueReasons.LockedOut),
            new QueueDungeonRecord("c", name, needs, 10, 99, every, true, null),
        }, offer);
        _leave.Visible = true;
        _status.Text = UiText.QueueStatus(JobRoles.Support, QueueStates.Queued, 59 * 60 + 59);
        _prompt.Visible = true;
        _promptText.Text = UiText.QueueMatch(name, 30, offer.Name);
        Place();
    }

    /// <summary>Ends <see cref="ShowSamples"/>.</summary>
    public void ClearSamples()
    {
        _samples = false;
        _area.Visible = false;
        _prompt.Visible = false;
        _shownVersion = -1;
        _promptSecond = -1;
    }

    private void Draw(bool known, string state, IReadOnlyList<QueueDungeonRecord> dungeons, QueueBonusRecord? offer)
    {
        var idle = state == QueueStates.Idle;
        _leave.Visible = !idle;
        _offer.Visible = known && offer is not null && dungeons.Count > 0;
        if (offer is not null) _offer.Text = UiText.QueueOffer(offer.Name, offer.Text);
        _empty.Visible = !known || dungeons.Count == 0;
        _empty.Text = known ? UiText.QueueNone : UiText.QueueLoading;
        var count = known && dungeons.Count > 0 ? dungeons.Count + 1 : 0;   // the first row is "any dungeon"
        while (_rows.Count < count)
        {
            var row = new Row(_session, _tap, _interactive);
            row.Apply(_dp, _target);
            _list.AddChild(row.Root);
            _rows.Add(row);
        }
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            row.Root.Visible = i < count;
            if (i >= count) continue;
            if (i == 0)
            {
                row.Id = null;
                row.Name.Text = UiText.QueueAny;
                row.Line.Text = UiText.QueueAnyLine;
                row.Mark.Visible = false;
                row.Join.Visible = idle && dungeons.Any(d => d.Closed is null);
                row.State.Visible = false;
                continue;
            }
            var dungeon = dungeons[i - 1];
            row.Id = dungeon.Id;
            row.Name.Text = dungeon.Name;
            row.Line.Text = UiText.QueueNeeds(dungeon.Needs, dungeon.MinLevel, dungeon.MaxLevel);
            row.Mark.Text = UiText.QueueShort(dungeon.Short, offer?.Name);
            row.Mark.Visible = row.Mark.Text.Length > 0;
            row.Join.Visible = idle && dungeon.Closed is null;
            row.State.Text = dungeon.Queued ? UiText.QueueQueued : dungeon.Closed is { } why && idle ? UiText.QueueClosed(why) : string.Empty;
            row.State.Visible = row.State.Text.Length > 0;
        }
    }

    /// <summary>The panel centred in the safe area, as the party panel is; the prompt at the top, under the prompts above it.</summary>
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
        _prompt.CustomMinimumSize = new Vector2(width, 0);
        _prompt.Position = new Vector2((_safeSize.X - width) / 2, margin + _promptTop);
        _prompt.Size = new Vector2(width, 0);
    }

    /// <summary>One row: the name, the group's line and the short roles' mark in a column, then Queue up or the word that says why not.</summary>
    private sealed class Row
    {
        public readonly HBoxContainer Root = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
        public readonly VBoxContainer Text = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        public readonly Label Name = new() { ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        public readonly Label Line = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        public readonly Label Mark = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        public readonly Label State = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        public readonly Button Join = new() { Text = UiText.QueueJoin };
        public string? Id;

        public Row(ClientSession session, Action tap, List<Control> interactive)
        {
            Line.AddThemeColorOverride("font_color", Muted);
            Mark.AddThemeColorOverride("font_color", Gold);
            Text.AddChild(Name);
            Text.AddChild(Line);
            Text.AddChild(Mark);
            Root.AddChild(Text);
            Root.AddChild(State);
            Root.AddChild(Join);
            Join.Pressed += () => { tap(); session.JoinQueue(Id); };
            interactive.Add(Join);
        }

        public void Apply(Func<double, float> dp, float target)
        {
            Root.AddThemeConstantOverride("separation", Mathf.RoundToInt(dp(6)));
            Text.AddThemeConstantOverride("separation", 0);
            Name.CustomMinimumSize = new Vector2(dp(60), 0);
            State.CustomMinimumSize = new Vector2(dp(96), 0);
            Join.CustomMinimumSize = new Vector2(dp(96), target);
        }
    }
}
