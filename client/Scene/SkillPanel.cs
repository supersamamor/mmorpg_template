using System.Text;
using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Skills;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The skill tree panel (T-502, ARCHITECTURE §7.4): the job, the unspent skill points, one row for every skill of the job's tree and its parents' trees with its
/// level and, while locked, what it needs (greyed out), and a Learn button for the selected row. Under the skill rows, in the same scroll list, the job list
/// (T-1031): one row for every job that follows the player's own in the bundle, as many as the data has, the ones the server says are open first; a tap selects a
/// job, "Change job" asks once more naming it, and only the confirmation sends <c>change_job</c> (<see cref="JobChangePrompt"/>). Code-built Godot controls inside the HUD's safe area, sized in dp times the UI scale like the inventory panel. It only sends intents through
/// <see cref="ClientSession"/>; what changes comes back from the server as a new <c>skills</c> message. It redraws only when the book's <c>Version</c> moves
/// or the selection changes, and does nothing while closed.
/// T-816: a learned active skill's row can be lifted (a long press, as on the bar) and dropped on the skill bar; the HUD runs the drag (<see cref="RowInput"/>), the
/// panel turns see-through while a row is lifted (<see cref="SetLifted"/>) so the bar under it shows, and its scroll stands still until the drop.
/// </summary>
public sealed class SkillPanel
{
    private const double PanelMaxWidthDp = 680;
    private const int SampleJobRows = 13;        // the layout check's job list: long enough to scroll on every screen
    private const int SampleOpenJobRows = 5;
    private const string SampleJobPrefix = "sample";
    private static readonly Color SelectedTint = new(1f, 0.9f, 0.5f);
    private static readonly Color ReadyTint = new(0.75f, 1f, 0.75f);
    private static readonly Color LockedTint = new(1, 1, 1, 0.45f);
    private static readonly Color HeadingColor = new(1f, 0.85f, 0.45f);

    private readonly ClientSession _session;
    private readonly DisplayBundle _bundle;
    private readonly List<Control> _interactive;
    private readonly Action _tap;
    private readonly CenterContainer _center = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly PanelContainer _panel = new() { MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly StyleBoxFlat _panelStyle = new() { BgColor = new Color(0.1f, 0.11f, 0.13f, 0.95f) };
    private readonly VBoxContainer _box = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _title = Wrapped(UiText.SkillsTitle);
    private readonly Label _status = Wrapped(string.Empty);
    private readonly Button _close = new() { Text = UiText.Close };
    private readonly Button _stats = new() { Text = UiText.Stats };
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _content = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Label _hint = Wrapped(UiText.PickASkill);
    private readonly HFlowContainer _actions = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Button _learn = new() { Text = UiText.Learn };
    // T-1031: the job list, under the skill rows in the same scroll list; its buttons are made as rows are needed and kept, like the skill rows.
    private readonly VBoxContainer _jobBox = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Visible = false };
    private readonly Label _jobHeading = Wrapped(UiText.JobListHeading);
    private readonly List<Button> _jobRowButtons = new();
    private readonly List<JobChoice> _jobRows = new();
    private readonly List<JobChoice> _sampleJobs = new();
    private readonly JobChangePrompt _prompt = new();
    private readonly Button _jobsJump = new() { Visible = false };
    private readonly Button _changeJob = new() { Text = UiText.ChangeJob, Visible = false };
    private readonly Button _confirmJob = new() { Text = UiText.ConfirmChangeJob, Visible = false };
    private readonly Button _cancelJob = new() { Text = UiText.Cancel, Visible = false };
    private int _shownJobs = -1;
    private int _shownPrompt = -1;
    private bool _samples;
    private string _sampleName = string.Empty;
    private readonly List<Button> _rowButtons = new();
    private readonly List<string> _rowSkills = new();
    private readonly Dictionary<string, Texture2D?> _icons = new(StringComparer.Ordinal);
    private string? _selected;
    private int _shownVersion = -1;
    private int _shownBar = -1;
    private bool _lifted;

