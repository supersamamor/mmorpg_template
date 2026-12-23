using System.Collections.Generic;
using Game.Client.Core;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene.HudParts;

/// <summary>The HUD's colours as engine colours (T-1046), made once.</summary>
internal static class HudInk
{
    public static readonly Color Ink = UiSkin.C(UiTokens.Ink);
    public static readonly Color Mute = UiSkin.C(UiTokens.Mute);
    public static readonly Color Cream = UiSkin.C(UiTokens.Cream);
    public static readonly Color Plum = UiSkin.C(UiTokens.Plum);
    public static readonly Color White = UiSkin.C(UiTokens.White);
    public static readonly Color Sun = UiSkin.C(UiTokens.Sun);
    public static readonly Color Ok = UiSkin.C(UiTokens.Ok);
    public static readonly Color Danger = UiSkin.C(UiTokens.Danger);
    public static readonly Color SpBadge = UiSkin.C(UiTokens.SpBadge);
    public static readonly Color RefusalLine = UiSkin.C(UiTokens.RefusalLine);
    public static readonly Color Sky = new(0.81f, 0.9f, 0.96f);            // the portrait's backdrop
    public static readonly Color StampGold = new(1f, 0.84f, 0.45f);        // a stamp on the dark boss frame
    public static readonly Color Band = new(Ink.R, Ink.G, Ink.B, 0.38f);   // the chat lines' band
    public static readonly Color DarkBand = new(Ink.R, Ink.G, Ink.B, 0.86f);
    public static readonly Color Sweep = new(Ink.R, Ink.G, Ink.B, 0.72f);
    public static readonly Color Faint = new(1, 1, 1, 0.45f);
}

/// <summary>
/// The ID card (T-1046, design D-1045): the portrait with the level on it, the name and the job, HP and SP as bars with their numbers, and EXP with its share. On
/// a short screen EXP is a thin line along the bottom. A number is never cut: the bar beside it gives up the width. The whole card is one touch target.
/// T-1061 (design D-1047): the job's emblem, 20 dp, before the name, when the theme has a picture for the job's icon key.
/// </summary>
public sealed class IdCardPart : HudPart
{
    private readonly HudText _name, _job, _level, _hpLabel, _hpNumber, _spLabel, _spNumber, _expLabel, _expNumber;
    private Rect2 _portrait, _hpBar, _spBar, _expBar, _pill;
    private double _scale = 1;
    private bool _short;
    private double _hp, _sp, _exp;
    private Texture2D? _picture;
    private float _pulse;
    private string? _emblemKey;
    private Texture2D? _emblem;
    private Rect2 _emblemRect;

    /// <summary>A card; <paramref name="open"/> is what a tap does.</summary>
    public IdCardPart(HudContext hud, Action open) : base(hud)
    {
        _name = NewText();
        _job = NewText();
        _level = NewText();
        _hpLabel = NewText();
        _hpNumber = NewText();
        _spLabel = NewText();
        _spNumber = NewText();
        _expLabel = NewText();
        _expNumber = NewText();
        foreach (var text in new[] { _name, _hpLabel, _hpNumber, _spLabel, _spNumber, _expLabel, _expNumber }) text.Colour = HudInk.Ink;
        _job.Colour = HudInk.Mute;
        _level.Colour = HudInk.Cream;
        _hpLabel.Set(UiText.HpLabel);
        _spLabel.Set(UiText.SpLabel);
        _expLabel.Set(UiText.ExpLabel);
        Touch = hud.Target(open);
    }

    /// <summary>The card's touch target.</summary>
    public Button Touch { get; }

    /// <summary>The name and the job as shown (for the scripted runs).</summary>
    public string Words => _name.Text + _job.Text + " " + _level.Text + " " + _hpNumber.Text + " " + _spNumber.Text + " " + _expNumber.Text;

    /// <inheritdoc />
    protected override void OnShown(bool shown) => Touch.Visible = shown;

    /// <summary>The still of the player's own character, or null.</summary>
    public Texture2D? Picture
    {
        get => _picture;
        set
        {
            if (ReferenceEquals(_picture, value)) return;
            _picture = value;
            Hud.Dirty();
        }
    }

    /// <summary>The level-up pulse, 0 to 1: the card flashes yellow.</summary>
    public float Pulse
    {
        get => _pulse;
        set
        {
            if (Mathf.Abs(_pulse - value) < 0.004f) return;
            _pulse = value;
            Hud.Dirty();
        }
    }

    /// <summary>Where the portrait is drawn (for the still's size).</summary>
    public Rect2 Portrait => _portrait;

    /// <summary>Puts the card at <paramref name="rect"/>, drawn at <paramref name="scale"/> (the UI scale, capped on a short screen).</summary>
    public void Layout(HudRect rect, double scale)
    {
        Rect = HudContext.R(rect);
        _scale = scale;
        _short = Hud.Metrics.Short;
        HudContext.Put(Touch, rect);
        var font = Hud.FontPx(12, scale);
        foreach (var text in new[] { _job, _level, _hpLabel, _hpNumber, _spLabel, _spNumber, _expLabel, _expNumber }) text.Style(Hud.Bold, font);
        _name.Style(Hud.Bold, Hud.FontPx(_short ? 12 : 13, scale));
        Arrange();
    }

