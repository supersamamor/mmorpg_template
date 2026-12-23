using System.Collections.Generic;
using Game.Client.Core;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene.HudParts;

/// <summary>
/// A HUD button (T-1046, design D-1045): a chip with a glyph and a word under it (Menu, Bag), or the glyph alone (Chat), and a count dot at its corner when
/// something waits behind it. The touch target is its own, or one another class owns (the chat panel's).
/// </summary>
public sealed class HudButtonPart : HudPart
{
    private readonly HudText _word, _count;
    private readonly string _glyph;
    private int _shownCount;
    private bool _dot;
    private bool _down;

    /// <summary>A button with its glyph and word (empty for none); <paramref name="touch"/>: a target made elsewhere, else one is made that calls <paramref name="pressed"/>.</summary>
    public HudButtonPart(HudContext hud, string glyph, string word, Action? pressed, Button? touch = null) : base(hud)
    {
        _glyph = glyph;
        _word = NewText();
        _word.Colour = HudInk.Ink;
        _word.Set(word);
        _count = NewText();
        _count.Colour = HudInk.White;
        _count.Visible = false;
        Touch = touch ?? hud.Target(pressed ?? (() => { }));
        Touch.ButtonDown += () => SetDown(true);
        Touch.ButtonUp += () => SetDown(false);
    }

    /// <summary>The button's touch target.</summary>
    public Button Touch { get; }

    /// <summary>The number on the dot; 0 for none.</summary>
    public int Count
    {
        get => _shownCount;
        set
        {
            if (_shownCount == value) return;
            _shownCount = value;
            _count.Visible = value > 0;
            _count.Set(value > 99 ? "99+" : value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Arrange();
            Hud.Dirty();
        }
    }

    /// <summary>A dot with no number: something new waits (unread chat).</summary>
    public bool Dot
    {
        get => _dot;
        set
        {
            if (_dot == value) return;
            _dot = value;
            Hud.Dirty();
        }
    }

    /// <inheritdoc />
    protected override void OnShown(bool shown) => Touch.Visible = shown;

    /// <summary>Puts the button at <paramref name="rect"/>.</summary>
    public void Layout(HudRect rect)
    {
        Rect = HudContext.R(rect);
        HudContext.Put(Touch, rect);
        _word.Style(Hud.Bold, Hud.FontPx(12));
        _count.Style(Hud.Bold, Hud.FontPx(11));
        Arrange();
        Hud.Dirty();
    }

    private Rect2 DotRect()
    {
        var side = Mathf.Max(Hud.Px(18), _count.Natural + Hud.Px(8));
        return new Rect2(Rect.End.X - side + Hud.Px(5), Rect.Position.Y - Hud.Px(5), side, Hud.Px(18));
    }

    private void Arrange()
    {
        _word.Place(new Rect2(Rect.Position.X + Hud.Px(2), Rect.End.Y - Hud.Px(20), Rect.Size.X - Hud.Px(4), Hud.Px(14)), HorizontalAlignment.Center);
        _count.Place(DotRect(), HorizontalAlignment.Center);
    }

    private void SetDown(bool down)
    {
        if (_down == down) return;
        _down = down;
        Hud.Dirty();
    }

    /// <inheritdoc />
    public override void PaintUnder(HudCanvas canvas)
    {
        canvas.Piece(UiKeys.ChipSolid, Rect, _down ? HudInk.Sun.Lerp(Colors.White, 0.5f) : null);
        var wordless = _word.Text.Length == 0;
        var side = Mathf.Min(Rect.Size.X, Rect.Size.Y) * (wordless ? 0.5f : 0.42f);
        var top = wordless ? Rect.Position.Y + (Rect.Size.Y - side) / 2 : Rect.Position.Y + Hud.Px(6);
        canvas.Piece(_glyph, new Rect2(Rect.Position.X + (Rect.Size.X - side) / 2, top, side, side), HudInk.Ink);
    }

    /// <inheritdoc />
    public override void PaintOver(HudCanvas canvas)
    {
        if (_shownCount > 0) canvas.Piece(UiKeys.TagPill, DotRect(), HudInk.Danger);
        else if (_dot) canvas.Piece(UiKeys.Dot, new Rect2(Rect.End.X - Hud.Px(9), Rect.Position.Y - Hud.Px(4), Hud.Px(13), Hud.Px(13)), HudInk.Danger);
    }
}

/// <summary>
/// The corner map's frame (T-1046, design D-1045): the frame over the edge of the map the minimap view draws under this canvas, and a dark band along its bottom
/// with the map's name and, on a map with channels, the channel ("Ch 2").
/// </summary>
public sealed class MinimapFramePart : HudPart
{
    private readonly HudText _name, _channel;
    private Rect2 _band;