    /// <summary>T-816: how see-through the panel is while a row is lifted: the bar it lies over must show, on the smallest phone too, where it covers the bar.</summary>
    public const float LiftedAlpha = 0.22f;
    private float _target = 48;
    private Vector2 _safeSize;

    /// <summary>Builds the panel (closed) under <paramref name="parent"/>; every button it makes goes into <paramref name="interactive"/>.</summary>
    public SkillPanel(Control parent, ClientSession session, DisplayBundle bundle, List<Control> interactive, Action tap)
    {
        _session = session;
        _bundle = bundle;
        _interactive = interactive;
        _tap = tap;
        _center.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        parent.AddChild(_center);
        _center.AddChild(_panel);
        _panel.AddChild(_box);
        _panel.AddThemeStyleboxOverride("panel", _panelStyle);

        var header = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(_title);
        header.AddChild(_stats);
        header.AddChild(_close);
        _box.AddChild(header);
        _box.AddChild(_status);
        _box.AddChild(_scroll);
        _scroll.AddChild(_content);
        _box.AddChild(_hint);
        _actions.AddChild(_learn);
        _box.AddChild(_actions);
        _jobHeading.AddThemeColorOverride("font_color", HeadingColor);
        _jobBox.AddChild(_jobHeading);
        _content.AddChild(_jobBox);
        foreach (var button in new[] { _jobsJump, _changeJob, _confirmJob, _cancelJob })
        {
            _actions.AddChild(button);
            _interactive.Add(button);
        }
        _jobsJump.Pressed += OnJobsJump;
        _changeJob.Pressed += OnChangeJob;
        _confirmJob.Pressed += OnConfirmJob;
        _cancelJob.Pressed += OnCancelJob;
        _learn.Pressed += OnLearn;
        _close.Pressed += () => { _tap(); SetOpen(false); };
        _stats.Pressed += () => { _tap(); SetOpen(false); ShowStats?.Invoke(); };
        _interactive.Add(_stats);
        _interactive.Add(_learn);
        _interactive.Add(_close);
        _interactive.Add(_panel);
        _interactive.Add(_scroll);
    }

    /// <summary>
    /// T-816: every pointer event on a skill row (the row's index, the row, the event), before the row's own press: the HUD runs the long press and the drag there,
    /// as it does for the bar's slots. A touch reaches a button as mouse events on a phone too.
    /// </summary>
    public Action<int, Button, InputEvent>? RowInput { get; set; }

    /// <summary>T-816: asked before a row's press does anything: true when the lift that made it ended a drag (never a press then).</summary>
    public Func<bool>? SwallowRowPress { get; set; }

    /// <summary>T-816: the skill of the row at <paramref name="index"/> as shown now, or null.</summary>
    public string? RowSkill(int index) => index >= 0 && index < _rowSkills.Count ? _rowSkills[index] : null;

    /// <summary>T-816: the row button at <paramref name="index"/>, or null.</summary>
    public Button? Row(int index) => index >= 0 && index < _rowSkills.Count ? _rowButtons[index] : null;

    /// <summary>T-816: how far the rows are scrolled (canvas units). The HUD holds it still while a row is lifted, so the lift never fights the scroll.</summary>
    public int ScrollValue
    {
        get => _scroll.ScrollVertical;
        set
        {
            if (_scroll.ScrollVertical != value) _scroll.ScrollVertical = value;
        }
    }

    /// <summary>T-816: where the panel is on screen (canvas), for the layout check's lift over the panel.</summary>
    public Rect2 PanelRect => _panel.GetGlobalRect();

    /// <summary>T-816: true while a row is lifted: the panel is see-through (<see cref="LiftedAlpha"/>).</summary>
    public bool Lifted => _lifted;

    /// <summary>T-816: a row was lifted (or put down): the panel turns see-through so the skill bar under it shows, and back.</summary>
    public void SetLifted(bool lifted)
    {
        if (_lifted == lifted) return;
        _lifted = lifted;
        _panel.Modulate = lifted ? new Color(1, 1, 1, LiftedAlpha) : Colors.White;
    }

    /// <summary>Raised by the Stats button, after the panel closed: the HUD opens the stats panel (T-503).</summary>
    public Action? ShowStats { get; set; }

