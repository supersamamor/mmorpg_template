using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Skills;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene;

/// <summary>What the skill panel's painted parts read (T-1046): the player's book, or the layout check's sample of the longest words.</summary>
public interface ISkillSource
{
    /// <summary>The rows of the tree, in the book's order.</summary>
    IReadOnlyList<SkillRow> Rows { get; }

    /// <summary>The player's own job.</summary>
    string JobId { get; }

    /// <summary>The bundle's record of a skill, or null.</summary>
    SkillDisplay? Skill(string skillId);

    /// <summary>A display name (a skill's, a job's).</summary>
    string NameOf(string id);

    /// <summary>True for a learned active skill: it may go on the bar.</summary>
    bool CanPlace(string skillId);

    /// <summary>The bar slot of a skill, or -1.</summary>
    int SlotOf(string skillId);

    /// <summary>The skill on a bar slot, or null.</summary>
    string? SkillAt(int slot);

    /// <summary>How many slots the bar shows at once (T-1082: one page, as the arc).</summary>
    int BarSlots { get; }

    /// <summary>T-1082: the bar index of slot <paramref name="shown"/> of the page shown, or -1.</summary>
    int BarIndex(int shown);

    /// <summary>T-1082: the page shown (0 first) and how many pages the bar has.</summary>
    (int Page, int Pages) BarPage { get; }
}

/// <summary>
/// The skill tree (T-1046, ARCHITECTURE §7.4 "Skills"): one painted control (<see cref="KitCanvas"/>) for every node, heading, connector and job row, so the
/// whole tree is a handful of draw calls plus one for each different icon in view. On an ordinary screen it is a tree (<see cref="SkillTreeLayout"/>): a node
/// sits under the skill it needs, with a connector from the needed skill (dashed while the requirement is not met). On a short screen it is a list in the
/// tree's reading order, drawn as the kit's list rows. The job list (T-1031) is its last section on both. A node shows its icon, its name (wrapped, never
/// cut), "Lv x/max" with pips, and its state in tags; a locked one has a dashed frame, a padlock and a grey icon; the selected one a navy ring. Each node and
/// job row has a touch target that draws nothing.
/// </summary>
public partial class SkillTreeView : KitCanvas, IKitControl
{
    private readonly ISkillSource _source;
    private readonly SkillTreeLayout _tree = new();
    private readonly List<Button> _rowButtons = new();
    private readonly List<Button> _jobButtons = new();
    private readonly List<Rect2> _rowRects = new();
    private readonly List<Rect2> _jobRects = new();
    private readonly List<(string Text, float Y, float Height)> _headings = new();
    private readonly List<SkillNodeView> _views = new();
    private readonly List<JobChoice> _jobs = new();
    private KitMetrics _metrics = UiSkin.Current.Metrics;
    private string? _selected;
    private string? _selectedJob;
    private bool _list;
    private float _laidWidth = -1;
    private float _jobsTop;
    private float _nodeWidth;

    /// <summary>A tree over <paramref name="source"/>.</summary>
    public SkillTreeView(ISkillSource source)
    {
        _source = source;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Paint = PaintTree;
        Resized += () =>
        {
            if (Mathf.Abs(Size.X - _laidWidth) < 0.5f) return;
            Relayout();
        };
    }

    /// <summary>The player tapped the node of the row with this index (<see cref="SkillBook.Rows"/>).</summary>
    public event Action<int>? RowPressed;

    /// <summary>Every pointer event on a node, before its press (the HUD runs the long press and the drag there).</summary>
    public event Action<int, Button, InputEvent>? RowInput;

    /// <summary>The player tapped the job row with this index.</summary>
    public event Action<int>? JobPressed;

    /// <summary>The node buttons, by row index.</summary>
    public IReadOnlyList<Button> RowButtons => _rowButtons;

    /// <summary>The job row buttons, by index in the job list.</summary>
    public IReadOnlyList<Button> JobButtons => _jobButtons;

    /// <summary>How many job rows show.</summary>
    public int JobCount => _jobs.Count;

    /// <summary>The top of the job list, for the jump button.</summary>
    public float JobsTop => _jobsTop;

    /// <summary>The layout (for the scripted runs' lines).</summary>
    public SkillTreeLayout Tree => _tree;

    /// <summary>True on a short screen: a list in the tree's reading order.</summary>
    public bool ListMode
    {
        get => _list;
        set
        {
            if (_list == value) return;
            _list = value;
            Relayout();
        }
    }

    /// <summary>Shows the source's rows again, with the selected skill and the job list with its selected job.</summary>
    public void SetContent(string? selectedSkill, IReadOnlyList<JobChoice> jobs, string? selectedJob)
    {
        _selected = selectedSkill;
        _selectedJob = selectedJob;
        _jobs.Clear();
        for (var i = 0; i < jobs.Count; i++) _jobs.Add(jobs[i]);
        Relayout();
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        if (metrics.Same(_metrics)) return;
        _metrics = metrics;
        Relayout();
    }

    // ---- sizes ----

    private float U(double dp) => (float)_metrics.Px(dp);
    private int NamePx => _metrics.Font(UiTokens.BodyDp);
    private int SmallPx => _metrics.Font(UiTokens.CaptionDp);
    private int HeadPx => _metrics.Font(UiTokens.SmallDp);
    private float NodeIcon => U(_list ? UiSizes.RowIcon.For(_metrics.Short) : UiSizes.ShopCardIcon.Normal);
    private float Pad => U(6);

