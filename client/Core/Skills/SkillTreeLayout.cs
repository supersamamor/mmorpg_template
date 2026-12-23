using System;
using System.Collections.Generic;

namespace Game.Client.Core.Skills;

/// <summary>The sizes the skill tree is laid out with (T-1046), in any one unit (the panel passes canvas units).</summary>
public readonly struct SkillTreeMetrics
{
    /// <summary>Sizes of a tree.</summary>
    public SkillTreeMetrics(double width, double nodeWidth, double nodeHeight, double gapX, double gapY, double heading, double pad)
    {
        Width = width;
        NodeWidth = Math.Max(1, nodeWidth);
        NodeHeight = Math.Max(1, nodeHeight);
        GapX = gapX;
        GapY = gapY;
        Heading = heading;
        Pad = pad;
    }

    /// <summary>The room across.</summary>
    public double Width { get; }

    /// <summary>A node's width.</summary>
    public double NodeWidth { get; }

    /// <summary>A node's height.</summary>
    public double NodeHeight { get; }

    /// <summary>The gap between columns.</summary>
    public double GapX { get; }

    /// <summary>The gap between rows: the connector's arrow lies in it.</summary>
    public double GapY { get; }

    /// <summary>The height a section heading takes.</summary>
    public double Heading { get; }

    /// <summary>The room kept at the edges.</summary>
    public double Pad { get; }

    /// <summary>How many columns fit: at least one.</summary>
    public int Columns => Math.Max(1, (int)Math.Floor((Width - 2 * Pad + GapX + 0.01) / (NodeWidth + GapX)));
}

/// <summary>Where one skill's node is in the tree.</summary>
/// <param name="Row">The skill's index in <see cref="SkillBook.Rows"/>.</param>
/// <param name="Section">The index of its section.</param>
/// <param name="Column">Its column in the section.</param>
/// <param name="Level">Its row in the section: 0 for a skill that needs none of the section's skills, one more than the deepest skill it needs otherwise.</param>
/// <param name="X">Left edge.</param>
/// <param name="Y">Top edge.</param>
public readonly record struct SkillTreeNode(int Row, int Section, int Column, int Level, double X, double Y);

/// <summary>A section of the tree: the own job's skills, or a parent job's.</summary>
/// <param name="JobId">The job.</param>
/// <param name="Own">True for the player's own job; a parent job's heading reads "FROM job".</param>
/// <param name="Y">The top of its heading.</param>
public readonly record struct SkillTreeSection(string JobId, bool Own, double Y);

/// <summary>A connector from a skill to one that needs it: down from the first, across in the gap between the rows, down onto the second, where the arrow head is.</summary>
/// <param name="From">The needed skill's index in <see cref="SkillBook.Rows"/>.</param>
/// <param name="To">The skill that needs it.</param>
/// <param name="Locked">True while the requirement is not met: drawn dashed, never by colour alone.</param>
/// <param name="X1">Start: the bottom middle of the needed skill.</param>
/// <param name="Y1">Start.</param>
/// <param name="MidY">The height of the stretch across.</param>
/// <param name="X2">End: the top middle of the skill that needs it.</param>
/// <param name="Y2">End.</param>
/// <param name="ViaX">
/// For a connector that passes rows between its two skills: the gutter beside the columns it runs down, so it crosses no node. It goes across to the gutter in
/// the gap under the needed skill (<paramref name="ViaY"/>), down the gutter, then across at <paramref name="MidY"/>. Null for a skill in the next row.
/// </param>
/// <param name="ViaY">The height of the first stretch across, with <paramref name="ViaX"/>.</param>
public readonly record struct SkillTreeLink(int From, int To, bool Locked, double X1, double Y1, double MidY, double X2, double Y2, double? ViaX = null, double ViaY = 0);

/// <summary>
/// The skill tree's layout (T-1046, ARCHITECTURE §7.4 "Skills"): pure, from the book's rows and the requirements the bundle states. The own job's skills come
/// first, then each parent job's under its own heading, nearest parent first. In a section a skill that needs none of the section's skills starts a column at the
/// top; a skill sits one row under the deepest skill it needs, in that skill's column when the place is free, else in the next free place to the right (and, past
/// the last column, in the first free place below). Connectors run from each needed skill to the skill that needs it. Nothing overlaps: every node has a cell
/// of its own. The same rows always give the same layout.
/// </summary>
public sealed class SkillTreeLayout
{
    private readonly List<SkillTreeNode> _nodes = new();
    private readonly List<int> _order = new();
    private readonly List<SkillTreeSection> _sections = new();
    private readonly List<SkillTreeLink> _links = new();

    /// <summary>The nodes, by the skill's index in <see cref="SkillBook.Rows"/>.</summary>
    public IReadOnlyList<SkillTreeNode> Nodes => _nodes;

    /// <summary>The rows' indexes in reading order (section, then row, then column): what the short screen's list shows.</summary>
    public IReadOnlyList<int> Order => _order;

    /// <summary>The sections, top to bottom.</summary>
    public IReadOnlyList<SkillTreeSection> Sections => _sections;

    /// <summary>The connectors.</summary>
    public IReadOnlyList<SkillTreeLink> Links => _links;

    /// <summary>The height of everything.</summary>
    public double Height { get; private set; }

    /// <summary>How many columns were used at most.</summary>
    public int Columns { get; private set; }