    /// <summary>The job emblem's icon key shown now (for the scripted runs), or null when the card has none.</summary>
    public string? EmblemKey => _emblem is null ? null : _emblemKey;

    /// <summary>
    /// Shows the character's numbers and the job's emblem (<paramref name="jobIcon"/>, the job's icon key; nothing is drawn when the theme has no picture for it).
    /// Redraws only when one changed.
    /// </summary>
    public void Set(string name, string job, int level, long hp, long maxHp, long sp, long maxSp, double exp, string? jobIcon = null)
    {
        var changed = false;
        if (_emblemKey != jobIcon)
        {
            _emblemKey = jobIcon;
            _emblem = UiSkin.Current.Icon(jobIcon);
            changed = true;
        }
        changed |= _name.Set(name);
        changed |= _job.Set(job.Length > 0 && name.Length > 0 ? " · " + job : job);
        changed |= _level.Set(UiText.Level(level));
        changed |= _hpNumber.Set(UiText.OutOf(hp, maxHp));
        changed |= _spNumber.Set(UiText.OutOf(sp, maxSp));
        changed |= _expNumber.Set(UiText.Percent(exp));
        var hpNow = KitMarks.Fraction(hp, maxHp);
        var spNow = KitMarks.Fraction(sp, maxSp);
        if (!changed && Math.Abs(hpNow - _hp) < 1e-6 && Math.Abs(spNow - _sp) < 1e-6 && Math.Abs(exp - _exp) < 1e-6) return;
        _hp = hpNow;
        _sp = spNow;
        _exp = exp;
        if (changed) Arrange();
        Hud.Dirty();
    }

    private void Arrange()
    {
        float K(double dp) => Hud.Px(dp, _scale);
        var side = K(UiSizes.Portrait.For(_short));
        _portrait = new Rect2(Rect.Position.X + K(6), Rect.Position.Y + (Rect.Size.Y - side) / 2, side, side);
        var left = _portrait.End.X + K(7);
        var right = Rect.End.X - K(9);
        var top = Rect.Position.Y + K(_short ? 6 : 8);
        var row = K(_short ? 14 : 16);
        var step = K(_short ? 15 : 17);
        var nameLeft = left;
        if (_emblem is not null)
        {
            var emblem = K(UiSizes.JobEmblem.For(_short));
            _emblemRect = new Rect2(left, top + (row - emblem) / 2, emblem, emblem);
            nameLeft += emblem + K(UiSizes.JobEmblemGap.For(_short));
        }
        var nameWidth = Mathf.Min(_name.Natural, right - nameLeft);
        _name.Place(new Rect2(nameLeft, top, nameWidth, row));
        _job.Place(new Rect2(nameLeft + nameWidth, top, Mathf.Max(0, right - nameLeft - nameWidth), row));
        _job.Visible = right - nameLeft - nameWidth > K(12);
        var label = K(26);
        var barHeight = K(_short ? 10 : 12);
        void Line(int index, HudText name, HudText number, ref Rect2 bar, float height)
        {
            var y = top + step * index;
            name.Place(new Rect2(left, y, label, row));
            var width = Mathf.Min(number.Natural, right - left - label);
            number.Place(new Rect2(right - width, y, width, row), HorizontalAlignment.Right);
            bar = new Rect2(left + label, y + (row - height) / 2, Mathf.Max(0, right - width - K(5) - left - label), height);
        }
        Line(1, _hpLabel, _hpNumber, ref _hpBar, barHeight);
        Line(2, _spLabel, _spNumber, ref _spBar, barHeight);
        if (_short)
        {
            _expBar = new Rect2(Rect.Position.X + K(6), Rect.End.Y - K(9), Rect.Size.X - K(14), K(5));
            _expLabel.Visible = _expNumber.Visible = false;
        }
        else
        {
            _expLabel.Visible = _expNumber.Visible = true;
            Line(3, _expLabel, _expNumber, ref _expBar, K(8));
        }
        var pillWidth = _level.Natural + K(12);
        _pill = new Rect2(_portrait.Position.X - K(1), _portrait.End.Y - K(14), pillWidth, K(15));
        _level.Place(_pill, HorizontalAlignment.Center);
    }

    /// <inheritdoc />
    public override void PaintUnder(HudCanvas canvas)
    {
        canvas.Piece(UiKeys.IdCardFrame, Rect, _pulse > 0 ? Colors.White.Lerp(HudInk.Sun, _pulse) : null);
        canvas.Piece(UiKeys.PortraitMask, _portrait, HudInk.Sky);
        var inset = Hud.Px(_short ? 1.5 : 2, _scale);
        canvas.Bar(BarKind.Hp, _hpBar, _hp, inset);
        canvas.Bar(BarKind.Sp, _spBar, _sp, inset);
        canvas.Bar(BarKind.Exp, _expBar, _exp, Hud.Px(1.5, _scale));
    }

