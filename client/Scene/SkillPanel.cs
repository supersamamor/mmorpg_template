using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Skills;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene;

/// <summary>The sample states of the skill panel the layout check and the pictures show (T-1046), each with the longest words.</summary>
public enum SkillSampleState
{
    /// <summary>A learnable skill selected, "Put on bar" waiting for a slot.</summary>
    Armed,

    /// <summary>A skill that needs another first.</summary>
    Locked,

    /// <summary>A learned skill with no point to spend.</summary>
    NoPoints,

    /// <summary>A passive skill.</summary>
    Passive,

    /// <summary>A skill at its highest level, off the bar.</summary>
    Max,
}

/// <summary>
/// The skill panel (T-502, rebuilt on the component kit in T-1046, ARCHITECTURE §7.4 "Skills"): a <see cref="PanelFrame"/> titled Skills with Stats and Close; the
/// job, its levels and the unspent points in one badge; the job's skills as a small tree (<see cref="SkillTreeView"/>: a node sits under the skill it needs,
/// parents' skills under their own heading, the job list of T-1031 last), which scrolls; the selected skill's detail (<see cref="DetailSheet"/>: level, tags,
/// the bundle's description, a "Now / Next" table of what a use costs, the target line, each requirement with the level the player has); and pinned under it
/// Learn and "Put on bar". The bar itself is drawn in the panel (<see cref="SkillBarStrip"/>): a dragged skill dropped on a slot is placed there, on "Off the
/// bar" it comes off, and "Put on bar" then a tap on a slot places it with no drag. On a short screen the tree is a list, the bar is a row of slots in the
/// detail, and a lifted skill turns the panel see-through so the HUD's own arc shows (T-816). Where two columns have no room the detail lies over the list, with
/// Back. It only sends intents through <see cref="ClientSession"/>; it redraws only when the book's list, the bar, a selection or a prompt changed (never for a
/// cooldown frame), and does nothing while closed.
/// </summary>
public sealed class SkillPanel : ISkillSource
{
    private const int SampleJobRows = 13;        // the layout check's job list: long enough to scroll on every screen
    private const int SampleOpenJobRows = 5;
    private const string SampleJobPrefix = "sample";
    private const string SampleSkillPrefix = "sample.skill.";
    private const string SampleOwnJob = "sample.job.own";
    private const string SampleParentJob = "sample.job.parent";

