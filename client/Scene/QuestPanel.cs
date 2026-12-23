using Game.Client.Core;
using Game.Client.Core.Autopilot;
using Game.Client.Core.Bundle;
using Game.Client.Core.Quests;
using Game.Shared.Vocabulary;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The quest log (T-602, ARCHITECTURE §7.4): every active quest with its current step's text (from the display bundle) and the server's counters, and the completed
/// quests. Code-built Godot controls inside the HUD's safe area, sized in dp times the UI scale like the stats panel (every button at least the touch target). Each
/// active quest has Track (the HUD's tracker follows it) and Abandon, which asks once more before it sends <c>abandon_quest</c>. It decides nothing: counts, steps and
/// completion are the server's. It rebuilds its rows only when the quest book's <c>Version</c> moves, and does nothing while closed.
/// </summary>
public sealed class QuestPanel
{
    private const double PanelMaxWidthDp = 680;

    private readonly ClientSession _session;
    private readonly DisplayBundle _bundle;
    private readonly List<Control> _interactive;
    private readonly Action _tap;
    private readonly Func<double> _wallNow;   // the clock the track book was given: for "starts over in"
    private readonly CenterContainer _center = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly PanelContainer _panel = new() { MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly StyleBoxFlat _panelStyle = UiSkin.PaperBox();
    private readonly VBoxContainer _box = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _title = Wrapped(UiText.QuestLogTitle);
    private readonly Button _close = new() { Text = UiText.Close };
    // The daily checklist (T-1016) is the log's second page: this button, named after the track by the server, turns to it and back. It shows only when the server has sent a track.
    private readonly Button _trackButton = new()
    {
        Visible = false, AutowrapMode = TextServer.AutowrapMode.Off, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
    };
    private readonly List<(Button Button, string Track, int Points)> _claimButtons = new();
    private readonly List<(Button Button, string Track)> _voucherButtons = new();
    private bool _checklist;
    private string? _confirmingVoucher;   // the track whose voucher button was pressed once
    private int _shownTracks = -1;
    private bool _shownChecklist;
    // The autopilot controls (T-605) are pinned under the title, outside the scroll: the ticks are in the rows, Start and Stop are always in reach.
    private readonly VBoxContainer _autoBox = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    // One line, trimmed with an ellipsis: it is pinned outside the scroll, so a long run order must not grow the panel past the safe area (the log's rows have the full names).
    private readonly Label _autoLine = new()
    {
        Text = UiText.AutopilotNothingTicked, AutowrapMode = TextServer.AutowrapMode.Off, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        MouseFilter = Control.MouseFilterEnum.Ignore,
    };
    private readonly HBoxContainer _autoButtons = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Button _start = new() { Text = UiText.AutopilotStart };
    private readonly Button _stop = new() { Text = UiText.AutopilotStop };
    // Auto-battle (T-811): a second row under Start and Stop, where the autopilot is already started. The HUD has no room for a toggle on a 360 dp phone at 1.5x (ADR-002 row 526);
    // the indicator stops either kind of run. Start fights around where the character stands and closes the log; the button beside it picks what it fights.
    private readonly HBoxContainer _battleButtons = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Button _battle = new() { Text = UiText.AutoBattleStart };
    private readonly Button _battleFilter = new()
    {
        AutowrapMode = TextServer.AutowrapMode.Off, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
    };
    private readonly List<(Button Tick, Button? Earlier, Button? Later, string Quest)> _autopilotRows = new();
    private int _shownAutopilot = -1;
    private bool _shownDead;
    private bool _shownOnline;
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _content = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly List<Control> _rows = new();
    private readonly List<Button> _rowButtons = new();
    private readonly List<(Button Track, Button Abandon, string Quest)> _questButtons = new();
    private string? _confirming;   // the quest whose Abandon was pressed once
    private int _shownVersion = -1;
    private bool _samples;
    private float _target = 48;
    private float _width = 400;
    private Func<double, float> _dp = d => (float)d;
    private Vector2 _safeSize;

    /// <summary>Builds the panel (closed) under <paramref name="parent"/>; every button it makes goes into <paramref name="interactive"/>.</summary>
    public QuestPanel(Control parent, ClientSession session, DisplayBundle bundle, List<Control> interactive, Action tap, Func<double>? wallNow = null)
    {
        _wallNow = wallNow ?? (() => 0);
        _session = session;
        _bundle = bundle;
        _interactive = interactive;
        _tap = tap;
        _center.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        parent.AddChild(_center);
        _center.AddChild(_panel);
        _panel.AddChild(_box);
        _panel.AddThemeStyleboxOverride("panel", _panelStyle);
        UiSkin.OnPaper(_panel);   // T-1046: ink text on paper

        var header = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(_title);
        header.AddChild(_trackButton);
        header.AddChild(_close);
        _trackButton.Pressed += () => { _tap(); ShowChecklist(!_checklist); };
        _interactive.Add(_trackButton);
        _box.AddChild(header);
        _box.AddChild(_autoBox);
        _autoBox.AddChild(_autoLine);
        _autoBox.AddChild(_autoButtons);
        _autoButtons.AddChild(_start);
        _autoButtons.AddChild(_stop);
        _start.Pressed += () => { _tap(); _session.StartAutopilot(); };
        _stop.Pressed += () => { _tap(); _session.StopAutopilot(); };
        _interactive.Add(_start);
        _interactive.Add(_stop);
        _autoBox.AddChild(_battleButtons);
        _battleButtons.AddChild(_battle);
        _battleButtons.AddChild(_battleFilter);
        _battle.Pressed += () =>
        {
            _tap();
            if (_session.StartAutoBattle()) SetOpen(false);   // the fight is around the character: the log would hide it
        };
        _battleFilter.Pressed += () => { _tap(); _session.Autopilot.CycleBattleFilter(); };
        _interactive.Add(_battle);
        _interactive.Add(_battleFilter);
        _box.AddChild(_scroll);
        _scroll.AddChild(_content);
        _close.Pressed += () => { _tap(); SetOpen(false); };
        _interactive.Add(_close);
        _interactive.Add(_panel);
        _interactive.Add(_scroll);
    }

    /// <summary>True while the panel is open.</summary>
    public bool Open => _center.Visible;

    /// <summary>The button that turns between the log and the daily checklist (T-1016); hidden while the server has sent no track.</summary>
    public Button ChecklistButton => _trackButton;

    /// <summary>True while the checklist page shows.</summary>
    public bool ChecklistOpen => _center.Visible && _checklist;

    /// <summary>Each milestone's button on the checklist page (for the scripted run).</summary>
    public IReadOnlyList<(Button Button, string Track, int Points)> ClaimButtons => _claimButtons;

    /// <summary>Each track's voucher button on the checklist page (for the scripted run).</summary>
    public IReadOnlyList<(Button Button, string Track)> VoucherButtons => _voucherButtons;

    /// <summary>Turns to the checklist page or back to the log.</summary>
    public void ShowChecklist(bool on)
    {
        if (_checklist == on) return;
        _checklist = on;
        _confirming = null;
        _confirmingVoucher = null;
        _scroll.ScrollVertical = 0;
        _shownVersion = -1;
        Refresh();
    }

    /// <summary>The Close button (for the scripted run).</summary>
    public Button CloseButton => _close;

    /// <summary>Each active quest's Track and Abandon buttons (for the scripted run).</summary>
    public IReadOnlyList<(Button Track, Button Abandon, string Quest)> QuestButtons => _questButtons;

    /// <summary>The Start and Stop buttons of the autopilot (for the scripted run).</summary>
    public (Button Start, Button Stop) AutopilotButtons => (_start, _stop);

    /// <summary>Auto-battle's Start and its fight choice (T-811, for the scripted run).</summary>
    public (Button Start, Button Filter) BattleButtons => (_battle, _battleFilter);

    /// <summary>Each active quest's autopilot tick and its order buttons (the order buttons exist only while the quest is ticked).</summary>
    public IReadOnlyList<(Button Tick, Button? Earlier, Button? Later, string Quest)> AutopilotRows => _autopilotRows;

    /// <summary>The line over Start and Stop: the run's order (for the scripted run).</summary>
    public string AutopilotText => _autoLine.Text;

    /// <summary>Every line the panel shows, joined with <c> | </c> (for the scripted run).</summary>
    public string Text => string.Join(" | ", _rows.OfType<Label>().Select(l => l.Text));

    /// <summary>Opens or closes the panel.</summary>
    public void SetOpen(bool open)
    {
        if (open == _center.Visible) return;
        _center.Visible = open;
        _checklist = false;   // it opens on the log
        _confirmingVoucher = null;
        _confirming = null;
        _shownVersion = -1;
        Refresh();
    }

    /// <summary>Lays the panel out for the HUD's safe area (canvas units); <paramref name="dp"/> converts dp to canvas units.</summary>
    public void ApplyMetrics(Func<double, float> dp, float target, Vector2 safeSize, int fontSize)
    {
        _dp = dp;
        _target = target;
        var margin = dp(8);
        _width = Mathf.Min(dp(PanelMaxWidthDp), safeSize.X - 2 * margin);
        _panel.CustomMinimumSize = new Vector2(_width, safeSize.Y - 2 * margin);
        var gap = Mathf.RoundToInt(dp(6));
        _panelStyle.SetContentMarginAll(dp(8));
        _panelStyle.SetCornerRadiusAll(Mathf.RoundToInt(dp(6)));
        _box.AddThemeConstantOverride("separation", gap);
        _content.AddThemeConstantOverride("separation", gap);
        _title.CustomMinimumSize = new Vector2(Mathf.Max(0, _width - dp(24) - 2 * dp(96) - 2 * gap), 0);
        _trackButton.CustomMinimumSize = new Vector2(dp(96), target);
        _close.CustomMinimumSize = new Vector2(dp(96), target);
        _autoLine.CustomMinimumSize = new Vector2(Mathf.Max(0, _width - dp(24)), 0);
        _autoBox.AddThemeConstantOverride("separation", gap);
        _autoButtons.AddThemeConstantOverride("separation", gap);
        _start.CustomMinimumSize = new Vector2(dp(140), target);
        _stop.CustomMinimumSize = new Vector2(dp(140), target);
        _battleButtons.AddThemeConstantOverride("separation", gap);
        _battle.CustomMinimumSize = new Vector2(dp(140), target);
        _battleFilter.CustomMinimumSize = new Vector2(dp(140), target);
        _safeSize = safeSize;
        _center.Position = Vector2.Zero;
        _center.Size = safeSize;
        _shownVersion = -1;
        _shownAutopilot = -1;
    }

    /// <summary>Rebuilds the rows from the quest book when it changed. Nothing while closed.</summary>
    public void Refresh()
    {
        if (!_center.Visible) return;
        if (_center.Size != _safeSize) _center.Size = _safeSize;
        var book = _session.Quests;
        if (_samples)
        {
            if (_shownVersion == (_sampleChecklist ? -3 : -2)) return;
            _shownVersion = _sampleChecklist ? -3 : -2;
            Clear();
            if (_sampleChecklist) DrawChecklistSamples();
            else DrawSamples();
            return;
        }
        var autopilot = _session.Autopilot;
        var dead = _session.Ui.Dead;
        var online = _session.Connection.Phase == Game.Client.Core.Net.ConnectionPhase.Online;
        var tracks = _session.Tracks;
        if (tracks.Tracks.Count == 0) _checklist = false;
        if (_shownVersion == book.Version && _shownAutopilot == autopilot.Version && _shownDead == dead && _shownOnline == online && _shownTracks == tracks.Version
            && _shownChecklist == _checklist) return;
        _shownVersion = book.Version;
        _shownAutopilot = autopilot.Version;
        _shownDead = dead;
        _shownOnline = online;
        _shownTracks = tracks.Version;
        _shownChecklist = _checklist;
        Clear();
        // The page button: the first track's name on the log, "Quests" on the checklist. No track, no button.
        _trackButton.Visible = tracks.Tracks.Count > 0;
        _trackButton.Text = _checklist ? UiText.QuestLogTitle : tracks.Tracks.Count > 0 ? tracks.Tracks[0].Name : string.Empty;
        _title.Text = _checklist && tracks.Tracks.Count > 0 ? tracks.Tracks[0].Name : UiText.QuestLogTitle;
        _autoBox.Visible = !_checklist;
        if (_checklist)
        {
            for (var i = 0; i < tracks.Tracks.Count; i++) DrawTrack(tracks.Tracks[i], online, tracks.SecondsLeft(tracks.Tracks[i], _wallNow()), heading: i > 0);
            return;
        }
        DrawAutopilotHeader(autopilot, dead);

        Heading(UiText.ActiveQuests);
        if (book.Active.Count == 0) Line(UiText.NoActiveQuests, dim: true);
        foreach (var entry in book.Active)
        {
            var quest = _bundle.Quest(entry.Quest);
            Line(quest?.Name ?? entry.Quest, bold: true);
            Line(UiText.QuestStep(entry.Step, quest?.Steps.Count ?? 1, quest?.Step(entry.Step) ?? string.Empty));
            foreach (var objective in entry.Objectives) Line("  " + QuestBook.ObjectiveLine(_bundle, objective), dim: objective.Met);
            if (entry.Held is { } held) Line(UiText.QuestHeld(held));
            var buttons = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            var track = Button(UiText.Track);
            var abandon = Button(_confirming == entry.Quest ? UiText.ConfirmAbandon : UiText.Abandon);
            track.Disabled = book.Tracked == entry.Quest;
            var id = entry.Quest;
            track.Pressed += () => { _tap(); _session.Quests.Track(id); };
            abandon.Pressed += () => OnAbandon(id);
            buttons.AddChild(track);
            buttons.AddChild(abandon);
            Add(buttons);
            _questButtons.Add((track, abandon, id));
            AddAutopilotRow(autopilot, id);
        }

        Heading(UiText.CompletedQuests);
        if (book.Completed.Count == 0) Line(UiText.NoCompletedQuests, dim: true);
        foreach (var id in book.Completed) Line(_bundle.Quest(id)?.Name ?? id, dim: true);
    }

    // ---- the daily checklist (T-1016) ----

    /// <summary>
    /// One track: its name (after the first) and when it starts over, today's points as words and as a bar, the tasks with their marks, a row per milestone with its button
    /// (Claim, Claimed or Locked: the word says the state, not a colour), and the voucher row. It decides nothing: a press sends <c>track_claim</c> and the server answers.
    /// </summary>
    private void DrawTrack(Game.Shared.Protocol.TrackRecord track, bool online, double? secondsLeft, bool heading)
    {
        if (heading) Heading(track.Name);   // the first track's name is the page's title
        if (UiText.TrackResets(secondsLeft) is { Length: > 0 } resets) Line(resets, dim: true);
        Line(UiText.TrackPoints(track.PointsName, track.Points, track.Max), bold: true);
        var bar = new ProgressBar
        {
            MinValue = 0, MaxValue = Math.Max(1, track.Max), Value = Math.Clamp(track.Points, 0, Math.Max(1, track.Max)), ShowPercentage = false,
            CustomMinimumSize = new Vector2(_width - _dp(24), _dp(12)), MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        Add(bar);
        foreach (var entry in track.Entries) Line(UiText.TrackEntry(_bundle.Quest(entry.Quest)?.Name ?? entry.Quest, entry.Points, entry.Done), dim: entry.Done);
        foreach (var milestone in track.Milestones)
        {
            var state = milestone.Claimed ? UiText.TrackClaimed : track.Points >= milestone.Points ? UiText.TrackClaim : UiText.TrackLocked;
            var button = Row(UiText.TrackMilestone(milestone.Name, milestone.Points, track.PointsName), state);
            button.Disabled = !online || milestone.Claimed || track.Points < milestone.Points;
            var (id, points) = (track.Id, milestone.Points);
            button.Pressed += () => { _tap(); _session.ClaimTrack(id, points); };
            _claimButtons.Add((button, id, points));
        }
        if (track.VoucherName is not { } voucher) return;
        var use = Row(UiText.TrackVouchers(voucher, track.Vouchers) + ". " + UiText.TrackMissed(track.Missed, track.Max, track.PointsName),
            _confirmingVoucher == track.Id ? UiText.TrackConfirmVoucher : UiText.TrackUseVoucher(voucher), 180);
        use.Disabled = !online || track.Vouchers < 1 || track.Missed is null;
        var trackId = track.Id;
        use.Pressed += () => OnVoucher(trackId);
        _voucherButtons.Add((use, trackId));
    }

    /// <summary>A line of text with one button at its right end; the text wraps in what the button leaves.</summary>
    private Button Row(string text, string buttonText, double buttonDp = 140)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        var gap = Mathf.RoundToInt(_dp(6));
        row.AddThemeConstantOverride("separation", gap);
        var label = Wrapped(text);
        label.CustomMinimumSize = new Vector2(Mathf.Max(0, _width - _dp(24) - _dp(buttonDp) - gap), 0);
        label.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(label);
        var button = Button(buttonText, buttonDp);
        button.AutowrapMode = TextServer.AutowrapMode.Off;
        button.ClipText = true;
        button.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        button.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(button);
        Add(row);
        return button;
    }

    private void OnVoucher(string trackId)
    {
        _tap();
        if (_confirmingVoucher != trackId)
        {
            _confirmingVoucher = trackId;   // ask once more: a voucher is spent for good
            _shownVersion = -1;
            Refresh();
            return;
        }
        _confirmingVoucher = null;
        _session.UseTrackVoucher(trackId);   // the server answers with the track, or a refusal on the flash line
        _shownVersion = -1;
        Refresh();
    }

    /// <summary>Fills the checklist page with the longest lines it can show (and opens it), so a layout check sees the worst case; <see cref="ClearSamples"/> ends it.</summary>
    public void ShowChecklistSamples(string longName)
    {
        _samples = true;
        _sampleChecklist = true;
        _sampleName = longName;
        _center.Visible = true;
        _shownVersion = -1;
        Refresh();
    }

    private bool _sampleChecklist;

    private void DrawChecklistSamples()
    {
        var name = _sampleName + " of the Far Northern Reaches";
        _trackButton.Visible = true;
        _trackButton.Text = _sampleName;
        _title.Text = _sampleName;
        _autoBox.Visible = false;
        var entries = Enumerable.Range(0, 6).Select(i => new Game.Shared.Protocol.TrackEntryRecord(name, 99_999, i % 2 == 0)).ToList();
        var milestones = Enumerable.Range(1, 4).Select(i => new Game.Shared.Protocol.TrackMilestoneRecord(99_999, name, i == 1)).ToList();
        var track = new Game.Shared.Protocol.TrackRecord("track.sample", name, _sampleName, 99_999, 99_999, entries, milestones, _sampleName, 99, 99_999, null);
        _confirmingVoucher = track.Id;
        DrawTrack(track, online: true, secondsLeft: 86_400.0 * 30, heading: true);
        _confirmingVoucher = null;
    }

    // Start needs a tick and a living, connected character; the server still decides and a refusal goes on the flash line. Stop works while a run is on or paused.
    private void DrawAutopilotHeader(AutopilotModel autopilot, bool dead)
    {
        _autoLine.Text = autopilot.Ticked.Count == 0
            ? UiText.AutopilotNothingTicked
            : UiText.AutopilotQueue(string.Join(", ", autopilot.Ticked.Select(id => _bundle.Quest(id)?.Name ?? id)));
        _start.Disabled = autopilot.Ticked.Count == 0 || dead || _session.Connection.Phase != Game.Client.Core.Net.ConnectionPhase.Online;
        _stop.Disabled = !autopilot.On;
        _battle.Disabled = dead || _session.Connection.Phase != Game.Client.Core.Net.ConnectionPhase.Online;
        _battleFilter.Text = UiText.AutoBattleFilterButton(autopilot.BattleFilter);
    }

    // The tick, and while ticked the two order buttons. Order buttons rather than dragging: a drag inside a scrolling list competes with the scroll on a phone and needs a
    // precise finger; a button is a plain touch target, one step per tap, and the order stays readable as "#n" on the tick.
    private void AddAutopilotRow(AutopilotModel autopilot, string quest)
    {
        var order = autopilot.OrderOf(quest);
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", Mathf.RoundToInt(_dp(6)));
        var tick = Button(order > 0 ? UiText.AutopilotTicked(order) : UiText.AutopilotAdd, 88);
        tick.Pressed += () => { _tap(); _session.Autopilot.Toggle(quest, _session.Quests); };
        row.AddChild(tick);
        Button? earlier = null;
        Button? later = null;
        if (order > 0)
        {
            earlier = Button(UiText.AutopilotEarlier, 88);
            later = Button(UiText.AutopilotLater, 88);
            earlier.Disabled = order == 1;
            later.Disabled = order == autopilot.Ticked.Count;
            earlier.Pressed += () => { _tap(); _session.Autopilot.MoveEarlier(quest); };
            later.Pressed += () => { _tap(); _session.Autopilot.MoveLater(quest); };
            row.AddChild(earlier);
            row.AddChild(later);
        }
        Add(row);
        _autopilotRows.Add((tick, earlier, later, quest));
    }

    /// <summary>Fills the log with the longest lines it can show (and opens it), so a layout check sees the worst case; <see cref="ClearSamples"/> ends it (T-406).</summary>
    public void ShowSamples(string longName)
    {
        _samples = true;
        _sampleChecklist = false;
        _sampleName = longName;
        _center.Visible = true;
        _shownVersion = -1;
        Refresh();
    }

    /// <summary>Ends <see cref="ShowSamples"/> and closes the log.</summary>
    public void ClearSamples()
    {
        _samples = false;
        _sampleChecklist = false;
        _title.Text = UiText.QuestLogTitle;
        _autoBox.Visible = true;
        _trackButton.Visible = _session.Tracks.Tracks.Count > 0;
        SetOpen(false);
        _shownVersion = -1;
    }

    private void DrawSamples()
    {
        _title.Text = UiText.QuestLogTitle;
        _autoBox.Visible = true;
        _trackButton.Visible = true;   // the header at its fullest: the page button with a long track name
        _trackButton.Text = _sampleName;
        _autoLine.Text = UiText.AutopilotQueue(string.Join(", ", Enumerable.Repeat(_sampleName + " of the Far Northern Reaches", 3)));
        _start.Disabled = false;
        _stop.Disabled = false;
        _battle.Disabled = false;
        _battleFilter.Text = AutoBattleFilters.All.Ordered.Select(UiText.AutoBattleFilterButton).OrderByDescending(t => t.Length).First();
        Heading(UiText.ActiveQuests);
        for (var q = 0; q < 4; q++)
        {
            Line(_sampleName + " of the Far Northern Reaches", bold: true);
            Line(UiText.QuestStep(9, 9, _sampleName + " " + _sampleName + " " + _sampleName));
            for (var o = 0; o < 3; o++) Line("  " + UiText.QuestObjective(QuestObjectiveTypes.Kill, _sampleName, 99_999, 99_999));
            Line(UiText.QuestHeld(QuestReasons.InventoryFull));
            var buttons = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            buttons.AddChild(Button(UiText.Track));
            buttons.AddChild(Button(UiText.ConfirmAbandon));
            Add(buttons);
            var ticks = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            ticks.AddThemeConstantOverride("separation", Mathf.RoundToInt(_dp(6)));
            ticks.AddChild(Button(UiText.AutopilotTicked(10), 88));
            ticks.AddChild(Button(UiText.AutopilotEarlier, 88));
            ticks.AddChild(Button(UiText.AutopilotLater, 88));
            Add(ticks);
        }
        Heading(UiText.CompletedQuests);
        for (var c = 0; c < 6; c++) Line(_sampleName + " " + _sampleName, dim: true);
    }

    private string _sampleName = string.Empty;

    private void OnAbandon(string questId)
    {
        _tap();
        if (_confirming != questId)
        {
            _confirming = questId;   // ask once more: progress is lost and nothing comes back
            _shownVersion = -1;
            Refresh();
            return;
        }
        _confirming = null;
        _session.AbandonQuest(questId);   // the server answers with the quest gone, or a refusal on the flash line
    }

    private void Clear()
    {
        foreach (var button in _rowButtons) _interactive.Remove(button);
        _rowButtons.Clear();
        _questButtons.Clear();
        _autopilotRows.Clear();
        _claimButtons.Clear();
        _voucherButtons.Clear();
        foreach (var row in _rows) row.QueueFree();
        _rows.Clear();
    }

    private void Heading(string text) => Line(text, bold: true, color: UiSkin.C(UiTokens.Navy));   // T-1046: on paper

    private void Line(string text, bool bold = false, bool dim = false, Color? color = null)
    {
        var label = Wrapped(text);
        label.CustomMinimumSize = new Vector2(_width - _dp(24), 0);
        if (color is { } c) label.AddThemeColorOverride("font_color", c);
        else if (dim) label.AddThemeColorOverride("font_color", UiSkin.C(UiTokens.Mute));
        else if (bold) label.AddThemeColorOverride("font_color", UiSkin.C(UiTokens.Ink));
        Add(label);
    }

    private Button Button(string text, double widthDp = 140)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(_dp(widthDp), _target) };
        _rowButtons.Add(button);
        _interactive.Add(button);
        return button;
    }

    private void Add(Control control)
    {
        _rows.Add(control);
        _content.AddChild(control);
    }

    private static Label Wrapped(string text) => new()
    {
        Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore,
    };
}