    /// <inheritdoc />
    public override void PaintIcons(HudCanvas canvas)
    {
        if (_picture is not null) canvas.DrawTextureRect(_picture, _portrait.Grow(-Hud.Px(2, _scale)), false);
        if (_emblem is not null) canvas.DrawTextureRect(_emblem, _emblemRect, false);
    }

    /// <inheritdoc />
    public override void PaintOver(HudCanvas canvas)
    {
        canvas.Piece(UiKeys.PortraitFrame, _portrait);
        canvas.Piece(UiKeys.TagPill, _pill, HudInk.Ink);
    }

    /// <inheritdoc />
    public override void FindProblems(List<string> into) => MustFit(into, "the ID card", _hpNumber, _spNumber, _expNumber, _level);
}

/// <summary>One status of a status row (T-1046): what the row needs to draw it.</summary>
public struct StatusEntry
{
    /// <summary>The status id (for the scripted runs), or the mark's name.</summary>
    public string Id;

    /// <summary>The name, for the letter drawn when the icon has no picture.</summary>
    public string Name;

    /// <summary>The icon's asset key, or null.</summary>
    public string? IconKey;

    /// <summary>A debuff: the frame with cut corners and the arrow down.</summary>
    public bool Debuff;

    /// <summary>The stacks; above 1 they are shown.</summary>
    public int Stacks;

    /// <summary>The words under the icon: the time left.</summary>
    public string Timer;

    /// <summary>A mark, not a status: a live event, a run's bonus, a risk mode with no room for its chip. A yellow tile with the first letter.</summary>
    public bool Mark;
}

/// <summary>
/// A row of statuses (T-1046, design D-1045): each an icon in a frame whose shape says buff (rounded, an arrow up) or debuff (cut corners, an arrow down), with its
/// stacks and the time left under it. Marks (live events, T-1015) come first as yellow letter tiles. It shows as many as fit its width; the sheet a tap opens lists
/// all. The own row is one touch target; the boss's row inside its frame has none.
/// </summary>
public sealed class StatusRowPart : HudPart
{
    /// <summary>The most statuses a row draws.</summary>
    public const int Max = 8;

    private readonly StatusEntry[] _entries = new StatusEntry[Max];
    private readonly Texture2D?[] _pictures = new Texture2D?[Max];
    private readonly HudText[] _timers = new HudText[Max];
    private readonly HudText[] _stacks = new HudText[Max];
    private readonly HudText[] _letters = new HudText[Max];
    private int _count, _filling;
    private bool _changed;
    private float _icon = 30, _gap = 9, _unit = 1;
    private bool _timersShown = true;
    private int _fit = Max;

    /// <summary>A row; with <paramref name="open"/> it is a touch target.</summary>
    public StatusRowPart(HudContext hud, Action? open) : base(hud)
    {
        for (var i = 0; i < Max; i++)
        {
            _timers[i] = NewText();
            _timers[i].Colour = HudInk.Cream;
            _timers[i].Outline = HudInk.Ink;
            _stacks[i] = NewText();
            _stacks[i].Colour = HudInk.White;
            _letters[i] = NewText();
            _letters[i].Colour = HudInk.Ink;
            _entries[i].Id = _entries[i].Name = _entries[i].Timer = string.Empty;
        }
        if (open is not null) Touch = hud.Target(open);
    }

    /// <summary>The row's touch target, or null.</summary>
    public Button? Touch { get; }

    /// <summary>How many statuses are drawn.</summary>
    public int Count => Math.Min(_count, _fit);

    /// <summary>How many the row has room for.</summary>
    public int Fit => _fit;

    /// <inheritdoc />
    protected override void OnShown(bool shown)
    {
        if (Touch is not null) Touch.Visible = shown;
    }

    /// <summary>The entry at <paramref name="index"/> (for the scripted runs' lines).</summary>
    public StatusEntry Entry(int index) => _entries[index];

    /// <summary>True when the entry at <paramref name="index"/> has a picture (false: its letter is drawn).</summary>
    public bool HasPicture(int index) => _pictures[index] is not null;

    /// <summary>
    /// Puts the row at <paramref name="rect"/> with icons of <paramref name="iconDp"/> at <paramref name="scale"/>; <paramref name="timers"/>: the time left under
    /// each icon (the boss's row has none).
    /// </summary>
    public void Layout(HudRect rect, double iconDp, double scale, bool timers)
    {
        Rect = HudContext.R(rect);
        _unit = Hud.Px(1, scale);
        _icon = (float)iconDp * _unit;
        _gap = 9 * _unit;
        _timersShown = timers;
        _fit = Math.Min(Max, StatusRules.Fit(Rect.Size.X - 6 * _unit, _icon, _gap));
        if (Touch is not null) HudContext.Put(Touch, rect);
        var small = Hud.FontPx(12, scale);
        for (var i = 0; i < Max; i++)
        {
            _timers[i].Style(Hud.Bold, small);
            _timers[i].OutlineSize = Math.Max(2, Mathf.RoundToInt(3 * _unit));
            _stacks[i].Style(Hud.Bold, Hud.FontPx(11, scale));
            _letters[i].Style(Hud.Bold, Math.Max(8, Mathf.RoundToInt(_icon * 0.55f)));
        }
        Arrange();
        Hud.Dirty();
    }