    /// <summary>The Stats button (for the scripted run).</summary>
    public Button StatsButton => _stats;

    /// <summary>Finds an icon texture by asset key (the theme), or null; the HUD sets it once the theme is loaded.</summary>
    public Func<string, Texture2D?>? IconLoader { get; set; }

    /// <summary>True while the panel is open.</summary>
    public bool Open => _center.Visible;

    /// <summary>The skill rows now shown, with the skill each stands for (for the scripted run).</summary>
    public IReadOnlyList<(Button Button, string Skill)> RowButtons
    {
        get
        {
            var list = new List<(Button, string)>();
            for (var i = 0; i < _rowSkills.Count; i++) list.Add((_rowButtons[i], _rowSkills[i]));
            return list;
        }
    }

    /// <summary>Where the panel, the hint and the Learn button are on screen now (for the scripted run's layout line).</summary>
    public string Layout => $"center {_center.GetGlobalRect()}, panel {_panel.GetGlobalRect()}, box {_box.GetGlobalRect()}, status {_status.GetGlobalRect()}, scroll {_scroll.GetGlobalRect()}, hint {_hint.GetGlobalRect()}, learn {_learn.GetGlobalRect()} (visible {_learn.Visible})";

    /// <summary>The Learn button (for the scripted run).</summary>
    public Button LearnButton => _learn;

    /// <summary>T-1031: the job rows now shown, in order, with the job each stands for and whether it is open (for the scripted run).</summary>
    public IReadOnlyList<(Button Button, string Job, bool Open)> JobRows
    {
        get
        {
            var list = new List<(Button, string, bool)>();
            for (var i = 0; i < _jobRows.Count; i++) list.Add((_jobRowButtons[i], _jobRows[i].JobId, _jobRows[i].State == JobChoiceState.Open));
            return list;
        }
    }

    /// <summary>T-1031: the buttons of a job change: the jump to the job list, Change job, its confirmation and Cancel (for the scripted run).</summary>
    public (Button Jump, Button Change, Button Confirm, Button Cancel) JobButtons => (_jobsJump, _changeJob, _confirmJob, _cancelJob);

    /// <summary>T-1031: true when the row of the job list at <paramref name="index"/> lies inside the scroll list's window now (for the scripted run).</summary>
    public bool JobRowInView(int index) =>
        index >= 0 && index < _jobRows.Count && _scroll.GetGlobalRect().Intersects(_jobRowButtons[index].GetGlobalRect());

    /// <summary>T-1031: scrolls the list so the job row at <paramref name="index"/> shows (for the scripted run; a finger drags the list).</summary>
    public void ShowJobRow(int index)
    {
        if (index >= 0 && index < _jobRows.Count) _scroll.EnsureControlVisible(_jobRowButtons[index]);
    }

    /// <summary>
    /// T-1031, for the layout check: the panel open with a job list of the longest names and descriptions, open and closed rows, the first one selected and, with
    /// <paramref name="confirming"/>, the question and its two buttons showing. Nothing is sent. <see cref="ClearSamples"/> ends it.
    /// </summary>
    public void ShowSamples(string longName, bool confirming)
    {
        _samples = true;
        _sampleName = longName;
        _sampleJobs.Clear();
        for (var i = 0; i < SampleJobRows; i++)
            _sampleJobs.Add(new JobChoice(SampleJobPrefix + i, longName, longName + " " + longName + " " + longName, null,
                i < SampleOpenJobRows ? JobChoiceState.Open : JobChoiceState.Closed));
        _center.Visible = true;
        _selected = null;
        _prompt.Clear();
        _prompt.Select(_sampleJobs[0].JobId);
        if (confirming) _prompt.Ask(_sampleJobs);
        _shownVersion = -1;
        _shownJobs = -1;
        Refresh();
    }

    /// <summary>Ends <see cref="ShowSamples"/> and closes the panel.</summary>
    public void ClearSamples()
    {
        _samples = false;
        _prompt.Clear();
        _shownJobs = -1;
        SetOpen(false);
    }