    private SkillNodeView View(int row)
    {
        while (_views.Count <= row) _views.Add(new SkillNodeView());
        return _views[row];
    }

    private void Relayout()
    {
        var rows = _source.Rows;
        var width = Size.X;
        _laidWidth = width;
        _rowRects.Clear();
        _jobRects.Clear();
        _headings.Clear();
        for (var i = 0; i < rows.Count; i++)
        {
            var skill = _source.Skill(rows[i].SkillId);
            View(i).Fill(rows[i], skill is { Passive: true }, _source.CanPlace(rows[i].SkillId), _source.SlotOf(rows[i].SkillId));
            _rowRects.Add(default);
        }
        var edge = U(10);
        var y = 0f;
        if (width > 1 && rows.Count > 0)
        {
            if (_list)
            {
                // The tree's reading order needs the tree: laid out with any sizes, only its order and sections are used.
                _tree.Compute(rows, _source.JobId, new SkillTreeMetrics(width, 1, 1, 0, 0, 0, 0));
                var section = -1;
                y = U(4);
                foreach (var row in _tree.Order)
                {
                    var node = _tree.Nodes[row];
                    if (node.Section != section)
                    {
                        section = node.Section;
                        y += Heading(HeadingOf(_tree.Sections[section]), y, width);
                    }
                    var height = RowHeight(row, width - 2 * edge);
                    _rowRects[row] = new Rect2(edge, y, width - 2 * edge, height);
                    y += height + U(6);
                }
            }
            else
            {
                _nodeWidth = Mathf.Min(U(212), width - 2 * edge);   // 204 in the design; the kit's tags are a little wider than the drawing's
                var nodeHeight = U(78);
                for (var i = 0; i < rows.Count; i++) nodeHeight = Mathf.Max(nodeHeight, NodeHeight(i, _nodeWidth));
                // A heading is as high as its longest needs at this width: a long job name wraps, and is never cut.
                var heading = U(22);
                var jobs = new List<string>();
                foreach (var row in rows)
                    if (!jobs.Contains(row.JobId)) jobs.Add(row.JobId);
                foreach (var job in jobs)
                    heading = Mathf.Max(heading, KitPainter.Measure(HeadingOf(new SkillTreeSection(job, job == _source.JobId, 0)), HeadPx, true, width - 2 * edge).Y + U(4));
                _tree.Compute(rows, _source.JobId, new SkillTreeMetrics(width, _nodeWidth, nodeHeight, U(26), U(34), heading, edge));
                for (var i = 0; i < rows.Count; i++) _rowRects[i] = new Rect2((float)_tree.Nodes[i].X, (float)_tree.Nodes[i].Y, _nodeWidth, nodeHeight);
                foreach (var section in _tree.Sections) _headings.Add((HeadingOf(section), (float)section.Y - U(4), heading));
                y = (float)_tree.Height;
            }
        }
        _jobsTop = y;
        if (_jobs.Count > 0 && width > 1)
        {
            y += Heading(UiText.JobListHeading.ToUpperInvariant(), y, width) + U(2);
            for (var i = 0; i < _jobs.Count; i++)
            {
                var height = JobHeight(_jobs[i], width - 2 * edge);
                _jobRects.Add(new Rect2(edge, y, width - 2 * edge, height));
                y += height + U(6);
            }
        }
        y += U(4);
        var wanted = new Vector2(0, y);
        if (CustomMinimumSize != wanted) CustomMinimumSize = wanted;
        for (var i = 0; i < rows.Count; i++)
        {
            var button = RowButton(i);
            if (_rowRects[i].Size.X > 0) Put(button, _rowRects[i]);
            else button.Visible = false;
        }
        for (var i = rows.Count; i < _rowButtons.Count; i++) _rowButtons[i].Visible = false;
        for (var i = 0; i < _jobs.Count; i++)
        {
            var button = JobButton(i);
            if (i < _jobRects.Count) Put(button, _jobRects[i]);
            else button.Visible = false;
        }
        for (var i = _jobs.Count; i < _jobButtons.Count; i++) _jobButtons[i].Visible = false;
        QueueRedraw();
    }

    /// <summary>Adds a heading at <paramref name="y"/> and returns the height it takes at this width.</summary>
    private float Heading(string text, float y, float width)
    {
        var height = Mathf.Max(U(22), KitPainter.Measure(text, HeadPx, true, width - 2 * U(10)).Y + U(4));
        _headings.Add((text, y, height));
        return height;
    }

    private string HeadingOf(SkillTreeSection section) =>
        section.Own ? UiText.SkillSection(_source.NameOf(section.JobId)) : UiText.SkillSectionFrom(_source.NameOf(section.JobId));

    private float TextWidth(float nodeWidth) => nodeWidth - 2 * Pad - NodeIcon - U(8);

    /// <summary>The height the tags take, flowing in lines of <paramref name="room"/>; with a painter and a place, they are drawn too.</summary>
    private float Tags(SkillNodeView view, float room, KitPainter? p, Vector2 at)
    {
        if (view.Tags.Count == 0) return 0;
        var gap = U(4);
        var x = 0f;
        var y = 0f;
        var line = 0f;
        foreach (var tag in view.Tags)
        {
            var size = KitPainter.TagSize(tag.Text, _metrics);
            if (x > 0 && x + size.X > room + 0.5f)
            {
                x = 0;
                y += line + U(3);
            }
            p?.Tag(tag.Text, tag.Kind, at + new Vector2(x, y), _metrics);
            x += size.X + gap;
            line = size.Y;
        }
        return y + line;
    }