    /// <summary>Starts a new list of statuses.</summary>
    public void Begin()
    {
        _filling = 0;
        _changed = false;
    }

    /// <summary>The next status of the list. More than <see cref="Max"/> are left out.</summary>
    public void Add(in StatusEntry entry)
    {
        if (_filling >= Max) return;
        ref var old = ref _entries[_filling];
        if (old.Id != entry.Id || old.IconKey != entry.IconKey || old.Debuff != entry.Debuff || old.Stacks != entry.Stacks || old.Timer != entry.Timer || old.Mark != entry.Mark || old.Name != entry.Name)
        {
            if (old.IconKey != entry.IconKey || old.Id != entry.Id) _pictures[_filling] = entry.Mark ? null : UiSkin.Current.Icon(entry.IconKey);
            old = entry;
            _changed = true;
        }
        _filling++;
    }

    /// <summary>Ends the list. Redraws only when something changed.</summary>
    public void End()
    {
        if (_filling != _count) _changed = true;
        _count = _filling;
        if (!_changed) return;
        Arrange();
        Hud.Dirty();
    }

    /// <summary>The icons load again (the theme's loader arrived).</summary>
    public void Reload()
    {
        for (var i = 0; i < _count; i++) _pictures[i] = _entries[i].Mark ? null : UiSkin.Current.Icon(_entries[i].IconKey);
        Arrange();
        Hud.Dirty();
    }

    private Rect2 IconRect(int index) => new(Rect.Position.X + 3 * _unit + index * (_icon + _gap), Rect.Position.Y + 2 * _unit, _icon, _icon);

    private void Arrange()
    {
        for (var i = 0; i < Max; i++)
        {
            var on = i < Count;
            _timers[i].Visible = on && _timersShown;
            _stacks[i].Visible = on && _entries[i].Stacks > 1 && !_entries[i].Mark;
            _letters[i].Visible = on && _pictures[i] is null;
            if (!on) continue;
            var icon = IconRect(i);
            _timers[i].Set(_entries[i].Timer);
            _timers[i].Place(new Rect2(icon.Position.X - _gap / 2, icon.End.Y, _icon + _gap, 15 * _unit), HorizontalAlignment.Center);
            _stacks[i].Set(StatusRules.StacksText(_entries[i].Stacks));
            _stacks[i].Place(StackPill(i), HorizontalAlignment.Center);
            _letters[i].Set(UiIcon.LetterOf(_entries[i].Name));
            _letters[i].Place(icon, HorizontalAlignment.Center);
        }
    }

    private Rect2 StackPill(int index)
    {
        var icon = IconRect(index);
        var width = _stacks[index].Natural + 6 * _unit;
        return new Rect2(icon.Position.X - 4 * _unit, icon.End.Y - 13 * _unit, width, 14 * _unit);
    }

    /// <inheritdoc />
    public override void PaintUnder(HudCanvas canvas)
    {
        for (var i = 0; i < Count; i++)
            if (_entries[i].Mark) canvas.Piece(UiKeys.TagPill, IconRect(i), HudInk.Sun);
            else if (!UiSkin.Current.IconHasPlate(_entries[i].IconKey)) canvas.Piece(StatusRules.FrameOf(_entries[i].Debuff), IconRect(i));
    }

    /// <inheritdoc />
    public override void PaintIcons(HudCanvas canvas)
    {
        for (var i = 0; i < Count; i++)
            if (_pictures[i] is { } picture)
                UiIcon.Paint(canvas, UiSkin.Current.IconHasPlate(_entries[i].IconKey) ? IconRect(i) : IconRect(i).Grow(-3 * _unit), picture, string.Empty, 0, false, false);
    }

    /// <inheritdoc />
    public override void PaintOver(HudCanvas canvas)
    {
        for (var i = 0; i < Count; i++)
        {
            if (_entries[i].Mark) continue;
            var icon = IconRect(i);
            var dot = new Rect2(icon.End.X - 9 * _unit, icon.Position.Y - 5 * _unit, 14 * _unit, 14 * _unit);
            canvas.Piece(UiKeys.Dot, dot, _entries[i].Debuff ? HudInk.Danger : HudInk.Ok);
            canvas.Piece(StatusRules.MarkOf(_entries[i].Debuff), dot.Grow(-2.5f * _unit), HudInk.White);
            if (_entries[i].Stacks > 1) canvas.Piece(UiKeys.TagPill, StackPill(i), HudInk.Ink);
        }
    }
}

/// <summary>One other member of the party, as the party block draws it (T-1046).</summary>
public struct PartyEntry
{
    /// <summary>The member's name.</summary>
    public string Name;

    /// <summary>The party's leader.</summary>
    public bool Leader;

    /// <summary>HP, 0 to 1.</summary>
    public double Hp;

    /// <summary>SP, 0 to 1.</summary>
    public double Sp;

    /// <summary>Fallen.</summary>
    public bool Fallen;

    /// <summary>Away, or on another map: the words say which.</summary>
    public string Where;
}