    /// <summary>Lays the tree out again. <paramref name="currentJob"/> is the player's own job: its section comes first.</summary>
    public void Compute(IReadOnlyList<SkillRow> rows, string currentJob, SkillTreeMetrics m)
    {
        _nodes.Clear();
        _order.Clear();
        _sections.Clear();
        _links.Clear();
        Columns = 0;
        for (var i = 0; i < rows.Count; i++) _nodes.Add(default);
        var columns = m.Columns;

        // The sections: the rows come parents first (the book's order); the tree shows the own job first, then the parents, nearest first.
        var jobs = new List<string>();
        for (var i = 0; i < rows.Count; i++)
            if (!jobs.Contains(rows[i].JobId)) jobs.Add(rows[i].JobId);
        jobs.Reverse();
        var own = jobs.IndexOf(currentJob);
        if (own > 0)
        {
            jobs.RemoveAt(own);
            jobs.Insert(0, currentJob);
        }

        var y = m.Pad;
        var members = new List<int>();
        var levels = new Dictionary<int, int>();
        var taken = new HashSet<(int Column, int Level)>();
        var placed = new Dictionary<int, (int Column, int Level)>();
        for (var s = 0; s < jobs.Count; s++)
        {
            members.Clear();
            levels.Clear();
            taken.Clear();
            placed.Clear();
            for (var i = 0; i < rows.Count; i++)
                if (rows[i].JobId == jobs[s]) members.Add(i);
            _sections.Add(new SkillTreeSection(jobs[s], jobs[s] == currentJob, y));
            y += m.Heading;

            foreach (var i in members) Depth(rows, members, i, levels, 0);
            // By depth, then by the book's order: a needed skill is always placed before the skill that needs it.
            var sorted = new List<int>(members);
            sorted.Sort((a, b) => levels[a] != levels[b] ? levels[a].CompareTo(levels[b]) : a.CompareTo(b));
            var nextRoot = 0;
            var deepest = 0;
            foreach (var i in sorted)
            {
                var level = levels[i];
                int column;
                if (level == 0) column = nextRoot++;
                else
                {
                    column = 0;
                    foreach (var need in rows[i].Requires)
                    {
                        var parent = Find(rows, members, need.SkillId);
                        if (parent >= 0 && placed.TryGetValue(parent, out var at) && at.Level == level - 1)
                        {
                            column = at.Column;
                            break;
                        }
                    }
                }
                // The next free place to the right; past the last column, the first free place of the rows below.
                while (column >= columns || taken.Contains((column, level)))
                {
                    column++;
                    if (column < columns) continue;
                    column = 0;
                    level++;
                }
                taken.Add((column, level));
                placed[i] = (column, level);
                deepest = Math.Max(deepest, level);
                Columns = Math.Max(Columns, column + 1);
            }
            foreach (var i in members)
            {
                var (column, level) = placed[i];
                _nodes[i] = new SkillTreeNode(i, s, column, level, m.Pad + column * (m.NodeWidth + m.GapX), y + level * (m.NodeHeight + m.GapY));
            }
            var reading = new List<int>(members);
            reading.Sort((a, b) => placed[a].Level != placed[b].Level ? placed[a].Level.CompareTo(placed[b].Level) : placed[a].Column.CompareTo(placed[b].Column));
            _order.AddRange(reading);
            foreach (var i in members)
                foreach (var need in rows[i].Requires)
                {
                    var parent = Find(rows, members, need.SkillId);
                    if (parent < 0) continue;   // a requirement from another job's tree: the "Needs" line names it; no line is drawn across sections
                    var from = _nodes[parent];
                    var to = _nodes[i];
                    var locked = false;
                    foreach (var missing in rows[i].Missing)
                        if (missing.SkillId == need.SkillId) locked = true;
                    // A needed skill more than one row up: the line runs down the gutter right of the lower skill's column, so it crosses no node.
                    double? via = to.Level > from.Level + 1 ? Math.Min(m.Width - 2, to.X + m.NodeWidth + m.GapX / 2) : null;
                    _links.Add(new SkillTreeLink(parent, i, locked, from.X + m.NodeWidth / 2, from.Y + m.NodeHeight, to.Y - m.GapY / 2, to.X + m.NodeWidth / 2, to.Y, via,
                        from.Y + m.NodeHeight + m.GapY / 2));
                }
            y += members.Count == 0 ? 0 : (deepest + 1) * m.NodeHeight + deepest * m.GapY;
            y += m.Pad;
        }
        Height = y;
    }

    /// <summary>The list's height on a short screen is the caller's; this is the reading order's place of a row, or -1.</summary>
    public int PlaceOf(int row) => _order.IndexOf(row);

    private static int Depth(IReadOnlyList<SkillRow> rows, List<int> members, int index, Dictionary<int, int> levels, int guard)
    {
        if (levels.TryGetValue(index, out var known)) return known;
        var depth = 0;
        if (guard < 32)   // a loop in the data ends here; the validator refuses one long before
            foreach (var need in rows[index].Requires)
            {
                var parent = Find(rows, members, need.SkillId);
                if (parent >= 0 && parent != index) depth = Math.Max(depth, Depth(rows, members, parent, levels, guard + 1) + 1);
            }
        levels[index] = depth;
        return depth;
    }

    private static int Find(IReadOnlyList<SkillRow> rows, List<int> members, string skillId)
    {
        foreach (var i in members)
            if (rows[i].SkillId == skillId) return i;
        return -1;
    }
}