    /// <summary>The line under the title (job and points) and the hint under the rows (for the scripted run).</summary>
    public string StatusText => _status.Text + " | " + _hint.Text;

    /// <summary>Opens or closes the panel; opening clears the selection.</summary>
    public void SetOpen(bool open)
    {
        if (open == _center.Visible) return;
        _center.Visible = open;
        SetLifted(false);
        if (open)
        {
            _selected = null;
            _prompt.Clear();
        }
        _shownVersion = -1;
        _shownJobs = -1;
        Refresh();
    }

    /// <summary>Lays the panel out for the HUD's safe area (canvas units); <paramref name="dp"/> converts dp to canvas units.</summary>
    public void ApplyMetrics(Func<double, float> dp, float target, Vector2 safeSize, int fontSize)
    {
        _target = target;
        var margin = dp(8);
        var width = Mathf.Min(dp(PanelMaxWidthDp), safeSize.X - 2 * margin);
        _panel.CustomMinimumSize = new Vector2(width, safeSize.Y - 2 * margin);
        var gap = Mathf.RoundToInt(dp(6));
        _panelStyle.SetContentMarginAll(dp(8));
        _panelStyle.SetCornerRadiusAll(Mathf.RoundToInt(dp(6)));
        _box.AddThemeConstantOverride("separation", gap);
        _content.AddThemeConstantOverride("separation", gap);
        _title.CustomMinimumSize = new Vector2(Mathf.Max(0, width - dp(24) - dp(96) * 2 - gap * 2), 0);
        _stats.CustomMinimumSize = new Vector2(dp(96), target);
        foreach (var label in new[] { _status, _hint }) label.CustomMinimumSize = new Vector2(width - dp(24), 0);
        _close.CustomMinimumSize = new Vector2(dp(96), target);
        _actions.AddThemeConstantOverride("h_separation", gap);
        _actions.AddThemeConstantOverride("v_separation", gap);
        _learn.CustomMinimumSize = new Vector2(dp(96), target);
        _jobBox.AddThemeConstantOverride("separation", gap);
        _jobHeading.CustomMinimumSize = new Vector2(width - dp(24), 0);
        _jobsJump.CustomMinimumSize = new Vector2(dp(140), target);
        _changeJob.CustomMinimumSize = new Vector2(dp(140), target);
        _confirmJob.CustomMinimumSize = new Vector2(dp(160), target);
        _cancelJob.CustomMinimumSize = new Vector2(dp(96), target);
        foreach (var button in _rowButtons) Size(button, fontSize);
        foreach (var button in _jobRowButtons) Size(button, fontSize);
        _shownJobs = -1;
        _safeSize = safeSize;
        _center.Position = Vector2.Zero;
        _center.Size = safeSize;
        _shownVersion = -1;
    }

    /// <summary>Redraws from the skill book when it changed. Nothing while closed.</summary>
    public void Refresh()
    {
        if (!_center.Visible) return;
        // A container that was asked for more than the safe area while its labels had no width yet keeps that size: bring it back once they have one.
        if (_center.Size != _safeSize) _center.Size = _safeSize;
        var book = _session.Skills;
        var choices = Choices;
        _prompt.Sync(choices);   // a job that left the list is no longer selected; one that closed is no longer being confirmed
        var skillsMoved = _shownVersion != book.Version || _shownBar != book.BarVersion;
        // The job rows follow the list's own counter, not the book's: that one moves every frame a cooldown runs.
        var jobsMoved = _shownJobs != (_samples ? -2 : book.JobListVersion) || _shownPrompt != _prompt.Version;
        if (!skillsMoved && !jobsMoved) return;
        _shownVersion = book.Version;
        _shownBar = book.BarVersion;
        var step = _prompt.Step(choices);

        if (skillsMoved)
        {
            _status.Text = UiText.JobLine(_bundle.NameOf(book.JobId)) + "   " + UiText.SkillPoints(book.Points);
            var rows = book.Rows;
            _rowSkills.Clear();
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var button = RowButton(i);
                button.Text = RowText(row);
                button.Icon = IconOf(_bundle.Skill(row.SkillId)?.Icon);
                button.Modulate = row.SkillId == _selected ? SelectedTint
                    : row.State == SkillState.Locked ? LockedTint
                    : row.State == SkillState.Learnable ? ReadyTint
                    : Colors.White;
                button.Visible = true;
                _rowSkills.Add(row.SkillId);
            }
            for (var i = rows.Count; i < _rowButtons.Count; i++) _rowButtons[i].Visible = false;
        }