/// <summary>
/// The party block (T-1046, design D-1045): a row per other member with a mark for the leader, the name, HP and SP, and "Fallen" in words with the name struck
/// through; on a short screen a grid two wide with the name and HP; where even that has no room, one line saying how many stand. One touch target.
/// </summary>
public sealed class PartyBlockPart : HudPart
{
    /// <summary>The most members drawn.</summary>
    public const int Max = 8;

    private readonly PartyEntry[] _entries = new PartyEntry[Max];
    private readonly HudText[] _names = new HudText[Max];
    private readonly HudText[] _tags = new HudText[Max];
    private readonly HudText _line;
    private int _count, _filling, _standing, _members;
    private bool _changed;
    private PartyBlockMode _mode;

    /// <summary>A block; <paramref name="open"/> is what a tap does.</summary>
    public PartyBlockPart(HudContext hud, Action open) : base(hud)
    {
        for (var i = 0; i < Max; i++)
        {
            _names[i] = NewText();
            _names[i].Colour = HudInk.Ink;
            _tags[i] = NewText();
            _tags[i].Colour = HudInk.White;
            _entries[i].Name = _entries[i].Where = string.Empty;
        }
        _line = NewText();
        _line.Colour = HudInk.Ink;
        Touch = hud.Target(open);
    }

    /// <summary>The block's touch target.</summary>
    public Button Touch { get; }

    /// <summary>How the block is drawn now.</summary>
    public PartyBlockMode Mode => _mode;

    /// <summary>What the block says (for the scripted runs).</summary>
    public string Words
    {
        get
        {
            if (_mode == PartyBlockMode.Chip) return _line.Text;
            var words = new System.Text.StringBuilder();
            for (var i = 0; i < _count; i++) words.Append(_names[i].Text).Append(_tags[i].Visible ? " " + _tags[i].Text : string.Empty).Append("; ");
            return words.ToString();
        }
    }

    /// <inheritdoc />
    protected override void OnShown(bool shown) => Touch.Visible = shown;

    /// <summary>Puts the block at <paramref name="rect"/> in a mode.</summary>
    public void Layout(HudRect rect, PartyBlockMode mode)
    {
        Rect = HudContext.R(rect);
        _mode = mode;
        HudContext.Put(Touch, rect);
        var font = Hud.FontPx(12);
        for (var i = 0; i < Max; i++)
        {
            _names[i].Style(Hud.Bold, font);
            _tags[i].Style(Hud.Bold, Hud.FontPx(11));
        }
        _line.Style(Hud.Bold, Hud.FontPx(13));
        Arrange();
        Hud.Dirty();
    }

    /// <summary>Starts a new list of members; <paramref name="members"/> counts the own character too.</summary>
    public void Begin(int members)
    {
        _filling = 0;
        _changed = members != _members;
        _members = members;
    }

    /// <summary>The next other member.</summary>
    public void Add(in PartyEntry entry)
    {
        if (_filling >= Max) return;
        ref var old = ref _entries[_filling];
        if (old.Name != entry.Name || old.Leader != entry.Leader || old.Fallen != entry.Fallen || old.Where != entry.Where || Math.Abs(old.Hp - entry.Hp) > 1e-6 || Math.Abs(old.Sp - entry.Sp) > 1e-6)
        {
            old = entry;
            _changed = true;
        }
        _filling++;
    }

    /// <summary>Ends the list; <paramref name="ownFallen"/>: the own character is down too. Redraws only when something changed.</summary>
    public void End(bool ownFallen)
    {
        var fallen = ownFallen ? 1 : 0;
        for (var i = 0; i < _filling; i++)
            if (_entries[i].Fallen) fallen++;
        var standing = PartyBlockRules.Standing(_members, fallen);
        if (_filling != _count || standing != _standing) _changed = true;
        _count = _filling;
        _standing = standing;
        if (!_changed) return;
        Arrange();
        Hud.Dirty();
    }

    private Rect2 Cell(int index)
    {
        if (_mode == PartyBlockMode.Grid)
        {
            var rows = Math.Max(1, (_count + 1) / 2);
            var size = new Vector2(Rect.Size.X / 2, Rect.Size.Y / rows);
            return new Rect2(Rect.Position + new Vector2(index % 2 * size.X, index / 2 * size.Y), size);
        }
        var height = Rect.Size.Y / Math.Max(1, _count);
        return new Rect2(Rect.Position.X, Rect.Position.Y + index * height, Rect.Size.X, height);
    }