    private readonly ClientSession _session;
    private readonly DisplayBundle _bundle;
    private readonly List<Control> _interactive;
    private readonly Action _tap;
    private readonly PanelFrame _frame = new(UiText.SkillsTitle, UiKeys.Glyphs.Book) { Visible = false };
    private readonly KitButton _stats = new(UiText.Stats, ButtonKind.Secondary, ButtonSize.Small, UiKeys.Glyphs.Stats);
    private readonly KitButton _jobsJump = new(string.Empty, ButtonKind.Secondary, ButtonSize.Small) { Visible = false };
    private readonly HBoxContainer _columns = Kit.Kit.Row();
    private readonly VBoxContainer _left = Kit.Kit.Column();
    private readonly HBoxContainer _headRow = Kit.Kit.Row();
    private readonly VBoxContainer _headNames = Kit.Kit.Column();
    private readonly Label _jobName = Kit.Kit.Text(KitStyle.BodyBold, wrap: true);
    private readonly Label _levels = Kit.Kit.Text(KitStyle.Caption, wrap: true);
    private readonly Tag _points = new(string.Empty, TagKind.Sun);
    private readonly Well _treeWell = new() { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly SkillTreeView _tree;
    private readonly Well _barWell = new();
    private readonly SkillBarStrip _bar;
    private readonly DetailSheet _detail = new();
    private readonly Pips _pips = new();
    private readonly Tag _kindTag = new(string.Empty, TagKind.Outlined);
    private readonly Tag _barTag = new();
    private readonly SkillCostView _cost = new();
    private readonly VBoxContainer _needs = Kit.Kit.Column();
    private readonly List<(HBoxContainer Row, UiGlyph Glyph, Label Text)> _needRows = new();
    private readonly Label _hint = Kit.Kit.Text(KitStyle.Caption, wrap: true);
    private readonly KitButton _learn = new(UiText.Learn, ButtonKind.Primary, ButtonSize.Normal, UiKeys.Glyphs.Up);
    private readonly KitButton _put = new(UiText.PutOnBar, ButtonKind.Secondary, ButtonSize.Normal, UiKeys.Glyphs.Drag);
    private readonly KitButton _changeJob = new(UiText.ChangeJob, ButtonKind.Primary) { Visible = false };
    private readonly KitButton _back = new(UiText.Back, ButtonKind.Secondary, ButtonSize.Icon, UiKeys.Glyphs.Left) { Visible = false };
    private readonly ConfirmSheet _confirm = new();
    private readonly List<KitFact> _facts = new();
    private readonly List<SkillCostRow> _costRows = new();
    private readonly List<JobChoice> _jobRows = new();
    private readonly List<JobChoice> _sampleJobs = new();
    private readonly JobChangePrompt _prompt = new();
    private readonly BarPlacement _placement = new();
    // The layout check's skills (T-1046): a small tree of the longest names in every state.
    private readonly List<SkillRow> _sampleRows = new();
    private readonly Dictionary<string, SkillDisplay> _sampleSkills = new(StringComparer.Ordinal);
    private readonly string?[] _sampleBar;
    private int _samplePoints;
    private bool _sampleSkillsOn;
    private bool _samples;
    private string _sampleName = string.Empty;
    private string _question = string.Empty;
    private string? _selected;
    private KitMetrics _metrics = KitMetrics.Default;
    private bool _compact;      // a short screen or one column: the list, the bar in the detail, only the actions pinned
    private bool _oneColumn;    // the detail lies over the list
    private bool _arranged;
    private bool _lifted;
    private bool _dragging;
    private int _dragOver = -1;
    private bool _dragOverOff;
    private int _serial;        // moves on a selection, a drag state or a layout: the next refresh redraws
    private int _shownSerial = -1, _shownList = -1, _shownBar = -1, _shownPage = -1, _shownPrompt = -1, _shownPlacement = -1, _shownLevels = -1;

    /// <summary>T-816: how see-through the panel is while a row is lifted where the bar is the HUD's own (a short screen): the bar it lies over must show.</summary>
    public const float LiftedAlpha = 0.22f;

    /// <summary>Builds the panel (closed) under <paramref name="parent"/>; every button it makes goes into <paramref name="interactive"/>.</summary>
    public SkillPanel(Control parent, ClientSession session, DisplayBundle bundle, List<Control> interactive, Action tap)
    {
        _session = session;
        _bundle = bundle;
        _interactive = interactive;
        _tap = tap;
        _sampleBar = new string?[session.Skills.Bar.Count];
        _tree = new SkillTreeView(this);
        _bar = new SkillBarStrip(this);
        parent.AddChild(_frame);
        parent.AddChild(_confirm);

        _frame.HeaderSlot.AddChild(_jobsJump);
        _frame.HeaderSlot.AddChild(_stats);
        _frame.Body.AddChild(_columns);
        _left.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _detail.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _columns.AddChild(_left);
        _columns.AddChild(_detail);

        _headNames.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _headNames.AddChild(_jobName);
        _headNames.AddChild(_levels);
        _headRow.AddChild(_headNames);
        _headRow.AddChild(_points);
        _left.AddChild(_headRow);
        _treeWell.AddChild(_scroll);
        _scroll.AddChild(_tree);
        _tree.FollowScroll(_scroll);
        _left.AddChild(_treeWell);
        _barWell.AddChild(_bar);
        _left.AddChild(_barWell);

        _detail.Marks.AddChild(_pips);
        _detail.Marks.AddChild(_kindTag);
        _detail.Marks.AddChild(_barTag);
        _detail.Middle.AddChild(_cost);
        _detail.Middle.AddChild(_needs);
        foreach (var button in new[] { _learn, _put, _changeJob })
        {
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;   // a long skill name in "Learn ... first" wraps: never wider than the sheet
            button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        }

        _tree.RowPressed += OnRow;
        _tree.RowInput += (index, button, input) => RowInput?.Invoke(index, button, input);
        _tree.JobPressed += OnJobRow;
        _bar.SlotPressed += OnBarSlot;
        _bar.OffPressed += OnOffBar;
        _bar.PagePressed += OnBarPage;   // T-1082
        _jobsJump.Pressed += OnJobsJump;
        _changeJob.Pressed += OnChangeJob;
        _confirm.Confirmed += OnConfirmJob;
        _confirm.Cancelled += OnCancelJob;
        _learn.Pressed += OnLearn;
        _put.Pressed += OnPut;
        _back.Pressed += OnBack;
        _frame.CloseRequested += () =>
        {
            _tap();
            if (_samples) ClearSamples();
            else SetOpen(false);
        };
        _stats.Pressed += () =>
        {
            _tap();
            SetOpen(false);
            ShowStats?.Invoke();
        };
        foreach (var control in new Control[] { _frame.Surface, _frame.CloseButton, _stats, _jobsJump, _learn, _put, _changeJob, _back, _confirm, _scroll, _detail.Scroll })
            _interactive.Add(control);
    }

    // ---- what the painted parts read ----

    /// <inheritdoc />
    public IReadOnlyList<SkillRow> Rows => _sampleSkillsOn ? _sampleRows : _session.Skills.Rows;

    /// <inheritdoc />
    public string JobId => _sampleSkillsOn ? SampleOwnJob : _session.Skills.JobId;

    /// <inheritdoc />
    public SkillDisplay? Skill(string skillId) => _sampleSkillsOn && _sampleSkills.TryGetValue(skillId, out var sample) ? sample : _bundle.Skill(skillId);

    /// <inheritdoc />
    public string NameOf(string id) => (_sampleSkillsOn || _samples) && id.StartsWith(SampleJobPrefix, StringComparison.Ordinal) ? _sampleName : _bundle.NameOf(id);

    /// <inheritdoc />
    public bool CanPlace(string skillId) => _sampleSkillsOn ? SampleRow(skillId) is { Level: > 0 } && Skill(skillId) is { Passive: false } : _session.Skills.CanPlace(skillId);

    /// <inheritdoc />
    public int SlotOf(string skillId) => _sampleSkillsOn ? Array.IndexOf(_sampleBar, skillId) : _session.Skills.SlotOf(skillId);

    /// <inheritdoc />
    public string? SkillAt(int slot) => _sampleSkillsOn ? (slot >= 0 && slot < _sampleBar.Length ? _sampleBar[slot] : null) : _session.Skills.SkillAt(slot);

    /// <inheritdoc />
    public int BarSlots => _session.Hotbar.PageSize;   // T-1082: one page, as the arc shows

    /// <inheritdoc />
    public int BarIndex(int shown) => _session.Hotbar.BarIndex(shown);

    /// <inheritdoc />
    public (int Page, int Pages) BarPage => (_session.Hotbar.Page, _session.Hotbar.PageCount);

    private int Points => _sampleSkillsOn ? _samplePoints : _session.Skills.Points;

    private SkillRow? SampleRow(string skillId)
    {
        foreach (var row in _sampleRows)
            if (row.SkillId == skillId) return row;
        return null;
    }

    // ---- for the HUD's drag (T-816) and the scripted runs ----

    /// <summary>
    /// T-816: every pointer event on a skill's node (the row's index in the book, the node's button, the event), before the node's own press: the HUD runs the long
    /// press and the drag there, as it does for the bar's slots. A touch reaches a button as mouse events on a phone too.
    /// </summary>
    public Action<int, Button, InputEvent>? RowInput { get; set; }

    /// <summary>T-816: asked before a node's press does anything: true when the lift that made it ended a drag (never a press then).</summary>
    public Func<bool>? SwallowRowPress { get; set; }

    /// <summary>T-816: the skill of the row at <paramref name="index"/> as shown now, or null.</summary>
    public string? RowSkill(int index) => index >= 0 && index < Rows.Count ? Rows[index].SkillId : null;

    /// <summary>T-816: the node's button of the row at <paramref name="index"/>, or null.</summary>
    public Button? Row(int index) => index >= 0 && index < Rows.Count && index < _tree.RowButtons.Count ? _tree.RowButtons[index] : null;

    /// <summary>T-816: how far the tree is scrolled (canvas units). The HUD holds it still while a skill is lifted, so the lift never fights the scroll.</summary>
    public int ScrollValue
    {
        get => _scroll.ScrollVertical;
        set
        {
            if (_scroll.ScrollVertical != value) _scroll.ScrollVertical = value;
        }
    }

    /// <summary>Where the panel is on screen (canvas).</summary>
    public Rect2 PanelRect => _frame.GetGlobalRect();

    /// <summary>T-816: true while a skill is lifted from the panel.</summary>
    public bool Lifted => _lifted;

    /// <summary>
    /// T-1046: true while the bar drawn in the panel is where a dragged skill is dropped: the panel is open on a screen with room for it. On a short screen the
    /// drop goes to the HUD's own arc, and the panel turns see-through for it.
    /// </summary>
    public bool BarInPanel => _frame.Visible && !_compact;

    /// <summary>T-1046: the slot of the panel's bar under a canvas point, or -1.</summary>
    public int BarSlotUnder(Vector2 at) => BarInPanel ? _bar.SlotUnder(at) : -1;

    /// <summary>T-1046: true when a canvas point is over the panel's "Off the bar" target.</summary>
    public bool OverOffBar(Vector2 at) => BarInPanel && _bar.OverOff(at);

    /// <summary>T-1046: a slot of the panel's bar, on the canvas.</summary>
    public Rect2 BarSlotRect(int index) => _bar.SlotRect(index);

    /// <summary>T-1046: the panel's "Off the bar" target, on the canvas.</summary>
    public Rect2 OffBarRect => _bar.OffRect;

    /// <summary>The bar drawn in the panel (for the scripted runs).</summary>
    public SkillBarStrip Bar => _bar;

    /// <summary>T-816: a skill was lifted (or put down). Where the bar is the HUD's own the panel turns see-through so it shows, and back.</summary>
    public void SetLifted(bool lifted)
    {
        if (_lifted == lifted) return;
        _lifted = lifted;
        _frame.Modulate = lifted && !BarInPanel ? new Color(1, 1, 1, LiftedAlpha) : Colors.White;
    }

    /// <summary>T-1046: the drag as the HUD runs it: whether a skill is lifted, the slot under the finger and whether it is over "Off the bar". The panel's bar lights them.</summary>
    public void SetDrag(bool dragging, int over, bool overOff)
    {
        if (_dragging == dragging && _dragOver == over && _dragOverOff == overOff) return;
        _dragging = dragging;
        _dragOver = over;
        _dragOverOff = overOff;
        _serial++;
    }

    /// <summary>Raised by the Stats button, after the panel closed: the HUD opens the stats panel (T-503).</summary>
    public Action? ShowStats { get; set; }

    /// <summary>The Stats button (for the scripted run).</summary>
    public Button StatsButton => _stats;

    /// <summary>Kept for the HUD: the panel's icons come from the theme through the kit's icon control.</summary>
    public Func<string, Texture2D?>? IconLoader { get; set; }

    /// <summary>True while the panel is open.</summary>
    public bool Open => _frame.Visible;

    /// <summary>The skills' nodes now shown, in the book's order, with the skill each stands for (for the scripted run).</summary>
    public IReadOnlyList<(Button Button, string Skill)> RowButtons
    {
        get
        {
            var list = new List<(Button, string)>();
            for (var i = 0; i < Rows.Count && i < _tree.RowButtons.Count; i++) list.Add((_tree.RowButtons[i], Rows[i].SkillId));
            return list;
        }
    }

    /// <summary>Where the panel and its parts are on screen now (for the scripted run's layout line).</summary>
    public string Layout =>
        $"panel {_frame.GetGlobalRect()}, tree {_scroll.GetGlobalRect()} ({(_tree.ListMode ? "list" : "tree")}, {_tree.Tree.Columns} columns, {_tree.Tree.Links.Count} connectors), detail {_detail.GetGlobalRect()}, bar {(BarInPanel ? "in the panel" : "in the detail")}, learn {_learn.GetGlobalRect()} (visible {_learn.Visible})";

    /// <summary>The Learn button (for the scripted run).</summary>
    public Button LearnButton => _learn;

    /// <summary>The "Put on bar" button (for the scripted run).</summary>
    public Button PutOnBarButton => _put;

    /// <summary>True while "Put on bar" waits for a slot.</summary>
    public bool PlacementArmed => _placement.Armed;

    /// <summary>The help the panel shows for a learned active skill: where the bar is in the panel, how to drop on it; else how to drag onto the HUD's bar.</summary>
    public string PlaceHelp => BarInPanel ? UiText.SkillDragHelp : UiText.HoldToPlace;

    /// <summary>The words on a skill's node: its level and its tags (for the scripted run).</summary>
    public string RowWords(string skillId)
    {
        if (FindRow(skillId) is not { } row) return string.Empty;
        var view = new SkillNodeView();
        view.Fill(row, Skill(skillId) is { Passive: true }, CanPlace(skillId), SlotOf(skillId));
        return UiText.SkillLevel(row.Level, row.Max) + " " + string.Join(" ", view.Tags.Select(t => t.Text));
    }

    /// <summary>The detail's cost table (for the scripted run).</summary>
    public SkillCostView CostTable => _cost;

    /// <summary>T-1031: the job rows now shown, in order, with the job each stands for and whether it is open (for the scripted run).</summary>
    public IReadOnlyList<(Button Button, string Job, bool Open)> JobRows
    {
        get
        {
            var list = new List<(Button, string, bool)>();
            for (var i = 0; i < _jobRows.Count && i < _tree.JobButtons.Count; i++) list.Add((_tree.JobButtons[i], _jobRows[i].JobId, _jobRows[i].State == JobChoiceState.Open));
            return list;
        }
    }

    /// <summary>T-1031: the words on the job row at <paramref name="index"/>: the job's name and its state (for the scripted run).</summary>
    public string JobRowWords(int index) =>
        index < 0 || index >= _jobRows.Count ? string.Empty : _jobRows[index].Name + " " + (_jobRows[index].State == JobChoiceState.Open ? UiText.JobOpen : UiText.JobClosed);

    /// <summary>T-1031: the buttons of a job change: the jump to the job list, Change job, and the question's confirmation and Cancel (for the scripted run).</summary>
    public (Button Jump, Button Change, Button Confirm, Button Cancel) JobButtons => (_jobsJump, _changeJob, _confirm.Buttons.Action, _confirm.Buttons.Safe);

    /// <summary>T-1031: true when the row of the job list at <paramref name="index"/> lies inside the tree's window now (for the scripted run).</summary>
    public bool JobRowInView(int index) =>
        index >= 0 && index < _jobRows.Count && _scroll.IsVisibleInTree() && _scroll.GetGlobalRect().Intersects(_tree.JobButtons[index].GetGlobalRect());

    /// <summary>T-1031: scrolls the tree so the job row at <paramref name="index"/> shows (for the scripted run; a finger drags the list).</summary>
    public void ShowJobRow(int index)
    {
        if (index < 0 || index >= _jobRows.Count) return;
        if (_oneColumn && (_selected is not null || _prompt.Selected is not null))
        {
            _selected = null;
            _prompt.Clear();
            _serial++;
            Refresh();
        }
        _scroll.EnsureControlVisible(_tree.JobButtons[index]);
    }

    /// <summary>The job line and the points, the hint, the detail's name and words, and the question while it is asked (for the scripted run).</summary>
    public string StatusText =>
        _jobName.Text + " " + _levels.Text + "   " + _points.Text + " | " + _hint.Text + " | " + _detail.NameLabel.Text + " " + _detail.TextLabel.Text + (_confirm.Open ? " | " + _question : string.Empty);

    // ---- samples ----

    /// <summary>
    /// T-1031, for the layout check: the panel open with a job list of the longest names and descriptions, open and closed rows, the first one selected and, with
    /// <paramref name="confirming"/>, the question and its two buttons showing. Nothing is sent. <see cref="ClearSamples"/> ends it.
    /// </summary>
    public void ShowSamples(string longName, bool confirming)
    {
        _samples = true;
        _sampleSkillsOn = false;
        _sampleName = longName;
        _sampleJobs.Clear();
        for (var i = 0; i < SampleJobRows; i++)
            _sampleJobs.Add(new JobChoice(SampleJobPrefix + i, longName, longName + " " + longName + " " + longName, null,
                i < SampleOpenJobRows ? JobChoiceState.Open : JobChoiceState.Closed));
        _frame.Visible = true;
        _selected = null;
        _placement.Clear();
        _prompt.Clear();
        _prompt.Select(_sampleJobs[0].JobId);
        if (confirming) _prompt.Ask(_sampleJobs);
        _serial++;
        Refresh();
    }

    /// <summary>
    /// T-1046, for the layout check and the pictures: the panel open on a small tree of skills with the longest names (two sections, requirements, a passive and
    /// a locked skill, the bar filled), in one of its states. Nothing is sent. <see cref="ClearSamples"/> ends it.
    /// </summary>
    public void ShowStateSample(SkillSampleState state, string longName)
    {
        _samples = true;
        _sampleSkillsOn = true;
        _sampleName = longName;
        _sampleJobs.Clear();
        _samplePoints = state == SkillSampleState.NoPoints ? 0 : 3;
        _sampleRows.Clear();
        _sampleSkills.Clear();
        Array.Clear(_sampleBar, 0, _sampleBar.Length);
        string Id(int i) => SampleSkillPrefix + i;
        void Add(int i, string job, int level, int max, bool passive, params (int Skill, int Level)[] requires)
        {
            _sampleSkills[Id(i)] = new SkillDisplay(Id(i), longName, UiText.KitSample.DetailText, max, passive, passive ? 0 : 2, false, false, i % 2 == 0 ? 1500 : (int?)null,
                _bundle.SkillIds.Count == 0 ? null : _bundle.Skill(_bundle.SkillIds[i % _bundle.SkillIds.Count])?.Icon)   // a real icon: the picture costs what a real tree costs to draw
            {
                SpCosts = new long[] { 12, 14, 16, 18, 20 }, CurrencyCosts = i == 3 ? new long[] { 14, 18, 22, 26, 30 } : Array.Empty<long>(), CooldownsMs = new long[] { 10000, 10000, 9500, 9000, 8500 },
            };
            var needs = new List<SkillNeed>();
            var missing = new List<SkillNeed>();
            foreach (var (skill, needLevel) in requires)
            {
                var need = new SkillNeed(Id(skill), needLevel);
                needs.Add(need);
                if ((SampleRow(Id(skill))?.Level ?? 0) < needLevel) missing.Add(need);
            }
            var rowState = level >= max ? SkillState.Maxed : missing.Count == 0 && _samplePoints > 0 ? SkillState.Learnable : level > 0 ? SkillState.Learned : SkillState.Locked;
            _sampleRows.Add(new SkillRow(job, Id(i), level, max, rowState, missing) { Requires = needs });
        }
        Add(0, SampleParentJob, 5, 5, false);
        Add(1, SampleParentJob, 1, 1, false);
        Add(2, SampleOwnJob, 5, 5, false);
        Add(3, SampleOwnJob, 3, 5, false, (2, 3));
        Add(4, SampleOwnJob, 2, 5, true);
        Add(5, SampleOwnJob, 0, 5, false, (4, 3));
        Add(6, SampleOwnJob, 0, 3, false, (3, 5), (2, 5));
        var slot = 0;
        foreach (var row in _sampleRows)
            if (slot < _sampleBar.Length && CanPlace(row.SkillId) && !(state == SkillSampleState.Max && row.SkillId == Id(0))) _sampleBar[slot++] = row.SkillId;
        _frame.Visible = true;
        _prompt.Clear();
        _placement.Clear();
        _selected = Id(state switch { SkillSampleState.Locked => 5, SkillSampleState.Passive => 4, SkillSampleState.Max => 0, _ => 3 });
        if (state == SkillSampleState.Armed) _placement.Toggle(_selected, CanPlace(_selected));
        _serial++;
        Refresh();
    }

    /// <summary>Ends the samples and closes the panel.</summary>
    public void ClearSamples()
    {
        _samples = false;
        _sampleSkillsOn = false;
        _prompt.Clear();
        _placement.Clear();
        _serial++;
        SetOpen(false);
        _frame.Visible = false;
        _confirm.Close();
    }

    /// <summary>Opens or closes the panel; opening clears the selection.</summary>
    public void SetOpen(bool open)
    {
        if (open == _frame.Visible) return;
        _frame.Visible = open;
        SetLifted(false);
        _placement.Clear();
        if (open)
        {
            _selected = null;
            _prompt.Clear();
        }
        else _confirm.Close();
        _serial++;
        Refresh();
    }

    // ---- layout ----

    /// <summary>Lays the panel out for a screen and UI scale (called on every layout of the HUD).</summary>
    public void ApplyMetrics(KitMetrics metrics)
    {
        _metrics = metrics;
        var unit = metrics.Px(1);
        var (_, _, widthDp, _) = KitRules.PanelRect(metrics.SafeWidth / unit, metrics.SafeHeight / unit, metrics.Short);
        var body = widthDp - 2 * UiSizes.PanelPadding.For(metrics.Short) - 6;
        var oneColumn = KitRules.Columns(body, 2) < 2;
        var compact = metrics.Short || oneColumn;
        if (!_arranged || compact != _compact || oneColumn != _oneColumn) Arrange(compact, oneColumn);
        int Px(double dp) => Mathf.RoundToInt((float)metrics.Px(dp));
        _columns.AddThemeConstantOverride("separation", Px(UiSizes.PanelGap.For(metrics.Short)));
        _left.AddThemeConstantOverride("separation", Px(metrics.Short ? 6 : 10));
        _headRow.AddThemeConstantOverride("separation", Px(8));
        _headNames.AddThemeConstantOverride("separation", 0);
        _needs.AddThemeConstantOverride("separation", Px(2));
        foreach (var (row, _, _) in _needRows) row.AddThemeConstantOverride("separation", Px(5));
        _left.SizeFlagsStretchRatio = metrics.Short ? 1f : 1.5f;
        UiSkin.ApplyScale(_frame, metrics);
        UiSkin.ApplyScale(_confirm, metrics);
        UiSkin.ApplyScale(_bar, metrics);   // it may be outside the tree while it moves
        _frame.Fit(metrics, Vector2.Zero);
        _serial++;
    }

    /// <summary>Puts the parts where this screen has them: the bar under the tree or in the detail, the actions stacked or in one row, the detail beside the list or over it.</summary>
    private void Arrange(bool compact, bool oneColumn)
    {
        _arranged = true;
        _compact = compact;
        _oneColumn = oneColumn;
        _tree.ListMode = compact;
        _bar.Compact = compact;
        _detail.HeaderScrolls = compact;
        Move(_bar, compact ? _detail.Middle : _barWell);
        _barWell.Visible = !compact;
        _detail.Middle.MoveChild(_cost, Math.Max(0, _detail.Comparisons.GetIndex() - 1));   // the table, then the Target line
        if (compact)
        {
            // Only the actions stay pinned, in one row: a short screen has no height for more.
            Move(_hint, _detail.Middle);
            Move(_learn.ReasonLabel, _detail.Middle);
            foreach (var button in new Control[] { _back, _put, _changeJob, _learn }) Move(button, _detail.Actions);
        }
        else
        {
            foreach (var control in new Control[] { _learn.ReasonLabel, _learn, _changeJob, _put, _hint, _back }) Move(control, _detail.Pinned);
        }
        _detail.Actions.Visible = compact;
        _serial++;
    }

    private static void Move(Control control, Node parent)
    {
        if (control.GetParent() == parent)
        {
            parent.MoveChild(control, -1);
            return;
        }
        control.GetParent()?.RemoveChild(control);
        parent.AddChild(control);
    }

    /// <summary>What does not fit in the painted parts (the rest of the panel is checked with every other control): words cut in the tree, the bar or the table.</summary>
    public void FindProblems(List<string> into)
    {
        if (!_frame.Visible) return;
        _tree.FindProblems(into, "the skill tree");
        _bar.FindProblems(into, "the bar in the skill panel");
        _cost.FindProblems(into, "the skill's cost table");
    }

    // ---- drawing ----

    /// <summary>Redraws from the skill book when its list, the bar, a selection or a prompt changed. Nothing while closed, and nothing for a cooldown frame.</summary>
    public void Refresh()
    {
        if (!_frame.Visible) return;
        var book = _session.Skills;
        var choices = Choices;
        _prompt.Sync(choices);   // a job that left the list is no longer selected; one that closed is no longer being confirmed
        if (_selected is not null && FindRow(_selected) is null) _selected = null;
        _placement.Sync(_selected, _selected is not null && CanPlace(_selected));
        var levels = _session.World.Exp is { } exp ? exp.JobLevel * 1000 + exp.BaseLevel : 0;
        // The book's own counter moves every frame a cooldown runs; the list's moves only when the server's list arrives, and the bar's when its order does.
        if (_shownSerial == _serial && _shownList == book.JobListVersion && _shownBar == book.BarVersion && _shownPage == _session.Hotbar.PageVersion && _shownPrompt == _prompt.Version &&
            _shownPlacement == _placement.Version && _shownLevels == levels) return;
        if (_shownPage != _session.Hotbar.PageVersion) _bar.PageChanged();   // T-1082
        _shownPage = _session.Hotbar.PageVersion;
        _shownSerial = _serial;
        _shownList = book.JobListVersion;
        _shownBar = book.BarVersion;
        _shownPrompt = _prompt.Version;
        _shownPlacement = _placement.Version;
        _shownLevels = levels;
        Redraw(choices);
    }

    /// <summary>The job list the panel shows: the book's, or the layout check's.</summary>
    private IReadOnlyList<JobChoice> Choices => _samples ? _sampleJobs : _session.Skills.JobList;

    private void Redraw(IReadOnlyList<JobChoice> choices)
    {
        var step = _prompt.Step(choices);
        var job = JobChoices.Find(choices, _prompt.Selected);
        var current = _samples ? _sampleName : _bundle.NameOf(JobId);

        // The head line.
        if (_jobName.Text != current) _jobName.Text = current;
        var exp = _session.World.Exp;
        var levels = _samples ? UiText.SkillHeadLevels(99, 99) : exp is null ? string.Empty : UiText.SkillHeadLevels(exp.JobLevel, exp.BaseLevel);
        if (_levels.Text != levels) _levels.Text = levels;
        _levels.Visible = levels.Length > 0;
        var points = UiText.SkillPoints(Points);
        if (_points.Text != points) _points.Text = points;
        _points.Kind = Points > 0 ? TagKind.Sun : TagKind.Outlined;

        // The tree and the bar.
        _jobRows.Clear();
        for (var i = 0; i < choices.Count; i++) _jobRows.Add(choices[i]);
        _tree.SetContent(step == JobPromptStep.None ? _selected : null, choices, _prompt.Selected);
        var row = step != JobPromptStep.None || _selected is null ? null : FindRow(_selected);
        _bar.SetState(_placement.Armed, row is not null && SlotOf(row.SkillId) >= 0, _dragging, _dragging ? _dragOver : -1, _dragging && _dragOverOff);
        _bar.QueueRedraw();

        // The detail: the selected skill's, the selected job's, or the words that say what to do.
        if (row is not null) DrawSkill(row);
        else if (job is not null && step != JobPromptStep.None) DrawJob(job, step);
        else DrawNothing();
        _changeJob.Visible = step == JobPromptStep.Offer;
        if (step == JobPromptStep.Confirm && job is not null)
        {
            _question = UiText.ChangeJobQuestion(job.Name, current);
            if (!_confirm.Open) _confirm.Ask(_question, string.Empty, UiText.Cancel, UiText.ConfirmChangeJob);
        }
        else if (_confirm.Open) _confirm.Close();

        // Open jobs may be below the skills, out of sight: while none is selected, one button says how many there are and scrolls to them.
        var open = JobChoices.OpenCount(choices);
        _jobsJump.Visible = open > 0 && step == JobPromptStep.None;
        if (_jobsJump.Visible) _jobsJump.SetWords(UiText.JobsOpen(open));

        // One column: the detail lies over the list while something is selected.
        var showDetail = !_oneColumn || row is not null || step != JobPromptStep.None;
        _detail.Visible = showDetail;
        _left.Visible = !_oneColumn || !showDetail;
        _back.Visible = _oneColumn && showDetail;
    }

    private void DrawSkill(SkillRow row)
    {
        var skill = Skill(row.SkillId);
        var name = NameOf(row.SkillId);
        var canPlace = CanPlace(row.SkillId);
        var slot = SlotOf(row.SkillId);
        _detail.SetHeader(skill?.Icon, name, UiText.SkillLevelOf(row.Level, row.Max));
        _pips.Visible = true;
        _pips.Set(row.Max, row.Level);
        _kindTag.Visible = true;
        var kind = skill is { Passive: true } ? UiText.Passive : UiText.SkillActive;
        if (_kindTag.Text != kind) _kindTag.Text = kind;
        _barTag.Visible = canPlace;
        if (canPlace)
        {
            var bar = slot >= 0 ? UiText.OnBarSlot(slot) : UiText.OffTheBar;
            if (_barTag.Text != bar) _barTag.Text = bar;
            _barTag.Kind = slot >= 0 ? TagKind.Dark : TagKind.Outlined;
        }
        _detail.SetText(skill?.Description ?? string.Empty);
        _costRows.Clear();
        _facts.Clear();
        if (skill is not null)
        {
            SkillCostTable.Fill(skill, row.Level, row.Max, _bundle.CurrencyName, _costRows);
            var target = SkillCostTable.TargetLine(skill, row.Level);
            if (target.Length > 0) _facts.Add(new KitFact(UiText.SkillTargetLabel, target));
        }
        _cost.Set(SkillCostTable.HasNow(row.Level) ? UiText.SkillNow(row.Level) : null, SkillCostTable.HasNext(row.Level, row.Max) ? UiText.SkillNext(row.Level + 1) : null, _costRows);
        _detail.SetFacts(_facts);
        DrawNeeds(row);

        var learn = SkillLearnRules.For(row, Points, NameOf, _compact);
        _learn.Visible = learn.Visible;
        if (learn.Visible)
        {
            _learn.SetWords(learn.Words);
            _learn.SetOff(learn.Off, learn.Reason);
        }
        else _learn.SetOff(true);
        _learn.ReasonLabel.Visible = learn.Visible && learn.Reason.Length > 0;
        _put.Visible = canPlace;
        _put.SetWords(_placement.Armed ? UiText.PutOnBarCancel : UiText.PutOnBar);
        _put.Kind = learn.Visible ? ButtonKind.Secondary : ButtonKind.Primary;   // at the highest level it is the main button
        _bar.Visible = !_compact || canPlace;
        var hint = skill is { Passive: true } ? UiText.PassiveWorks : _placement.Armed ? UiText.TapASlot : canPlace ? PlaceHelp : string.Empty;
        SetHint(hint);
    }

    private void DrawNeeds(SkillRow row)
    {
        var needs = row.Requires;
        while (_needRows.Count < needs.Count)
        {
            var line = Kit.Kit.Row();
            var glyph = new UiGlyph(UiKeys.Glyphs.Lock, UiTokens.Danger, 16) { SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
            var text = Kit.Kit.Text(KitStyle.Muted, wrap: true);
            text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            line.AddChild(glyph);
            line.AddChild(text);
            line.AddThemeConstantOverride("separation", Mathf.RoundToInt((float)_metrics.Px(5)));
            _needs.AddChild(line);
            _needRows.Add((line, glyph, text));
        }
        for (var i = 0; i < _needRows.Count; i++)
        {
            var (line, glyph, text) = _needRows[i];
            line.Visible = i < needs.Count;
            if (i >= needs.Count) continue;
            var have = _sampleSkillsOn ? SampleRow(needs[i].SkillId)?.Level ?? 0 : _session.Skills.Level(needs[i].SkillId);
            var lacking = have < needs[i].Level;
            var words = UiText.NeedsHave(NameOf(needs[i].SkillId), needs[i].Level, have);
            if (text.Text != words) text.Text = words;
            // Lacking: a padlock and bold red words; met: a tick and plain ones. Never the colour alone.
            text.ThemeTypeVariation = lacking ? KitStyle.Worse : KitStyle.Muted;
            glyph.Key = lacking ? UiKeys.Glyphs.Lock : UiKeys.Glyphs.Check;
            glyph.Tint = UiSkin.C(lacking ? UiTokens.Danger : UiTokens.Ok);
        }
        _needs.Visible = needs.Count > 0;
    }

    private void DrawJob(JobChoice job, JobPromptStep step)
    {
        _detail.SetHeader(job.Icon, job.Name, job.State == JobChoiceState.Open ? UiText.JobOpen : UiText.JobClosed);
        _detail.SetText(job.Description ?? string.Empty);
        ClearSkillParts();
        SetHint(step == JobPromptStep.Unavailable ? UiText.JobUnavailable(job.Name) : UiText.JobOffer(job.Name));
    }

    private void DrawNothing()
    {
        _detail.SetHeader(null, string.Empty);
        _detail.SetText(UiText.PickASkill);
        ClearSkillParts();
        SetHint(string.Empty);
    }

    private void ClearSkillParts()
    {
        _pips.Visible = _kindTag.Visible = _barTag.Visible = false;
        _costRows.Clear();
        _facts.Clear();
        _cost.Set(null, null, _costRows);
        _detail.SetFacts(_facts);
        _needs.Visible = false;
        _learn.Visible = false;
        _learn.ReasonLabel.Visible = false;
        _put.Visible = false;
        _bar.Visible = !_compact;   // in the detail it belongs to a selected skill; under the tree it always shows
    }

    private void SetHint(string words)
    {
        if (_hint.Text != words) _hint.Text = words;
        _hint.Visible = words.Length > 0;
    }

    private SkillRow? FindRow(string skillId)
    {
        var rows = Rows;
        for (var i = 0; i < rows.Count; i++)
            if (rows[i].SkillId == skillId) return rows[i];
        return null;
    }

    // ---- presses ----

    private void OnRow(int index)
    {
        if (SwallowRowPress?.Invoke() == true) return;   // T-816: this lift ended a drag: never a press
        _tap();
        if (index < 0 || index >= Rows.Count) return;
        _selected = Rows[index].SkillId;
        _prompt.Clear();   // the detail is this skill's now
        _serial++;
        Refresh();
    }

    private void OnLearn()
    {
        _tap();
        if (_learn.Disabled || _samples) return;
        if (_selected is not null) _session.LearnSkill(_selected);   // the server spends the point; the new list comes back
    }

    private void OnPut()
    {
        _tap();
        _placement.Toggle(_selected, _selected is not null && CanPlace(_selected));
        Refresh();
    }

    private void OnBarSlot(int slot)
    {
        _tap();
        if (_placement.Take() is { } skill && !_samples) _session.PlaceSkillOnBar(skill, slot);   // the same call the drag makes
        Refresh();
    }

    /// <summary>T-1082: the bar's page button: the next page, here and on the arc.</summary>
    private void OnBarPage()
    {
        _tap();
        _session.Hotbar.NextPage();
        Refresh();
    }

    private void OnOffBar()
    {
        _tap();
        if (_samples || _selected is null) return;
        if (_session.Skills.SlotOf(_selected) is var slot and >= 0) _session.TakeSkillOffBar(slot);
        Refresh();
    }

    private void OnBack()
    {
        _tap();
        _selected = null;
        _prompt.Clear();
        _serial++;
        Refresh();
    }

    private void OnJobRow(int index)
    {
        _tap();
        if (index < 0 || index >= _jobRows.Count) return;
        _selected = null;   // the detail is this job's now
        _prompt.Select(_jobRows[index].JobId);
        _serial++;
        Refresh();
    }

    private void OnJobsJump()
    {
        _tap();
        if (_oneColumn && _selected is not null)
        {
            _selected = null;
            _serial++;
            Refresh();
        }
        _scroll.ScrollVertical = Mathf.RoundToInt(_tree.JobsTop);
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
}