    private float LevelLine => Mathf.Max(KitPainter.LineHeight(SmallPx, true), U(UiSizes.Pip.Normal));

    private float NodeHeight(int row, float nodeWidth)
    {
        var words = TextWidth(nodeWidth);
        var name = KitPainter.Measure(_source.NameOf(_source.Rows[row].SkillId), NamePx, true, words).Y;
        var tags = Tags(View(row), words, null, default);
        return Mathf.Max(NodeIcon, name + U(3) + LevelLine + (tags > 0 ? U(3) + tags : 0)) + 2 * U(6);
    }

    private float RowHeight(int row, float rowWidth)
    {
        var words = rowWidth - 2 * U(10) - NodeIcon - U(8);
        var name = KitPainter.Measure(_source.NameOf(_source.Rows[row].SkillId), NamePx, true, words).Y;
        var level = KitPainter.Measure(UiText.SkillLevel(_source.Rows[row].Level, _source.Rows[row].Max), SmallPx, true).X + U(6);
        var tags = Tags(View(row), words - level, null, default);
        return Mathf.Max((float)_metrics.Target(UiSizes.Row), Mathf.Max(NodeIcon, name + U(2) + Mathf.Max(LevelLine, tags)) + 2 * U(4));
    }

    private float JobHeight(JobChoice job, float rowWidth)
    {
        var words = rowWidth - 2 * U(10) - NodeIcon - U(8);
        var name = KitPainter.Measure(job.Name, NamePx, true, words).Y;
        var tag = KitPainter.TagSize(UiText.JobOpen, _metrics).Y;
        var description = string.IsNullOrEmpty(job.Description) ? 0 : KitPainter.Measure(job.Description, SmallPx, false, words).Y + U(2);
        return Mathf.Max((float)_metrics.Target(UiSizes.Row), Mathf.Max(NodeIcon, name + U(2) + tag + description) + 2 * U(4));
    }

    private Button RowButton(int index)
    {
        while (_rowButtons.Count <= index)
        {
            var at = _rowButtons.Count;
            var button = Target();
            button.Pressed += () => RowPressed?.Invoke(at);
            button.GuiInput += input => RowInput?.Invoke(at, button, input);   // T-816: a long press lifts the skill
            _rowButtons.Add(button);
        }
        return _rowButtons[index];
    }

    private Button JobButton(int index)
    {
        while (_jobButtons.Count <= index)
        {
            var at = _jobButtons.Count;
            var button = Target();
            button.Pressed += () => JobPressed?.Invoke(at);
            _jobButtons.Add(button);
        }
        return _jobButtons[index];
    }

    /// <summary>The rectangle of a row's node, in the tree's own coordinates.</summary>
    public Rect2 RowRect(int row) => row >= 0 && row < _rowRects.Count ? _rowRects[row] : default;

    /// <summary>The rectangle of a job row.</summary>
    public Rect2 JobRect(int index) => index >= 0 && index < _jobRects.Count ? _jobRects[index] : default;

    // ---- painting ----

    private void PaintTree(KitPainter p, Rect2 window)
    {
        var rows = _source.Rows;
        foreach (var (text, y, height) in _headings)
            if (y + height >= window.Position.Y && y <= window.End.Y)
                p.Text(text, new Rect2(U(10), y, Mathf.Max(1, Size.X - U(20)), height), HeadPx, true, UiTokens.Mute, maxLines: 0, what: "a tree heading");
        if (!_list)
        {
            var width = Mathf.Max(1.5f, U(2));
            var head = U(6);
            foreach (var link in _tree.Links)
            {
                var a = new Vector2((float)link.X1, (float)link.Y1);
                var b = new Vector2((float)link.X2, (float)link.Y2);
                if (Mathf.Max(a.Y, b.Y) < window.Position.Y || Mathf.Min(a.Y, b.Y) > window.End.Y) continue;
                var mid = (float)link.MidY;
                var dash = link.Locked ? U(5) : 0;
                if (link.ViaX is { } gutter)
                {
                    var first = (float)link.ViaY;
                    var via = (float)gutter;
                    p.Line(a, new Vector2(a.X, first), UiTokens.Plum, width, dash);
                    p.Line(new Vector2(a.X, first), new Vector2(via, first), UiTokens.Plum, width, dash);
                    p.Line(new Vector2(via, first), new Vector2(via, mid), UiTokens.Plum, width, dash);
                    p.Line(new Vector2(via, mid), new Vector2(b.X, mid), UiTokens.Plum, width, dash);
                }
                else
                {
                    p.Line(a, new Vector2(a.X, mid), UiTokens.Plum, width, dash);
                    if (Mathf.Abs(a.X - b.X) > 0.5f) p.Line(new Vector2(a.X, mid), new Vector2(b.X, mid), UiTokens.Plum, width, dash);
                }
                p.Line(new Vector2(b.X, mid), new Vector2(b.X, b.Y - head), UiTokens.Plum, width, dash);
                p.Triangle(b, new Vector2(b.X - head, b.Y - head * 1.4f), new Vector2(b.X + head, b.Y - head * 1.4f), UiTokens.Plum);
            }
        }
        for (var i = 0; i < rows.Count && i < _rowRects.Count; i++)
        {
            var rect = _rowRects[i];
            if (rect.Size.X <= 0 || !rect.Intersects(window)) continue;
            if (_list) PaintRow(p, i, rect);
            else PaintNode(p, i, rect);
        }
        for (var i = 0; i < _jobs.Count && i < _jobRects.Count; i++)
            if (_jobRects[i].Intersects(window)) PaintJob(p, _jobs[i], _jobRects[i]);
    }