    private void Arrange()
    {
        var chip = _mode == PartyBlockMode.Chip;
        _line.Visible = chip;
        if (chip)
        {
            _line.Set(UiText.PartyStanding(_standing, _members));
            _line.Place(new Rect2(Rect.Position.X + Hud.Px(32), Rect.Position.Y, Mathf.Max(0, Rect.Size.X - Hud.Px(40)), Rect.Size.Y));
        }
        for (var i = 0; i < Max; i++)
        {
            var on = !chip && i < _count;
            _names[i].Visible = on;
            _tags[i].Visible = false;
            if (!on) continue;
            var cell = Cell(i);
            var entry = _entries[i];
            var grid = _mode == PartyBlockMode.Grid;
            var left = cell.Position.X + Hud.Px(grid ? 8 : 32);
            var right = cell.End.X - Hud.Px(grid ? 8 : 10);
            var tag = entry.Fallen ? UiText.PartyFallen : entry.Where;
            var tagWidth = 0f;
            if (tag.Length > 0 && !grid)
            {
                _tags[i].Set(tag);
                tagWidth = _tags[i].Natural + Hud.Px(12);
                _tags[i].Visible = true;
                _tags[i].Place(new Rect2(right - tagWidth, cell.Position.Y + Hud.Px(5), tagWidth, Hud.Px(15)), HorizontalAlignment.Center);
            }
            _names[i].Set(grid && entry.Leader ? entry.Name + " " + UiText.PartyLeaderMark.Trim() : entry.Name);
            _names[i].Colour = entry.Fallen ? HudInk.Mute : HudInk.Ink;
            _names[i].Place(new Rect2(left, cell.Position.Y + Hud.Px(4), Mathf.Max(0, right - left - tagWidth - (tagWidth > 0 ? Hud.Px(4) : 0)), Hud.Px(16)));
        }
    }

    /// <inheritdoc />
    public override void PaintUnder(HudCanvas canvas)
    {
        canvas.Piece(UiKeys.ChipSolid, Rect);
        if (_mode == PartyBlockMode.Chip)
        {
            canvas.Piece(UiKeys.Glyphs.Party, new Rect2(Rect.Position.X + Hud.Px(8), Rect.Position.Y + (Rect.Size.Y - Hud.Px(20)) / 2, Hud.Px(20), Hud.Px(20)), HudInk.Ink);
            return;
        }
        var grid = _mode == PartyBlockMode.Grid;
        for (var i = 0; i < _count; i++)
        {
            var cell = Cell(i);
            var entry = _entries[i];
            var left = cell.Position.X + Hud.Px(grid ? 8 : 32);
            var width = cell.Size.X - Hud.Px(grid ? 16 : 42);
            if (!grid)
                canvas.Piece(entry.Leader ? UiKeys.Glyphs.Crown : UiKeys.Glyphs.People, new Rect2(cell.Position.X + Hud.Px(8), cell.Position.Y + (cell.Size.Y - Hud.Px(18)) / 2, Hud.Px(18), Hud.Px(18)),
                    entry.Fallen ? HudInk.Mute : HudInk.Ink);
            var top = cell.Position.Y + Hud.Px(grid ? 21 : 22);
            canvas.Bar(BarKind.Hp, new Rect2(left, top, width, Hud.Px(grid ? 7 : 8)), entry.Hp, Hud.Px(1.5));
            if (!grid) canvas.Bar(BarKind.Sp, new Rect2(left, top + Hud.Px(10), width, Hud.Px(6)), entry.Sp, Hud.Px(1.5));
            if (_tags[i].Visible) canvas.Piece(UiKeys.TagPill, _tags[i].Box, entry.Fallen ? HudInk.Danger : HudInk.Ink);
            // A fallen member's name is struck through: a mark, not a colour.
            if (entry.Fallen)
            {
                var name = _names[i].Box;
                canvas.Piece(UiKeys.TagPill, new Rect2(name.Position.X, name.Position.Y + name.Size.Y / 2, Mathf.Min(_names[i].Natural, name.Size.X), Mathf.Max(1, Hud.Px(1.5))), HudInk.Ink);
            }
        }
    }
}

/// <summary>
/// The quest tracker (T-1046, design D-1045): a sticky note with the tracked quest's name and its first line with the server's counter. Where the layout joins it
/// with the daily track it is one chip: the name with the counter, and the track's points on a tag. A tap opens the quest log.
/// </summary>
public sealed class TrackerPart : HudPart
{
    private readonly HudText _name, _line, _tag;
    private bool _merged;
    private Rect2 _tagBox;

    /// <summary>A tracker; <paramref name="open"/> is what a tap does.</summary>
    public TrackerPart(HudContext hud, Action open) : base(hud)
    {
        _name = NewText();
        _line = NewText();
        _tag = NewText();
        _name.Colour = _line.Colour = _tag.Colour = HudInk.Ink;
        Touch = hud.Target(open);
    }

    /// <summary>The tracker's touch target (the scripted runs press it).</summary>
    public Button Touch { get; }

    /// <summary>What the tracker says: the name, then the line or the counter (for the scripted runs).</summary>
    public string Words => _name.Text + (_line.Visible && _line.Text.Length > 0 ? "\n" + _line.Text : string.Empty) + (_tag.Visible && _tag.Text.Length > 0 ? " [" + _tag.Text + "]" : string.Empty);

    /// <inheritdoc />
    protected override void OnShown(bool shown) => Touch.Visible = shown;

    /// <summary>Puts the tracker at <paramref name="rect"/>; <paramref name="merged"/>: one chip with the daily track's tag.</summary>
    public void Layout(HudRect rect, bool merged)
    {
        Rect = HudContext.R(rect);
        _merged = merged;
        HudContext.Put(Touch, rect);
        _name.Style(Hud.Bold, Hud.FontPx(merged ? 12 : 13));
        _line.Style(Hud.Bold, Hud.FontPx(12));
        _tag.Style(Hud.Bold, Hud.FontPx(12));
        Arrange();
        Hud.Dirty();
    }