    /// <summary>A frame.</summary>
    public MinimapFramePart(HudContext hud) : base(hud)
    {
        _name = NewText();
        _channel = NewText();
        _name.Colour = _channel.Colour = HudInk.Cream;
    }

    /// <summary>What the band says (for the scripted runs).</summary>
    public string Words => _channel.Text.Length > 0 ? _name.Text + " " + _channel.Text : _name.Text;

    /// <summary>Where the map itself goes: inside the frame's line.</summary>
    public Rect2 Inner => Rect.Grow(-Hud.Px(2));

    /// <summary>Puts the frame at <paramref name="rect"/>.</summary>
    public void Layout(HudRect rect)
    {
        Rect = HudContext.R(rect);
        _name.Style(Hud.Bold, Hud.FontPx(12));
        _channel.Style(Hud.Bold, Hud.FontPx(12));
        Arrange();
        Hud.Dirty();
    }

    /// <summary>Shows the map's name and the channel's words (empty on a map with no channels).</summary>
    public void Set(string name, string channel)
    {
        var changed = _name.Set(name);
        changed |= _channel.Set(channel);
        if (!changed) return;
        Arrange();
        Hud.Dirty();
    }

    private void Arrange()
    {
        var inset = Hud.Px(3);
        _band = new Rect2(Rect.Position.X + inset, Rect.End.Y - inset - Hud.Px(17), Rect.Size.X - 2 * inset, Hud.Px(17));
        var pad = Hud.Px(5);
        var channelWidth = Mathf.Min(_channel.Natural, _band.Size.X / 2);
        _channel.Place(new Rect2(_band.End.X - pad - channelWidth, _band.Position.Y, channelWidth, _band.Size.Y), HorizontalAlignment.Right);
        _name.Place(new Rect2(_band.Position.X + pad, _band.Position.Y, Mathf.Max(0, _band.Size.X - 2 * pad - channelWidth - (channelWidth > 0 ? Hud.Px(3) : 0)), _band.Size.Y));
    }

    /// <inheritdoc />
    public override void PaintUnder(HudCanvas canvas)
    {
        if (_name.Text.Length > 0) canvas.Piece(UiKeys.TagPill, _band, HudInk.DarkBand);
        canvas.Piece(UiKeys.MinimapFrame, Rect);
    }
}

/// <summary>
/// The target frame and the boss frame (T-1046, design D-1045). The target frame is a chip: the name (with the guild's emblem), the share of HP the server sends
/// as a bar and a percentage. For a monster the bundle marks as a boss the wide dark frame takes its place: a BOSS tag, the name, a tall bar with the percentage
/// (never a number of HP, no marks for phases to come), a stamp for each phase that has begun, the boss's statuses, and its cast bar while it casts. When a phase
/// begins while the player watches, a large stamp lands under the frame for a moment and fades.
/// </summary>
public sealed class TargetFramePart : HudPart
{
    private const int MaxStamps = 3;

    private readonly HudText _name, _percent, _tag, _casting;
    private readonly HudText[] _stamps = new HudText[MaxStamps];
    private readonly HudText _cue;
    private readonly Rect2[] _stampBoxes = new Rect2[MaxStamps];
    private Rect2 _bar, _tagBox, _castBar, _emblemBox, _below;
    private double _scale = 1;
    private bool _short, _boss, _casts;
    private double _hp = -1;
    private int _phase;
    private Texture2D? _emblem;
    private double _castFraction;
    private float _cueAlpha;