    private void Frame(KitPainter p, Rect2 rect, bool locked, bool selected)
    {
        p.Piece(locked ? UiKeys.RowLocked : UiKeys.RowNormal, rect);
        if (selected) p.Piece(UiKeys.CellRing, rect, over: true);
    }

    private void PaintNode(KitPainter p, int index, Rect2 rect)
    {
        var row = _source.Rows[index];
        var view = View(index);
        var name = _source.NameOf(row.SkillId);
        Frame(p, rect, view.Locked, row.SkillId == _selected);
        var icon = NodeIcon;
        var iconRect = new Rect2(rect.Position.X + Pad, rect.Position.Y + (rect.Size.Y - icon) / 2, icon, icon);
        UiIcon.Paint(p, iconRect, _source.Skill(row.SkillId)?.Icon, name, view.Locked, true);
        if (view.Locked)
        {
            var side = U(18);
            p.Piece(UiKeys.Glyphs.Lock, new Rect2(iconRect.End.X - side, iconRect.End.Y - side, side, side), UiTokens.Ink, over: true);
        }
        var x = iconRect.End.X + U(8);
        var words = rect.End.X - Pad - x;
        var nameSize = KitPainter.Measure(name, NamePx, true, words);
        var tags = Tags(view, words, null, default);
        var block = nameSize.Y + U(3) + LevelLine + (tags > 0 ? U(3) + tags : 0);
        var y = rect.Position.Y + Mathf.Max(U(4), (rect.Size.Y - block) / 2);
        p.Text(name, new Rect2(x, y, words, nameSize.Y), NamePx, true, UiTokens.Ink, maxLines: 0, middle: false, what: "a skill's name");
        y += nameSize.Y + U(3);
        var level = UiText.SkillLevel(row.Level, row.Max);
        var levelWidth = p.Text(level, new Rect2(x, y, words, LevelLine), SmallPx, true, UiTokens.Ink, what: "a skill's level").X;
        p.Pips(row.Max, row.Level, new Vector2(x + levelWidth + U(5), y), LevelLine, words - levelWidth - U(5), _metrics);
        y += LevelLine + U(3);
        Tags(view, words, p, new Vector2(x, y));
    }

    private void PaintRow(KitPainter p, int index, Rect2 rect)
    {
        var row = _source.Rows[index];
        var view = View(index);
        var name = _source.NameOf(row.SkillId);
        Frame(p, rect, view.Locked, row.SkillId == _selected);
        var icon = NodeIcon;
        var iconRect = new Rect2(rect.Position.X + U(10), rect.Position.Y + (rect.Size.Y - icon) / 2, icon, icon);
        UiIcon.Paint(p, iconRect, _source.Skill(row.SkillId)?.Icon, name, view.Locked, true);
        if (view.Locked)
        {
            var side = U(16);
            p.Piece(UiKeys.Glyphs.Lock, new Rect2(iconRect.End.X - side, iconRect.End.Y - side, side, side), UiTokens.Ink, over: true);
        }
        var x = iconRect.End.X + U(8);
        var words = rect.End.X - U(10) - x;
        var nameSize = KitPainter.Measure(name, NamePx, true, words);
        var level = UiText.SkillLevel(row.Level, row.Max);
        var levelWidth = KitPainter.Measure(level, SmallPx, true).X + U(6);
        var tags = Tags(view, words - levelWidth, null, default);
        var second = Mathf.Max(LevelLine, tags);
        var y = rect.Position.Y + Mathf.Max(U(4), (rect.Size.Y - nameSize.Y - U(2) - second) / 2);
        p.Text(name, new Rect2(x, y, words, nameSize.Y), NamePx, true, UiTokens.Ink, maxLines: 0, middle: false, what: "a skill's name");
        y += nameSize.Y + U(2);
        p.Text(level, new Rect2(x, y, levelWidth, LevelLine), SmallPx, true, UiTokens.Ink, what: "a skill's level");
        Tags(view, words - levelWidth, p, new Vector2(x + levelWidth, y));
    }

    private void PaintJob(KitPainter p, JobChoice job, Rect2 rect)
    {
        var open = job.State == JobChoiceState.Open;
        Frame(p, rect, !open, job.JobId == _selectedJob);
        var icon = NodeIcon;
        var iconRect = new Rect2(rect.Position.X + U(10), rect.Position.Y + (rect.Size.Y - icon) / 2, icon, icon);
        UiIcon.Paint(p, iconRect, job.Icon, job.Name, !open, true);
        if (!open)
        {
            var side = U(16);
            p.Piece(UiKeys.Glyphs.Lock, new Rect2(iconRect.End.X - side, iconRect.End.Y - side, side, side), UiTokens.Ink, over: true);
        }
        var x = iconRect.End.X + U(8);
        var words = rect.End.X - U(10) - x;
        var nameSize = KitPainter.Measure(job.Name, NamePx, true, words);
        var tag = KitPainter.TagSize(UiText.JobOpen, _metrics).Y;
        var description = string.IsNullOrEmpty(job.Description) ? Vector2.Zero : KitPainter.Measure(job.Description, SmallPx, false, words);
        var block = nameSize.Y + U(2) + tag + (description.Y > 0 ? U(2) + description.Y : 0);
        var y = rect.Position.Y + Mathf.Max(U(4), (rect.Size.Y - block) / 2);
        p.Text(job.Name, new Rect2(x, y, words, nameSize.Y), NamePx, true, UiTokens.Ink, maxLines: 0, middle: false, what: "a job's name");
        y += nameSize.Y + U(2);
        p.Tag(open ? UiText.JobOpen : UiText.JobClosed, open ? TagKind.Sun : TagKind.Outlined, new Vector2(x, y), _metrics);
        y += tag + U(2);
        if (description.Y > 0) p.Text(job.Description, new Rect2(x, y, words, description.Y), SmallPx, false, UiTokens.Mute, maxLines: 0, middle: false, what: "a job's description");
    }
}