    /// <summary>
    /// Shows a quest: its <paramref name="name"/>, its first <paramref name="line"/> (the note), its <paramref name="counter"/> (the chip) and the daily track's
    /// <paramref name="tag"/> (the chip; empty for none).
    /// </summary>
    public void Set(string name, string line, string counter, string tag)
    {
        var changed = _name.Set(_merged && counter.Length > 0 ? name + " " + counter : name);
        changed |= _line.Set(line);
        changed |= _tag.Set(tag);
        if (!changed) return;
        Arrange();
        Hud.Dirty();
    }

    private void Arrange()
    {
        var pad = Hud.Px(10);
        _line.Visible = !_merged;
        _tag.Visible = _merged && _tag.Text.Length > 0;
        if (_merged)
        {
            var tagWidth = _tag.Visible ? Mathf.Min(_tag.Natural + Hud.Px(14), Rect.Size.X / 2) : 0;
            _tagBox = new Rect2(Rect.End.X - pad - tagWidth, Rect.Position.Y + (Rect.Size.Y - Hud.Px(18)) / 2, tagWidth, Hud.Px(18));
            _tag.Place(_tagBox, HorizontalAlignment.Center);
            _name.Place(new Rect2(Rect.Position.X + pad, Rect.Position.Y, Mathf.Max(0, Rect.Size.X - 2 * pad - tagWidth - (tagWidth > 0 ? Hud.Px(6) : 0)), Rect.Size.Y));
            return;
        }
        var oneLine = _line.Text.Length == 0;
        var row = Hud.Px(18);
        var top = Rect.Position.Y + (Rect.Size.Y - (oneLine ? row : 2 * row)) / 2;
        _name.Place(new Rect2(Rect.Position.X + pad, top, Rect.Size.X - 2 * pad, row));
        _line.Place(new Rect2(Rect.Position.X + pad, top + row, Rect.Size.X - 2 * pad, row));
    }

    /// <inheritdoc />
    public override void PaintUnder(HudCanvas canvas)
    {
        if (_merged)
        {
            canvas.Piece(UiKeys.ChipSolid, Rect);
            if (_tag.Visible) canvas.Piece(UiKeys.TagPill, _tagBox, HudInk.Sun);
            return;
        }
        canvas.Piece(UiKeys.Note, Rect);
        canvas.Piece(UiKeys.NoteTape, new Rect2(Rect.Position.X + Rect.Size.X / 2 - Hud.Px(22), Rect.Position.Y - Hud.Px(6), Hud.Px(44), Hud.Px(12)));
    }
}

/// <summary>
/// The daily track's chip (T-1046, design D-1045): the track's name as the server sends it, its points out of the most with a bar that has a tick at each
/// milestone, and how many milestones are claimed. A tap opens the quest log on the checklist.
/// </summary>
public sealed class DailyTrackPart : HudPart
{
    private readonly HudText _name, _points, _claimed;
    private Rect2 _bar;
    private double _fraction;
    private readonly double[] _ticks = new double[12];
    private int _tickCount;

    /// <summary>A chip; <paramref name="open"/> is what a tap does.</summary>
    public DailyTrackPart(HudContext hud, Action open) : base(hud)
    {
        _name = NewText();
        _points = NewText();
        _claimed = NewText();
        _name.Colour = _points.Colour = HudInk.Ink;
        _claimed.Colour = HudInk.Mute;
        Touch = hud.Target(open);
    }

    /// <summary>The chip's touch target.</summary>
    public Button Touch { get; }

    /// <summary>What the chip says (for the scripted runs).</summary>
    public string Words => _name.Text + " " + _points.Text + " " + _claimed.Text;

    /// <inheritdoc />
    protected override void OnShown(bool shown) => Touch.Visible = shown;

    /// <summary>Puts the chip at <paramref name="rect"/>.</summary>
    public void Layout(HudRect rect)
    {
        Rect = HudContext.R(rect);
        HudContext.Put(Touch, rect);
        foreach (var text in new[] { _name, _points, _claimed }) text.Style(Hud.Bold, Hud.FontPx(12));
        Arrange();
        Hud.Dirty();
    }

    /// <summary>Shows a track. <paramref name="ticks"/> are the milestones as shares of the bar; they are copied.</summary>
    public void Set(string name, string points, string claimed, double fraction, IReadOnlyList<double> ticks)
    {
        var changed = _name.Set(name);
        changed |= _points.Set(points);
        changed |= _claimed.Set(claimed);
        var count = Math.Min(_ticks.Length, ticks.Count);
        if (count != _tickCount) changed = true;
        for (var i = 0; i < count; i++)
        {
            if (Math.Abs(_ticks[i] - ticks[i]) > 1e-6) changed = true;
            _ticks[i] = ticks[i];
        }
        _tickCount = count;
        if (!changed && Math.Abs(fraction - _fraction) < 1e-6) return;
        _fraction = fraction;
        Arrange();
        Hud.Dirty();
    }