    /// <summary>The frames. <see cref="Statuses"/> is the boss's status row inside the frame.</summary>
    public TargetFramePart(HudContext hud) : base(hud)
    {
        _name = NewText();
        _percent = NewText();
        _tag = NewText();
        _tag.Colour = HudInk.White;
        _tag.Set(UiText.BossTag);
        _casting = NewText();
        _casting.Colour = HudInk.Cream;
        _casting.Set(UiText.Casting);
        for (var i = 0; i < MaxStamps; i++)
        {
            _stamps[i] = NewText();
            _stamps[i].Colour = HudInk.StampGold;
            _stamps[i].Visible = false;
        }
        _cue = new HudText(this, true) { Colour = HudInk.StampGold };
        Statuses = new StatusRowPart(hud, null);
    }

    /// <summary>The boss's statuses, inside the frame.</summary>
    public StatusRowPart Statuses { get; }

    /// <summary>True while the wide boss frame shows.</summary>
    public bool Boss => Shown && _boss;

    /// <summary>The name shown, whole (the frame may cut it).</summary>
    public string Name => _name.Text;

    /// <summary>The percentage shown.</summary>
    public string Percent => _percent.Text;

    /// <summary>How many phase stamps show.</summary>
    public int StampCount => BossFrameRules.Stamps(_phase) is var count && _boss ? Math.Min(MaxStamps, count) : 0;

    /// <summary>The words on the last phase stamp, or empty.</summary>
    public string LastStamp => StampCount > 0 ? _stamps[StampCount - 1].Text : string.Empty;

    /// <summary>True while the target's guild emblem shows before its name.</summary>
    public bool EmblemShown => Shown && !_boss && _emblem is not null;

    /// <summary>True while the cue stamp shows.</summary>
    public bool CueShown => _cueAlpha > 0;

    /// <summary>
    /// Puts the frame at <paramref name="rect"/> (the layout already made it the boss's size when <paramref name="boss"/>), drawn at <paramref name="scale"/>;
    /// <paramref name="below"/> is the column under it, where the cue lands.
    /// </summary>
    public void Layout(HudRect rect, HudRect below, double scale, bool boss)
    {
        Rect = HudContext.R(rect);
        _below = HudContext.R(below);
        _scale = scale;
        _short = Hud.Metrics.Short;
        _boss = boss;
        var body = Hud.FontPx(boss ? 14 : 13, scale);
        _name.Style(Hud.Bold, body);
        _percent.Style(Hud.Bold, body);
        _name.Colour = _percent.Colour = boss ? HudInk.Cream : HudInk.Ink;
        _tag.Style(Hud.Bold, Hud.FontPx(12, scale));
        _casting.Style(Hud.Bold, Hud.FontPx(11, scale));
        for (var i = 0; i < MaxStamps; i++) _stamps[i].Style(Hud.Bold, Hud.FontPx(11, scale));
        _cue.Style(Hud.Bold, Hud.FontPx(_short ? 22 : 30, scale));
        Arrange();
        Hud.Dirty();
        Hud.DirtyFast();
    }

    /// <summary>Shows a target: its name, the share of HP the server sent (null: none known), its phase (a boss), and its guild's emblem.</summary>
    public void Set(string name, double? hp, int phase, Texture2D? emblem)
    {
        var changed = _name.Set(name);
        changed |= _percent.Set(hp is { } share ? BossFrameRules.Percent(share) : string.Empty);
        var shown = hp ?? -1;
        if (!changed && Math.Abs(shown - _hp) < 1e-6 && phase == _phase && ReferenceEquals(emblem, _emblem)) return;
        _hp = shown;
        _phase = phase;
        _emblem = emblem;
        Arrange();
        Hud.Dirty();
    }

    /// <summary>The boss's cast: whether it casts now, and how far the cast is, 0 to 1. Called every frame while it casts: only the fast canvas redraws.</summary>
    public void SetCast(bool casting, double fraction)
    {
        if (casting != _casts)
        {
            _casts = casting;
            Arrange();
            Hud.Dirty();
        }
        if (!casting || Math.Abs(fraction - _castFraction) < 0.004) return;
        _castFraction = fraction;
        Hud.DirtyFast();
    }