/// <summary>
/// The bar drawn in the skill panel (T-1046): the slots with their skills' icons and numbers, and, on an ordinary screen, the "Off the bar" target. One painted
/// control with touch targets that draw nothing. A dragged skill dropped on a slot is placed there and on the target comes off the bar (the HUD runs the drag
/// and asks <see cref="SlotUnder"/> and <see cref="OverOff"/>); a tap on a slot while "Put on bar" waits places the selected skill. On a short screen it is a
/// row of slots at the touch minimum under one line of help, in the detail.
/// T-1082: it shows the page of the bar the arc shows, numbered as the bar (7 to 12 on page 2), and with more than one page a page button after the slots,
/// drawn as the arc's: the page's number over a pip per page. A tap shows the next page here and on the arc.
/// </summary>
public partial class SkillBarStrip : KitCanvas, IKitControl
{
    private readonly ISkillSource _source;
    private readonly List<Button> _slots = new();
    private readonly List<Rect2> _slotRects = new();
    private readonly Button _off;
    private readonly Button _page;
    private Rect2 _offRect;
    private Rect2 _pageRect;
    private Rect2 _labelRect;
    private KitMetrics _metrics = UiSkin.Current.Metrics;
    private bool _compact;
    private bool _armed;
    private int _over = -1;
    private bool _overOff;
    private bool _offOn;
    private bool _dragging;
    private float _laidWidth = -1;

    /// <summary>A bar over <paramref name="source"/>.</summary>
    public SkillBarStrip(ISkillSource source)
    {
        _source = source;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Paint = PaintBar;
        for (var i = 0; i < source.BarSlots; i++)
        {
            var at = i;
            var button = Target();
            button.Pressed += () => SlotPressed?.Invoke(at);
            _slots.Add(button);
            _slotRects.Add(default);
        }
        _off = Target();
        _off.Pressed += () => OffPressed?.Invoke();
        _page = Target();
        _page.Pressed += () => PagePressed?.Invoke();
        Resized += () =>
        {
            if (Mathf.Abs(Size.X - _laidWidth) < 0.5f) return;
            Relayout();
        };
    }

    /// <summary>The player tapped a slot.</summary>
    public event Action<int>? SlotPressed;

    /// <summary>The player tapped "Off the bar".</summary>
    public event Action? OffPressed;

    /// <summary>T-1082: the player tapped the page button.</summary>
    public event Action? PagePressed;

    /// <summary>T-1082: the page button (hidden with one page).</summary>
    public Button PageButton => _page;

    private bool Paged => _source.BarPage.Pages > 1;

    /// <summary>The slot buttons.</summary>
    public IReadOnlyList<Button> Slots => _slots;

    /// <summary>The "Off the bar" target (hidden on a short screen).</summary>
    public Button OffButton => _off;

    /// <summary>True on a short screen: a row of slots at the touch minimum, in the detail, with no "Off the bar" target.</summary>
    public bool Compact
    {
        get => _compact;
        set
        {
            if (_compact == value) return;
            _compact = value;
            Relayout();
        }
    }

    /// <summary>
    /// What the bar shows besides its skills: <paramref name="armed"/> lights every slot (a tap places the selected skill), <paramref name="offOn"/> says a tap on
    /// "Off the bar" would do something (the selected skill is on the bar), and during a drag <paramref name="over"/> is the slot under the finger,
    /// <paramref name="overOff"/> the target.
    /// </summary>
    public void SetState(bool armed, bool offOn, bool dragging, int over, bool overOff)
    {
        if (_armed == armed && _offOn == offOn && _dragging == dragging && _over == over && _overOff == overOff) return;
        _armed = armed;
        _offOn = offOn;
        _dragging = dragging;
        _over = over;
        _overOff = overOff;
        QueueRedraw();
    }

    /// <summary>The slot whose rectangle holds a canvas point, or -1.</summary>
    public int SlotUnder(Vector2 global)
    {
        if (!IsVisibleInTree()) return -1;
        var local = global - GlobalPosition;
        for (var i = 0; i < _slotRects.Count; i++)
            if (_slotRects[i].HasPoint(local)) return i;
        return -1;
    }

    /// <summary>True when a canvas point is over the "Off the bar" target.</summary>
    public bool OverOff(Vector2 global) => IsVisibleInTree() && !_compact && _offRect.HasPoint(global - GlobalPosition);

    /// <summary>A slot's rectangle on the canvas.</summary>
    public Rect2 SlotRect(int index) => new(_slotRects[index].Position + GlobalPosition, _slotRects[index].Size);