    private void Arrange()
    {
        var pad = Hud.Px(9);
        var left = Rect.Position.X + pad;
        var right = Rect.End.X - pad - Hud.Px(2);
        var row = Hud.Px(16);
        var top = Rect.Position.Y + (Rect.Size.Y - row - Hud.Px(14)) / 2;
        var claimedWidth = Mathf.Min(_claimed.Natural, (right - left) / 3);
        _claimed.Place(new Rect2(right - claimedWidth, top, claimedWidth, row), HorizontalAlignment.Right);
        var pointsWidth = Mathf.Min(_points.Natural, right - left - claimedWidth - Hud.Px(6));
        var nameWidth = Mathf.Min(_name.Natural, Mathf.Max(0, right - left - claimedWidth - pointsWidth - Hud.Px(12)));
        _name.Place(new Rect2(left, top, nameWidth, row));
        _name.Visible = nameWidth > Hud.Px(10);
        _points.Place(new Rect2(left + (_name.Visible ? nameWidth + Hud.Px(6) : 0), top, pointsWidth, row));
        _bar = new Rect2(left, top + row + Hud.Px(3), right - left, Hud.Px(10));
    }

    /// <inheritdoc />
    public override void PaintUnder(HudCanvas canvas)
    {
        canvas.Piece(UiKeys.ChipSolid, Rect);
        canvas.Bar(BarKind.Kpi, _bar, _fraction, Hud.Px(2));
        var inner = _bar.Grow(-Hud.Px(2));
        var wide = Mathf.Max(1, Hud.Px(2));
        for (var i = 0; i < _tickCount; i++)
            if (_ticks[i] > 0 && _ticks[i] < 1) canvas.Piece(UiKeys.TagPill, new Rect2(inner.Position.X + inner.Size.X * (float)_ticks[i] - wide / 2, _bar.Position.Y, wide, _bar.Size.Y), HudInk.Ink);
    }

    /// <inheritdoc />
    public override void FindProblems(List<string> into) => MustFit(into, "the daily track", _points);
}

/// <summary>
/// A chip of two short lines with a glyph (T-1046): the risk mode that is on (dashed: the mode's name, and the pouch with its count), or the live event under the
/// corner map (one line). With <c>open</c> it is a touch target.
/// </summary>
public sealed class LineChipPart : HudPart
{
    private readonly HudText _first, _second;
    private readonly string _glyph;
    private readonly bool _dashed;

    /// <summary>A chip with its glyph; <paramref name="dashed"/> for the dashed outline; <paramref name="open"/> is what a tap does, or null.</summary>
    public LineChipPart(HudContext hud, string glyph, bool dashed, Action? open) : base(hud)
    {
        _glyph = glyph;
        _dashed = dashed;
        _first = NewText();
        _second = NewText();
        _first.Colour = HudInk.Ink;
        _second.Colour = HudInk.Mute;
        if (open is not null) Touch = hud.Target(open);
    }

    /// <summary>The chip's touch target, or null.</summary>
    public Button? Touch { get; }

    /// <summary>What the chip says (for the scripted runs).</summary>
    public string Words => _second.Text.Length > 0 ? _first.Text + " | " + _second.Text : _first.Text;

    /// <inheritdoc />
    protected override void OnShown(bool shown)
    {
        if (Touch is not null) Touch.Visible = shown;
    }

    /// <summary>Puts the chip at <paramref name="rect"/>.</summary>
    public void Layout(HudRect rect)
    {
        Rect = HudContext.R(rect);
        if (Touch is not null) HudContext.Put(Touch, rect);
        _first.Style(Hud.Bold, Hud.FontPx(12));
        _second.Style(Hud.Bold, Hud.FontPx(12));
        Arrange();
        Hud.Dirty();
    }

    /// <summary>Shows the chip's lines (the second may be empty).</summary>
    public void Set(string first, string second)
    {
        var changed = _first.Set(first);
        changed |= _second.Set(second);
        if (!changed) return;
        Arrange();
        Hud.Dirty();
    }

    private void Arrange()
    {
        var glyph = Hud.Px(18);
        var left = Rect.Position.X + Hud.Px(8) + glyph + Hud.Px(5);
        var width = Mathf.Max(0, Rect.End.X - Hud.Px(9) - left);
        var row = Hud.Px(15);
        var two = _second.Text.Length > 0 && Rect.Size.Y >= 2 * row + Hud.Px(6);
        _second.Visible = two;
        var top = Rect.Position.Y + (Rect.Size.Y - (two ? 2 * row : row)) / 2;
        _first.Place(new Rect2(left, top, width, row));
        _second.Place(new Rect2(left, top + row, width, row));
    }

    /// <inheritdoc />
    public override void PaintUnder(HudCanvas canvas)
    {
        canvas.Piece(_dashed ? UiKeys.ChipDashed : UiKeys.ChipSolid, Rect);
        var glyph = Hud.Px(18);
        canvas.Piece(_glyph, new Rect2(Rect.Position.X + Hud.Px(8), Rect.Position.Y + (Rect.Size.Y - glyph) / 2, glyph, glyph), HudInk.Ink);
    }
}