    /// <summary>The cue stamp: its words and how visible it is, 0 to 1. Called every frame while a cue shows.</summary>
    public void SetCue(string words, float alpha)
    {
        if (Mathf.Abs(alpha - _cueAlpha) < 0.01f && _cue.Text == words) return;
        _cueAlpha = alpha;
        _cue.Set(words);
        Hud.DirtyFast();
    }

    private void Arrange()
    {
        float K(double dp) => Hud.Px(dp, _scale);
        var left = Rect.Position.X + K(10);
        var right = Rect.End.X - K(11);
        var stamps = StampCount;
        _tag.Visible = _boss;
        _casting.Visible = _boss && _casts;
        for (var i = 0; i < MaxStamps; i++) _stamps[i].Visible = i < stamps;
        Statuses.Shown = Shown && _boss;
        if (!_boss)
        {
            var row = K(16);
            var top = Rect.Position.Y + K(5);
            var emblem = _emblem is not null ? row + K(4) : 0;
            _emblemBox = new Rect2(left, top, row, row);
            var percentWidth = Mathf.Min(_percent.Natural, right - left);
            _percent.Place(new Rect2(right - percentWidth, top, percentWidth, row), HorizontalAlignment.Right);
            _name.Place(new Rect2(left + emblem, top, Mathf.Max(0, right - left - emblem - percentWidth - K(6)), row));
            _bar = new Rect2(left, top + row + K(4), right - left, K(12));
            return;
        }
        var head = K(_short ? 18 : 20);
        var y = Rect.Position.Y + K(_short ? 4 : 5);
        var tagWidth = _tag.Natural + K(14);
        _tagBox = new Rect2(left, y + (head - K(16)) / 2, tagWidth, K(16));
        _tag.Place(_tagBox, HorizontalAlignment.Center);
        var percent = Mathf.Min(_percent.Natural, right - left);
        _percent.Place(new Rect2(right - percent, y, percent, head), HorizontalAlignment.Right);
        _name.Place(new Rect2(left + tagWidth + K(6), y, Mathf.Max(0, right - left - tagWidth - percent - K(12)), head));
        _bar = new Rect2(left, y + head + K(_short ? 2 : 3), right - left, K(_short ? 16 : UiSizes.BarBoss.Normal));
        // The last row: a stamp per phase that has begun (the latest ones when there are many), the boss's statuses, and the cast bar.
        var rowTop = _bar.End.Y + K(_short ? 3 : 4);
        var rowHeight = K(_short ? 15 : 17);
        var x = left;
        var first = Math.Max(0, BossFrameRules.Stamps(_phase) - MaxStamps);
        for (var i = 0; i < stamps; i++)
        {
            _stamps[i].Set(BossFrameRules.StampText(first + i + 2));
            var width = _stamps[i].Natural + K(12);
            if (x + width > right)
            {
                _stamps[i].Visible = false;
                _stampBoxes[i] = default;
                continue;
            }
            _stampBoxes[i] = new Rect2(x, rowTop, width, rowHeight);
            _stamps[i].Place(_stampBoxes[i], HorizontalAlignment.Center);
            x += width + K(6);
        }
        var statusWidth = Mathf.Min(Mathf.Max(0, right - x) / 2, K(3 * 22));
        Statuses.Layout(new HudRect(x, rowTop - K(1.5), statusWidth, rowHeight), 26, _scale * 0.55, false);
        x += Statuses.Count > 0 ? Statuses.Count * K(19.5) + K(4) : 0;
        var castingWidth = Mathf.Min(_casting.Natural, Mathf.Max(0, right - x));
        _casting.Place(new Rect2(x, rowTop, castingWidth, rowHeight));
        if (right - x - castingWidth < K(30)) _casting.Visible = false;
        _castBar = new Rect2(x + castingWidth + K(5), rowTop + (rowHeight - K(8)) / 2, Mathf.Max(0, right - x - castingWidth - K(5)), K(8));
    }

    /// <inheritdoc />
    protected override void OnShown(bool shown) => Statuses.Shown = shown && _boss;