        // The area under the list is the selected skill's (its description and Learn) or the selected job's (T-1031: the offer, then the question).
        var selected = step != JobPromptStep.None || _selected is null ? null : FindRow(_selected);
        if (step == JobPromptStep.None) _hint.Text = selected is null ? UiText.PickASkill : Describe(selected);
        _learn.Visible = selected is { State: SkillState.Learnable };
        if (!jobsMoved) return;
        _shownJobs = _samples ? -2 : book.JobListVersion;
        _shownPrompt = _prompt.Version;
        DrawJobRows(choices);
        var job = JobChoices.Find(choices, _prompt.Selected);
        if (job is not null && step != JobPromptStep.None)
            _hint.Text = step == JobPromptStep.Confirm ? UiText.ChangeJobQuestion(job.Name, _samples ? _sampleName : _bundle.NameOf(book.JobId))
                : step == JobPromptStep.Offer ? UiText.JobOffer(job.Name)
                : UiText.JobUnavailable(job.Name);
        _changeJob.Visible = step == JobPromptStep.Offer;
        _confirmJob.Visible = _cancelJob.Visible = step == JobPromptStep.Confirm;
        // The question names the job left, so the job line makes room for it: on a 360 dp phone at the largest scale there is no height for both.
        _status.Visible = step != JobPromptStep.Confirm;
        // Open jobs may be below the skill rows, out of sight: while none is selected, one button says how many there are and scrolls to them.
        var open = JobChoices.OpenCount(choices);
        _jobsJump.Visible = open > 0 && step == JobPromptStep.None;
        if (_jobsJump.Visible) _jobsJump.Text = UiText.JobsOpen(open);
    }

    /// <summary>The job list the panel shows: the book's, or the layout check's.</summary>
    private IReadOnlyList<JobChoice> Choices => _samples ? _sampleJobs : _session.Skills.JobList;

    /// <summary>
    /// T-1031: one row per job of the list: icon, name, the state in words and the description under them. Open rows are tinted and closed ones dimmed as the skill
    /// rows are, and the words say it too; the selected row is tinted and its name bracketed. The section hides when the player's job leads nowhere.
    /// </summary>
    private void DrawJobRows(IReadOnlyList<JobChoice> choices)
    {
        _jobRows.Clear();
        for (var i = 0; i < choices.Count; i++)
        {
            var choice = choices[i];
            var open = choice.State == JobChoiceState.Open;
            var chosen = choice.JobId == _prompt.Selected;
            var button = JobRowButton(i);
            button.Text = UiText.JobRow(choice.Name, open, choice.Description, chosen);
            button.Icon = IconOf(choice.Icon);
            button.Modulate = chosen ? SelectedTint : open ? ReadyTint : LockedTint;
            button.Visible = true;
            _jobRows.Add(choice);
        }
        for (var i = choices.Count; i < _jobRowButtons.Count; i++) _jobRowButtons[i].Visible = false;
        _jobBox.Visible = choices.Count > 0;
    }

    private SkillRow? FindRow(string skillId)
    {
        foreach (var row in _session.Skills.Rows)
            if (row.SkillId == skillId) return row;
        return null;
    }

    private string RowText(SkillRow row)
    {
        var skill = _bundle.Skill(row.SkillId);
        var text = new StringBuilder(skill?.Name ?? row.SkillId).Append("   ").Append(UiText.SkillLevel(row.Level, row.Max));
        if (skill is { Passive: true }) text.Append("  (").Append(UiText.Passive).Append(')');
        // T-816: a learned active skill says where it is on the bar; a passive or unlearned one has no such tag (and cannot be lifted).
        else if (_session.Skills.CanPlace(row.SkillId))
            text.Append("  (").Append(_session.Skills.SlotOf(row.SkillId) is var slot and >= 0 ? UiText.OnBarSlot(slot) : UiText.OffTheBar).Append(')');
        foreach (var need in row.Missing) text.Append('\n').Append(UiText.Needs(_bundle.NameOf(need.SkillId), need.Level));
        return text.ToString();
    }

    private string Describe(SkillRow row)
    {
        var skill = _bundle.Skill(row.SkillId);
        var text = new StringBuilder(skill?.Name ?? row.SkillId).Append("  ").Append(UiText.SkillLevel(row.Level, row.Max));
        if (skill?.Description is { Length: > 0 } description) text.Append(": ").Append(description);
        foreach (var need in row.Missing) text.Append("  ").Append(UiText.Needs(_bundle.NameOf(need.SkillId), need.Level)).Append('.');
        if (_session.Skills.CanPlace(row.SkillId)) text.Append("  ").Append(UiText.HoldToPlace);
        return text.ToString();
    }

    private void OnRow(int index)
    {
        if (SwallowRowPress?.Invoke() == true) return;   // T-816: this lift ended a drag: never a press
        _tap();
        if (index < 0 || index >= _rowSkills.Count) return;
        _selected = _rowSkills[index];
        _prompt.Clear();   // the area under the list is this skill's now
        _shownVersion = -1;
        Refresh();
    }

    private void OnLearn()
    {
        _tap();
        if (_selected is not null) _session.LearnSkill(_selected);   // the server spends the point; the new list comes back
    }

    private void OnJobRow(int index)
    {
        _tap();
        if (index < 0 || index >= _jobRows.Count) return;
        _selected = null;   // the area under the list is this job's now
        _prompt.Select(_jobRows[index].JobId);
        _shownVersion = -1;
        Refresh();
    }

    private void OnJobsJump()
    {
        _tap();
        _scroll.ScrollVertical = Mathf.RoundToInt(_jobBox.Position.Y);
    }

    private void OnChangeJob()
    {
        _tap();
        _prompt.Ask(Choices);   // asks once more, naming the job; nothing is sent yet
        Refresh();
    }

    private void OnCancelJob()
    {
        _tap();
        _prompt.Cancel();
        Refresh();
    }

    private void OnConfirmJob()
    {
        _tap();
        var job = _prompt.Confirm(Choices);
        if (job is not null && !_samples) _session.ChangeJob(job);   // the server checks the requirements again; the new list comes back
        Refresh();
    }

    private Button JobRowButton(int index)
    {
        while (_jobRowButtons.Count <= index)
        {
            var button = new Button
            {
                Alignment = HorizontalAlignment.Left, ExpandIcon = false, ClipText = false,
                AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            };
            var at = _jobRowButtons.Count;
            button.Pressed += () => OnJobRow(at);
            Size(button, _target);
            _jobRowButtons.Add(button);
            _jobBox.AddChild(button);
            _interactive.Add(button);
        }
        return _jobRowButtons[index];
    }

    private Button RowButton(int index)
    {
        while (_rowButtons.Count <= index)
        {
            var button = new Button
            {
                Alignment = HorizontalAlignment.Left, ExpandIcon = false, ClipText = false,
                AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            };
            var at = _rowButtons.Count;
            button.Pressed += () => OnRow(at);
            button.GuiInput += input => RowInput?.Invoke(at, button, input);   // T-816: a long press lifts the skill
            Size(button, _target);
            _rowButtons.Add(button);
            _content.AddChild(button);
            _content.MoveChild(_jobBox, -1);   // T-1031: the job list stays under the skill rows
            _interactive.Add(button);
        }
        return _rowButtons[index];
    }

    private void Size(Button button, float size) => button.CustomMinimumSize = new Vector2(0, Mathf.Max(_target, size));

    private Texture2D? IconOf(string? key)
    {
        if (key is null || IconLoader is null) return null;
        if (!_icons.TryGetValue(key, out var texture))
        {
            texture = IconLoader(key);
            _icons[key] = texture;
        }
        return texture;
    }

    private static Label Wrapped(string text) => new()
    {
        Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore,
    };
}