    /// <summary>The "Off the bar" target's rectangle on the canvas.</summary>
    public Rect2 OffRect => new(_offRect.Position + GlobalPosition, _offRect.Size);

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        if (metrics.Same(_metrics)) return;
        _metrics = metrics;
        Relayout();
    }

    private float U(double dp) => (float)_metrics.Px(dp);
    private int SmallPx => _metrics.Font(UiTokens.CaptionDp);
    private int HeadPx => _metrics.Font(UiTokens.SmallDp);

    private void Relayout()
    {
        var width = Size.X;
        _laidWidth = width;
        var count = _slots.Count;
        float height;
        if (width <= 1 || count == 0)
        {
            height = 0;
        }
        else if (_compact)
        {
            var hint = KitPainter.Measure(UiText.BarCompactHint, SmallPx, true, width);
            _labelRect = new Rect2(0, 0, width, hint.Y);
            var slot = (float)_metrics.Target(44);
            var gap = U(6);
            var cells = count + (Paged ? 1 : 0);   // T-1082: the page button is one more cell after the slots
            var perRow = Mathf.Clamp((int)((width + gap) / (slot + gap)), 1, cells);
            var y = hint.Y + U(4);
            for (var i = 0; i < cells; i++)
            {
                var cell = new Rect2(i % perRow * (slot + gap), y + i / perRow * (slot + gap), slot, slot);
                if (i < count) _slotRects[i] = cell;
                else _pageRect = cell;
            }
            if (!Paged) _pageRect = default;
            height = y + ((cells + perRow - 1) / perRow) * (slot + gap) - gap;
            _offRect = default;
        }
        else
        {
            var pad = U(12);
            var slot = Mathf.Max((float)_metrics.Target(44), U(52));
            var gap = U(14);
            var number = KitPainter.LineHeight(SmallPx, true);
            var offWords = KitPainter.Measure(UiText.OffBarTarget, HeadPx, true).X;
            var offSize = new Vector2(offWords + U(20) + U(6) + 2 * U(14), (float)_metrics.Target(48));
            var labelWidth = Mathf.Max(KitPainter.Measure(UiText.YourBar, HeadPx, true).X, KitPainter.Measure(UiText.YourBarHint, SmallPx, true).X);
            var cells = count + (Paged ? 1 : 0);   // T-1082: the page button is one more cell after the slots
            var slotsWidth = cells * slot + (cells - 1) * gap;
            var inner = width - 2 * pad;
            _pageRect = default;
            if (labelWidth + U(12) + slotsWidth + U(12) + offSize.X <= inner)
            {
                // One row, as drawn: the words, the slots with their numbers under them, the target at the right.
                var rowHeight = slot + U(2) + number;
                _labelRect = new Rect2(pad, pad, labelWidth, rowHeight);
                for (var i = 0; i < count; i++) _slotRects[i] = new Rect2(pad + labelWidth + U(12) + i * (slot + gap), pad, slot, slot);
                if (Paged) _pageRect = new Rect2(pad + labelWidth + U(12) + count * (slot + gap), pad, slot, slot);
                _offRect = new Rect2(width - pad - offSize.X, pad + (rowHeight - offSize.Y) / 2, offSize.X, offSize.Y);
                height = rowHeight + 2 * pad;
            }
            else
            {
                // Narrow (a large UI scale): the words and the target on one line, the slots under them, as close as they must be to fit.
                pad = U(8);
                inner = width - 2 * pad;
                var wordsWidth = Mathf.Max(1, inner - offSize.X - U(8));
                var words = Mathf.Max(KitPainter.Measure(UiText.YourBar, HeadPx, true, wordsWidth).Y + KitPainter.Measure(UiText.YourBarHint, SmallPx, true, wordsWidth).Y, offSize.Y);
                _labelRect = new Rect2(pad, pad, wordsWidth, words);
                _offRect = new Rect2(width - pad - offSize.X, pad + (words - offSize.Y) / 2, offSize.X, offSize.Y);
                gap = Mathf.Clamp((inner - cells * slot) / Mathf.Max(1, cells - 1), U(4), gap);
                var perRow = Mathf.Clamp((int)((inner + gap) / (slot + gap)), 1, cells);
                var y = pad + words + U(6);
                var step = slot + U(2) + number + U(4);
                for (var i = 0; i < cells; i++)
                {
                    var cell = new Rect2(pad + i % perRow * (slot + gap), y + i / perRow * step, slot, slot);
                    if (i < count) _slotRects[i] = cell;
                    else _pageRect = cell;
                }
                height = y + ((cells + perRow - 1) / perRow) * step - U(4) + pad;
            }
        }
        var wanted = new Vector2(0, height);
        if (CustomMinimumSize != wanted) CustomMinimumSize = wanted;
        for (var i = 0; i < count; i++)
        {
            if (height > 0) Put(_slots[i], _slotRects[i]);
            else _slots[i].Visible = false;
        }
        if (_offRect.Size.X > 0) Put(_off, _offRect);
        else _off.Visible = false;
        if (_pageRect.Size.X > 0 && height > 0) Put(_page, _pageRect);
        else _page.Visible = false;
        _page.TooltipText = UiText.SkillPageName(_source.BarPage.Page, _source.BarPage.Pages);
        QueueRedraw();
    }

    /// <summary>T-1082: the page shown or the page count changed: the button's name and the slots are drawn again (a page count change lays the bar out again).</summary>
    public void PageChanged()
    {
        if (Paged != (_pageRect.Size.X > 0)) Relayout();
        _page.TooltipText = UiText.SkillPageName(_source.BarPage.Page, _source.BarPage.Pages);
        QueueRedraw();
    }

    private void PaintBar(KitPainter p, Rect2 window)
    {
        if (CustomMinimumSize.Y <= 0) return;
        if (_compact)
        {
            p.Text(UiText.BarCompactHint, _labelRect, SmallPx, true, UiTokens.Mute, maxLines: 0, middle: false, what: "the bar's help");
        }
        else
        {
            var head = KitPainter.Measure(UiText.YourBar, HeadPx, true, _labelRect.Size.X);
            var hint = KitPainter.Measure(UiText.YourBarHint, SmallPx, true, _labelRect.Size.X);
            var y = _labelRect.Position.Y + Mathf.Max(0, (_labelRect.Size.Y - head.Y - hint.Y) / 2);
            p.Text(UiText.YourBar, new Rect2(_labelRect.Position.X, y, _labelRect.Size.X, head.Y), HeadPx, true, UiTokens.Ink, maxLines: 0, middle: false, what: "the bar's heading");
            p.Text(UiText.YourBarHint, new Rect2(_labelRect.Position.X, y + head.Y, _labelRect.Size.X, hint.Y), SmallPx, true, UiTokens.Mute, maxLines: 0, middle: false, what: "the bar's help");
            // The target: dashed while a tap or a drop would do nothing, solid while it would; the glyph and the words say what it is.
            var live = _offOn || _dragging;
            p.Piece(live ? UiKeys.ButtonSecondary : UiKeys.ButtonOff, _offRect);
            if (_overOff) p.Piece(UiKeys.CellRing, _offRect, over: true);
            var glyph = U(20);
            var words = KitPainter.Measure(UiText.OffBarTarget, HeadPx, true).X;
            var x = _offRect.Position.X + (_offRect.Size.X - glyph - U(6) - words) / 2;
            p.Piece(UiKeys.Glyphs.Trash, new Rect2(x, _offRect.Position.Y + (_offRect.Size.Y - glyph) / 2, glyph, glyph), live ? UiTokens.Ink : UiTokens.OffText);
            p.Text(UiText.OffBarTarget, new Rect2(x + glyph + U(6), _offRect.Position.Y, words + 1, _offRect.Size.Y), HeadPx, true, live ? UiTokens.Ink : UiTokens.OffText, what: "Off the bar");
        }
        if (_pageRect.Size.X > 0)
        {
            // T-1082: the page button, as the arc's: the page's number over a pip per page, the page shown filled.
            var (page, pages) = _source.BarPage;
            p.Piece(UiKeys.ButtonSecondary, _pageRect);
            var pip = Mathf.Min(U(6), (_pageRect.Size.X - U(12)) / Mathf.Max(1, pages) - U(2));
            var pipGap = U(3);
            var row = pages * pip + (pages - 1) * pipGap;
            p.Text(UiText.SkillPageNumber(page), new Rect2(_pageRect.Position.X, _pageRect.Position.Y + U(2), _pageRect.Size.X, _pageRect.Size.Y - pip - U(8)), HeadPx, true, UiTokens.Ink,
                HorizontalAlignment.Center, what: "the bar's page");
            for (var i = 0; i < pages; i++)
                p.Piece(i == page ? UiKeys.PipOn : UiKeys.PipOff,
                    new Rect2(_pageRect.Position.X + (_pageRect.Size.X - row) / 2 + i * (pip + pipGap), _pageRect.End.Y - U(6) - pip, pip, pip));
            if (!_compact)
                p.Text(UiText.SkillPageWord, new Rect2(_pageRect.Position.X - U(4), _pageRect.End.Y + U(2), _pageRect.Size.X + U(8), KitPainter.LineHeight(SmallPx, true)), SmallPx, true,
                    UiTokens.Ink, HorizontalAlignment.Center, what: "the page button's word");
        }
        for (var i = 0; i < _slots.Count; i++)
        {
            var rect = _slotRects[i];
            var bar = _source.BarIndex(i);   // T-1082: slot i of the page shown
            var skill = bar >= 0 ? _source.SkillAt(bar) : null;
            if (skill is null) p.Piece(UiKeys.CellEmpty, rect);
            else
            {
                p.Piece(UiKeys.SlotRing, rect);
                var icon = rect.Size.X * (float)(UiSizes.SkillSlotIcon.Normal / UiSizes.SkillSlot.Normal);
                UiIcon.Paint(p, new Rect2(rect.Position + (rect.Size - new Vector2(icon, icon)) / 2, new Vector2(icon, icon)), _source.Skill(skill)?.Icon, _source.NameOf(skill), false, false);
            }
            // Lit: a dashed ring around a slot a tap or a drop would fill; the slot under the finger has a solid ring too.
            if (_armed || _dragging) p.Piece(UiKeys.CellEmpty, rect.Grow(U(4)), UiTokens.Sun, over: true);
            if (_over == i) p.Piece(UiKeys.CellRing, rect, over: true);
            var number = UiText.BarSlotNumber(bar >= 0 ? bar : i);
            if (_compact)
            {
                var side = KitPainter.LineHeight(SmallPx, true);
                var box = new Rect2(rect.Position.X, rect.Position.Y, Mathf.Max(side, KitPainter.Measure(number, SmallPx, true).X + U(6)), side);
                p.Piece(UiKeys.TagPill, box, UiTokens.Ink, over: true);
                p.Text(number, box, SmallPx, true, UiTokens.Cream, HorizontalAlignment.Center, what: "a slot's number");
            }
            else
            {
                p.Text(number, new Rect2(rect.Position.X, rect.End.Y + U(2), rect.Size.X, KitPainter.LineHeight(SmallPx, true)), SmallPx, true, UiTokens.Ink, HorizontalAlignment.Center, what: "a slot's number");
            }
        }
    }
}