    /// <inheritdoc />
    public override void PaintUnder(HudCanvas canvas)
    {
        if (!_boss)
        {
            canvas.Piece(UiKeys.ChipSolid, Rect);
            if (_hp >= 0) canvas.Bar(BarKind.Hp, _bar, _hp, Hud.Px(2, _scale));
            return;
        }
        canvas.Piece(UiKeys.ToastSolid, Rect);
        canvas.Piece(UiKeys.TagPill, _tagBox, HudInk.Danger);
        // On the dark frame a bar has a cream line around its track.
        canvas.Piece(UiKeys.TagPill, _bar.Grow(Hud.Px(1.5, _scale)), HudInk.Cream);
        canvas.Bar(BarKind.Boss, _bar, Math.Max(0, _hp), Hud.Px(_short ? 2 : 3, _scale));
        for (var i = 0; i < MaxStamps; i++)
            if (_stamps[i].Visible) canvas.Piece(UiKeys.Stamp, _stampBoxes[i], HudInk.StampGold);
        if (_casting.Visible)
        {
            canvas.Piece(UiKeys.TagPill, _castBar.Grow(Hud.Px(1, _scale)), HudInk.Cream);
            UiSkin.Current.Draw(canvas, UiKeys.BarTrack, _castBar, null, true);
        }
    }

    /// <inheritdoc />
    public override void PaintIcons(HudCanvas canvas)
    {
        if (!_boss && _emblem is not null) canvas.DrawTextureRect(_emblem, _emblemBox, false);
    }

    /// <inheritdoc />
    public override void PaintFast(HudCanvas canvas)
    {
        if (_boss && _casting.Visible) canvas.Fill(BarKind.Cast, _castBar, _castFraction, Hud.Px(1.5, _scale));
        if (_cueAlpha <= 0 || _cue.Text.Length == 0) return;
        // The cue: a large stamp with its own words, so both fade together. Not tilted: the skin's nine-patches set their own transform.
        float K(double dp) => Hud.Px(dp, _scale);
        var size = new Vector2(Mathf.Min(_cue.Natural + K(40), _below.Size.X), _cue.LineHeight + K(10));
        var box = new Rect2(_below.Position.X + (_below.Size.X - size.X) / 2, _below.Position.Y + K(_short ? 6 : 26), size.X, size.Y);
        canvas.Piece(UiKeys.TagPill, box, new Color(HudInk.Ink.R, HudInk.Ink.G, HudInk.Ink.B, 0.78f * _cueAlpha));
        canvas.Piece(UiKeys.Stamp, box, new Color(HudInk.StampGold.R, HudInk.StampGold.G, HudInk.StampGold.B, _cueAlpha));
        _cue.Colour = new Color(HudInk.StampGold.R, HudInk.StampGold.G, HudInk.StampGold.B, _cueAlpha);
        _cue.Place(box, HorizontalAlignment.Center);
        _cue.Draw(canvas.GetCanvasItem(), false);
    }

    /// <inheritdoc />
    public override void FindProblems(List<string> into) => MustFit(into, "the target frame", _percent);
}

/// <summary>
/// The chat strip's chrome (T-1046, design D-1045): the Chat button's chip with its glyph (a dot when a line is unread), and the plum band behind the last chat
/// lines. The lines and the button's touch target are the chat panel's own controls, placed over these by the HUD.
/// </summary>
public sealed class ChatStripPart : HudPart
{
    private Rect2 _band;
    private bool _bandShown;

    /// <summary>The strip.</summary>
    public ChatStripPart(HudContext hud) : base(hud) { }

    /// <summary>Whether the band shows: while chat lines or a shared message lie on it.</summary>
    public bool BandShown
    {
        get => _bandShown;
        set
        {
            if (_bandShown == value) return;
            _bandShown = value;
            Hud.Dirty();
        }
    }

    /// <summary>Puts the band at <paramref name="band"/>.</summary>
    public void Layout(HudRect band)
    {
        _band = HudContext.R(band);
        Rect = _band;
        Hud.Dirty();
    }

    /// <inheritdoc />
    public override void PaintUnder(HudCanvas canvas)
    {
        if (_bandShown && _band.Size.X > 0) canvas.Piece(UiKeys.TagPill, _band, HudInk.Band);
    }
}