/// <summary>
/// The detail's "Now / Next" table (T-1046): one painted control. A heading row ("Now · Lv 3", "Next · Lv 4"), then a row for each cost the bundle states,
/// with the difference at the next level as an arrow and a signed number (a cost that rises is marked as worse by its colour too, never by colour alone).
/// </summary>
public partial class SkillCostView : KitCanvas, IKitControl
{
    private readonly List<SkillCostRow> _rows = new();
    private KitMetrics _metrics = UiSkin.Current.Metrics;
    private string? _now;
    private string? _next;
    private float _laidWidth = -1;
    private float _labelWidth, _columnWidth, _rowHeight;

    /// <summary>An empty table.</summary>
    public SkillCostView()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Paint = PaintTable;
        Resized += () =>
        {
            if (Mathf.Abs(Size.X - _laidWidth) < 0.5f) return;
            Relayout();
        };
    }

    /// <summary>The rows shown (for the scripted runs).</summary>
    public IReadOnlyList<SkillCostRow> Rows => _rows;

    /// <summary>Shows a table: the column headings (null: no such column) and the rows.</summary>
    public void Set(string? now, string? next, IReadOnlyList<SkillCostRow> rows)
    {
        _now = now;
        _next = next;
        _rows.Clear();
        for (var i = 0; i < rows.Count; i++) _rows.Add(rows[i]);
        Visible = _rows.Count > 0;
        Relayout();
    }

    /// <inheritdoc />
    public void ApplyScale(KitMetrics metrics)
    {
        if (metrics.Same(_metrics)) return;
        _metrics = metrics;
        Relayout();
    }

    private float U(double dp) => (float)_metrics.Px(dp);
    private int Px => _metrics.Font(UiTokens.SmallDp);
    private int HeadPx => _metrics.Font(UiTokens.CaptionDp);
    private int Columns => (_now is null ? 0 : 1) + (_next is null ? 0 : 1);

    private void Relayout()
    {
        var width = Size.X;
        _laidWidth = width;
        var height = 0f;
        if (_rows.Count > 0 && width > 1 && Columns > 0)
        {
            // The label column takes what its longest label needs, up to two fifths; the value columns share the rest.
            _labelWidth = 0;
            foreach (var row in _rows) _labelWidth = Mathf.Max(_labelWidth, KitPainter.Measure(row.Label, Px, true).X);
            _labelWidth = Mathf.Min(_labelWidth + U(10), width * 0.4f);
            _columnWidth = (width - _labelWidth) / Columns;
            _rowHeight = 0;
            foreach (var row in _rows) _rowHeight = Mathf.Max(_rowHeight, KitPainter.Measure(row.Label, Px, true, _labelWidth - U(6)).Y);
            _rowHeight = Mathf.Max(_rowHeight, KitPainter.LineHeight(Px, true)) + U(6);
            var head = Mathf.Max(KitPainter.Measure(_now ?? string.Empty, HeadPx, true, _columnWidth - U(4)).Y, KitPainter.Measure(_next ?? string.Empty, HeadPx, true, _columnWidth - U(4)).Y) + U(4);
            height = head + _rows.Count * _rowHeight;
        }
        var wanted = new Vector2(0, height);
        if (CustomMinimumSize != wanted) CustomMinimumSize = wanted;
        QueueRedraw();
    }

    private void PaintTable(KitPainter p, Rect2 window)
    {
        if (CustomMinimumSize.Y <= 0) return;
        var head = CustomMinimumSize.Y - _rows.Count * _rowHeight;
        var x = _labelWidth;
        if (_now is not null)
        {
            p.Text(_now, new Rect2(x, 0, _columnWidth - U(4), head), HeadPx, true, UiTokens.Mute, maxLines: 0, what: "the table's heading");
            x += _columnWidth;
        }
        if (_next is not null) p.Text(_next, new Rect2(x, 0, _columnWidth - U(4), head), HeadPx, true, UiTokens.Mute, maxLines: 0, what: "the table's heading");
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            var y = head + i * _rowHeight;
            p.Line(new Vector2(0, y), new Vector2(Size.X, y), UiTokens.Line, Mathf.Max(1, U(1)));
            p.Text(row.Label, new Rect2(0, y, _labelWidth - U(6), _rowHeight), Px, true, UiTokens.Mute, maxLines: 0, what: "the table's label");
            x = _labelWidth;
            if (_now is not null)
            {
                p.Text(row.Now ?? string.Empty, new Rect2(x, y, _columnWidth - U(4), _rowHeight), Px, true, UiTokens.Ink, what: "the table's value");
                x += _columnWidth;
            }
            if (_next is null) continue;
            var valueWidth = p.Text(row.Next ?? string.Empty, new Rect2(x, y, _columnWidth - U(4), _rowHeight), Px, true, UiTokens.Ink, what: "the table's value").X;
            if (row.Difference.Length == 0) continue;
            var colour = row.Kind == CompareKind.Worse ? UiTokens.Danger : UiTokens.Ok;
            var arrow = U(12);
            var at = x + valueWidth + U(6);
            p.Piece(row.Up ? UiKeys.Glyphs.Up : UiKeys.Glyphs.Down, new Rect2(at, y + (_rowHeight - arrow) / 2, arrow, arrow), colour);
            p.Text(row.Difference, new Rect2(at + arrow + U(2), y, Mathf.Max(1, x + _columnWidth - U(4) - at - arrow - U(2)), _rowHeight), Px, true, colour, what: "the table's difference");
        }
    }
}
