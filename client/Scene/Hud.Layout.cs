using System.Collections.Generic;
using Game.Client.Core;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.HudParts;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// T-1046: where the HUD's parts go (<see cref="HudLayout"/> decides, this places), and the layout check: nothing outside the safe area, no touch target under
/// the minimum, no number cut, and no part lying over another.
/// </summary>
public sealed partial class Hud
{
    private bool _layoutDirty;
    private int _partyOthers;
    private bool _riskOn, _bossTarget, _hasTarget, _trackKnown, _eventsOn, _mapWanted;

    /// <summary>Lays everything out for given metrics and scale (the scripted run tries many screens this way). Sizes are dp times the scale.</summary>
    public void ApplyMetrics(ScreenMetrics metrics, double scale)
    {
        _metrics = metrics;
        _hasMetrics = true;
        _scale = scale;
        CancelDrag(animate: false);   // T-815: the slots move: a drag under way ends
        CancelRowDrag(animate: false);   // T-816: and a lift from the Skills panel
        var unit = metrics.UnitsPerDp;
        float Dp(double dp) => (float)(dp * scale * unit);
        float Target(double dp) => (float)(TouchTargetRules.TargetDp(metrics.Platform, dp, scale) * unit);

        _kit = KitMetrics.From(metrics, scale);
        _skin.Apply(_root, _kit, Mathf.Max(8, Mathf.RoundToInt(Dp(BodyFontDp))));   // T-1046: the theme's font sizes and every style box follow the scale
        _hud.Apply(_kit);
        _gallery?.ApplyMetrics(_kit);
        UiSkin.ApplyScale(_menu, _kit);
        UiSkin.ApplyScale(_statusSheet, _kit);
        UiSkin.ApplyScale(_logoutConfirm, _kit);
        UiSkin.ApplyScale(_message, _kit);
        UiSkin.ApplyScale(_announcement, _kit);
        _slotFontPx = Mathf.Max(8, Mathf.RoundToInt(Dp(SlotFontDp)));
        _slotFontMinPx = Mathf.Max(7, Mathf.RoundToInt(Dp(SlotFontMinDp)));
        _slotPadPx = Dp(6);
        var safe = metrics.Safe;
        _safe.Position = new Vector2((float)safe.X, (float)safe.Y);
        _safe.Size = new Vector2((float)safe.Width, (float)safe.Height);
        var size = new Vector2((float)safe.Width, (float)safe.Height);

        var margin = Dp(EdgeMarginDp);
        var buttonHeight = Target(ButtonDp);
        _bag?.ApplyMetrics(_kit);   // T-1046: built on the kit
        _statsPanel?.ApplyMetrics(Dp, buttonHeight, size, _theme.DefaultFontSize);
        _wardrobe?.ApplyMetrics(Dp, buttonHeight, size);
        _shopPanel?.ApplyMetrics(_kit);   // T-1046: built on the kit
        _dialoguePanel?.ApplyMetrics(Dp, buttonHeight, size, _theme.DefaultFontSize);
        _skillPanel?.ApplyMetrics(_kit);   // T-1046: built on the kit
        _questPanel?.ApplyMetrics(Dp, buttonHeight, size, _theme.DefaultFontSize);
        _partyPanel?.ApplyMetrics(Dp, buttonHeight, size);
        _supportPanel?.ApplyMetrics(_kit);   // T-1097: built on the kit
        _duoPanel?.ApplyMetrics(Dp, buttonHeight, size);
        _queuePanel?.ApplyMetrics(Dp, buttonHeight, size);
        _warPanel?.ApplyMetrics(Dp, buttonHeight, size);
        _riskPanel?.ApplyMetrics(Dp, buttonHeight, size);
        _channelPanel?.ApplyMetrics(Dp, buttonHeight, size);
        _stallPanel?.ApplyMetrics(Dp, buttonHeight, size);
        _guildPanel?.ApplyMetrics(Dp, buttonHeight, size);
        _guildStoragePanel?.ApplyMetrics(_kit);   // T-1046: built on the kit
        _storagePanel?.ApplyMetrics(_kit);
        _guildRanksPanel?.ApplyMetrics(Dp, buttonHeight, size);
        _tradePanel?.ApplyMetrics(Dp, buttonHeight, size);
        _minimap?.ApplyMetrics(Dp, buttonHeight, size);
        _cornerPlaced = new Rect2(-1, -1, -1, -1);
        _chatPanel?.ApplyMetrics(Dp, buttonHeight, size, _window.Size.Y > 0 ? (float)(metrics.CanvasHeight / _window.Size.Y) : 1f, (float)metrics.CanvasHeight);

        _compactCentre = _kit.Short;
        _autopilot.AddThemeFontSizeOverride("font_size", Mathf.Max(8, Mathf.RoundToInt(Dp(TrackerFontDp))));
        SetIndicator(_indicatorText);
        _autopilotVersion = -1;
        _soundGrid.AddThemeConstantOverride("h_separation", Mathf.RoundToInt(Dp(8)));
        _soundGrid.AddThemeConstantOverride("v_separation", Mathf.RoundToInt(Dp(8)));
        _soundCenter.Position = Vector2.Zero; // inside _safe, which is already at the safe area
        _soundCenter.Size = size;
        foreach (var button in _soundGrid.GetChildren()) ((Control)button).CustomMinimumSize = new Vector2(Dp(140), buttonHeight);
        // T-1064: as tall as its rows, but never taller than the safe area leaves inside the panel's frame: then the rows scroll.
        var soundRows = (_soundGrid.GetChildCount() + _soundGrid.Columns - 1) / _soundGrid.Columns;
        var soundNeed = Mathf.Max(_soundGrid.GetCombinedMinimumSize().Y, soundRows * buttonHeight + Mathf.Max(0, soundRows - 1) * Dp(8));
        var soundFrame = _soundPanel.GetThemeStylebox("panel")?.GetMinimumSize().Y ?? 0;
        _soundScroll.CustomMinimumSize = new Vector2(0, Mathf.Max(buttonHeight, Mathf.Min(soundNeed, (float)safe.Height - 2 * margin - soundFrame)));
        _uiSize.Text = UiText.UiSize(scale);

        // The wrap width of the info panel's text is fixed up front, so its height is right the first time it is laid out.
        _infoTitle.CustomMinimumSize = new Vector2(Dp(InfoWidthDp), 0);
        _infoSubtitle.CustomMinimumSize = new Vector2(Dp(InfoWidthDp), 0);

        var panelRect = _panelCenter;
        panelRect.Position = new Vector2((float)safe.X, (float)safe.Y);
        panelRect.Size = size;
        var panelWidth = Mathf.Min(Dp(PanelWidthDp), (float)safe.Width - 2 * margin);
        _panelBox.CustomMinimumSize = new Vector2(panelWidth, 0);
        _panelBox.AddThemeConstantOverride("separation", Mathf.RoundToInt(Dp(12)));
        _accountPanel?.ApplyMetrics(Dp, buttonHeight, new Rect2((float)safe.X, (float)safe.Y, (float)safe.Width, (float)safe.Height));
        _panelButton.CustomMinimumSize = new Vector2(0, Target(56));

        _info.Visible = false;
        _hotbarVersion = -1;
        Relayout();
    }

    /// <summary>The layout last made (for the scripted runs' lines).</summary>
    public HudLayoutResult Layout => _layout;

    /// <summary>
    /// Places every part for the current screen and for what there is to show now (a party, a risk mode, a boss, a daily track, the corner map). Called on a
    /// layout and when one of those changes: never on a frame with no news.
    /// </summary>
    private void Relayout()
    {
        _layoutDirty = false;
        if (!_hasMetrics) return;
        var input = HudLayoutInput.For(_metrics, _scale, _arc.Slots.Count, _hotbarModel?.PageCount ?? 1);   // T-1082: the page button with more than one page
        input.MinimapMinDp = _config.MinimapCornerMinDp;
        input.Minimap = _mapWanted;
        input.PartyOthers = _partyOthers;
        input.Risk = _riskOn;
        input.Boss = _bossTarget;
        input.Dtr = _trackKnown;
        input.Events = _eventsOn;
        input.Stick = StickOn;   // T-1064
        input.StickRadiusDp = _config.JoystickRadiusDp;
        input.Mirrored = StickRight;
        _layoutInput = input;
        var layout = _layout = HudLayout.Compute(input);
        var isShort = _kit.Short;

        _card.Layout(layout.IdCard, layout.CardScale);
        _statuses.Layout(layout.StatusRow, UiSizes.StatusIcon.For(isShort), _scale, true);
        _riskChip.Layout(layout.Risk);
        _party.Layout(layout.Party, layout.PartyMode);
        _tracker.Layout(layout.Tracker, layout.Merged);
        _dtr.Layout(layout.Dtr);
        _target.Layout(layout.Target, layout.Below, layout.CardScale, _bossTarget);
        _eventChip.Layout(layout.EventChip);
        _mapFrame.Layout(layout.Minimap);
        _menuButton.Layout(layout.Menu);
        _bagButton.Layout(layout.Bag);
        _chatButton?.Layout(layout.ChatButton);
        _strip.Layout(layout.ChatBand);
        _arc.Layout(layout.Arc);
        _stick.Layout(layout.Stick, layout.StickRest, layout.StickRadius);   // T-1064
        var band = HudContext.R(layout.ChatBand).Grow(-_hud.Px(3));
        _chatPanel?.PlaceStrip(HudContext.R(layout.ChatButton), new Rect2(band.Position.X + _hud.Px(5), band.Position.Y, Mathf.Max(0, band.Size.X - _hud.Px(10)), band.Size.Y));
        if (_portraitView is not null)
        {
            _portraitView.Frame.Position = _card.Portrait.Position;
            _portraitView.Frame.Size = _card.Portrait.Size;
        }
        // The corner map inside its frame (T-812): the minimap view draws the map and takes the tap; the frame and the name band are painted over it.
        Rect2? corner = layout.Minimap.IsEmpty ? null : _mapFrame.Inner;
        if (_minimap is not null && corner != _cornerPlaced)
        {
            _cornerPlaced = corner;
            _minimap.PlaceCorner(corner);
            _onCornerMap = corner is not null ? _minimap.CornerShows : null;
        }
        PlaceBelow();
        PlaceMessage();
        ApplyShown();
        _hud.Static.Resort();
        _hud.Fast.Resort();
        // Every part fills itself again: its room may have changed.
        _statusVersion = -1;
        _eventVersion = -1;
        _partyVersion = -1;
        _questVersion = -1;
        _trackVersion = -1;
        _riskVersion = -1;
        _hotbarVersion = -1;
        _shownTarget = -2;
        _cardKey = -1;
        _mapShown = null;
        _hud.Dirty();
        _hud.DirtyFast();
    }

    /// <summary>Which parts show: all of them only while playing (or while the layout check's samples are on).</summary>
    private void ApplyShown()
    {
        var play = _online || _samples != HudSampleState.None;
        var layout = _layout;
        _card.Shown = play;
        _statuses.Shown = play && _statusCount > 0;
        _riskChip.Shown = play && !layout.Risk.IsEmpty && layout.RiskPlace is RiskPlace.LeftColumn or RiskPlace.UnderMap;
        _party.Shown = play && layout.PartyMode != PartyBlockMode.None;
        _tracker.Shown = play && (_questPanel is not null || _samples != HudSampleState.None);
        _dtr.Shown = play && !layout.Dtr.IsEmpty && _trackKnown;
        _target.Shown = play && _hasTarget;
        _eventChip.Shown = play && !layout.EventChip.IsEmpty && _eventsOn;
        _mapFrame.Shown = play && !layout.Minimap.IsEmpty;
        _menuButton.Shown = play;
        _bagButton.Shown = play;
        if (_chatButton is not null) _chatButton.Shown = play;
        _strip.Shown = play;
        _arc.Shown = play && _arc.Slots.Count > 0;
        _stick.Shown = play && !layout.Stick.IsEmpty;   // T-1064
    }

    /// <summary>
    /// The column under the target frame: the reconnect banner, the autopilot indicator and (where the message line is not shared) staff's announcement, one under
    /// the other, each as wide as the column at most.
    /// </summary>
    private void PlaceBelow()
    {
        var below = HudContext.R(_layout.Below);
        var gap = _hud.Px(6);
        var y = below.Position.Y;
        if (_banner.Visible)
        {
            // On a short screen the column is one touch target high: the banner keeps to the lines that fit it.
            var line = _banner.GetThemeFont("font").GetHeight(_banner.GetThemeFontSize("font_size"));
            _banner.MaxLinesVisible = _kit.Short ? Math.Max(1, (int)(below.Size.Y / Math.Max(1, line))) : 4;
            _banner.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            _banner.CustomMinimumSize = Vector2.Zero;
            _banner.Position = new Vector2(below.Position.X, y);
            _banner.Size = new Vector2(below.Size.X, 0);
            _banner.Size = new Vector2(below.Size.X, _banner.GetMinimumSize().Y);
            y += _banner.Size.Y + gap;
        }
        var height = _compactCentre ? (float)(TouchTargetRules.MinTarget(_metrics.Platform) * _metrics.UnitsPerDp) : (float)_kit.Target(ButtonDp);
        var width = Mathf.Min(below.Size.X, _hud.Px(AutopilotMaxWidthDp));
        _autopilot.CustomMinimumSize = new Vector2(width, height);
        _autopilot.Position = new Vector2(below.Position.X + (below.Size.X - width) / 2, y);
        _autopilot.Size = new Vector2(width, height);
        if (_autopilot.Visible) y += height + gap;
        // By its offsets, with no height of its own: it is always as tall as its words need at this width, and no taller once they need less.
        _announcement.CustomMinimumSize = new Vector2(below.Size.X, 0);
        _announcement.OffsetLeft = below.Position.X;
        _announcement.OffsetRight = below.End.X;
        _announcement.OffsetTop = _announcement.OffsetBottom = y;
    }

    /// <summary>
    /// The message line (T-1046): one line in the server's words, above the chat strip; where the layout shares it (<see cref="HudLayoutResult.SharedLine"/>) it
    /// lies on the chat band, and the chat lines wait while it shows. It hugs its words up to its room, wraps beyond, and grows upwards.
    /// </summary>
    private void PlaceMessage()
    {
        var room = HudContext.R(_layout.Message);
        var label = _message.Label;
        var natural = label.GetThemeFont("font").GetStringSize(label.Text, HorizontalAlignment.Left, -1, label.GetThemeFontSize("font_size")).X + _hud.Px(62);
        var width = _layout.SharedLine ? room.Size.X : Mathf.Min(room.Size.X, natural);
        // Where the line is shared it keeps to the band's height: as many lines as fit it, then an ellipsis. On its own it may take three.
        var line = label.GetThemeFont("font").GetHeight(label.GetThemeFontSize("font_size"));
        label.MaxLinesVisible = _layout.SharedLine ? Math.Max(1, (int)((room.Size.Y - _hud.Px(12)) / Math.Max(1, line))) : 3;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _message.GrowVertical = Control.GrowDirection.Begin;
        _message.CustomMinimumSize = new Vector2(width, 0);
        _message.OffsetLeft = room.Position.X + (room.Size.X - width) / 2;
        _message.OffsetRight = _message.OffsetLeft + width;
        _message.OffsetTop = _message.OffsetBottom = room.End.Y;
    }

    /// <summary>Shows a line on the message line, or (empty) clears it.</summary>
    private void SetMessage(MessageKind kind, string text)
    {
        if (text == _messageShown && (_message.Kind == kind || text.Length == 0)) return;
        _messageShown = text;
        _message.Visible = text.Length > 0;
        if (text.Length == 0) return;
        _message.Set(kind, text);
        PlaceMessage();
    }

    /// <summary>
    /// What does not fit: controls that stick out of the safe area, or are smaller than the text or children inside them need, touch targets under the
    /// platform's minimum, a number that is cut, and (T-1046) a part of the HUD lying over another. Empty when all is well. Call it a frame after a layout, so
    /// the containers have sorted themselves.
    /// </summary>
    public List<string> FindProblems()
    {
        var problems = new List<string>();
        var safe = _metrics.Safe;
        var area = new Rect2((float)safe.X - 0.6f, (float)safe.Y - 0.6f, (float)safe.Width + 1.2f, (float)safe.Height + 1.2f);
        var minimum = TouchTargetRules.MinTarget(_metrics.Platform) * _metrics.UnitsPerDp - 0.6;
        foreach (var node in Walk(_root))
        {
            if (node is not Control control || !control.IsVisibleInTree() || control == _root || control == _safe || control == _panel || control == _panelCenter) continue;
            var rect = control.GetGlobalRect();
            var name = $"{control.GetType().Name}\"{(control as Label)?.Text ?? (control as Button)?.Text ?? string.Empty}\"";
            // Inside a scroll container a control may be scrolled out of sight: the container clips it (and is checked itself), so only its sizes count.
            if (!area.Encloses(rect) && !InScroll(control)) problems.Add($"{name} {Describe(rect)} is outside the safe area {Describe(area)}");
            var wanted = control.GetCombinedMinimumSize();
            if (rect.Size.X + 0.6f < wanted.X || rect.Size.Y + 0.6f < wanted.Y) problems.Add($"{name} {Describe(rect)} is smaller than the {wanted} it needs");
            if (control is Button or LineEdit && (rect.Size.X < minimum || rect.Size.Y < minimum))
                problems.Add($"{name} is {rect.Size.X / _metrics.UnitsPerDp:0}x{rect.Size.Y / _metrics.UnitsPerDp:0} dp, under the {TouchTargetRules.MinTarget(_metrics.Platform):0} minimum");
        }
        foreach (var part in Parts()) part.FindProblems(problems);
        _skillPanel?.FindProblems(problems);
        _shopPanel?.FindProblems(problems);   // T-1046: the painted parts of the panels say what they could not fit
        _bag?.FindProblems(problems);
        _storagePanel?.FindProblems(problems);
        _guildStoragePanel?.FindProblems(problems);
        if (!_layout.Fits) problems.Add("the HUD's parts have no room on this screen");
        problems.AddRange(PartOverlaps(null));
        return problems;
    }

    private IEnumerable<HudPart> Parts()
    {
        yield return _card;
        yield return _statuses;
        yield return _riskChip;
        yield return _party;
        yield return _tracker;
        yield return _dtr;
        yield return _target;
        yield return _eventChip;
        yield return _mapFrame;
        yield return _menuButton;
        yield return _bagButton;
        yield return _arc;
    }

    /// <summary>Every part and line of the HUD that shows now, with a name and its rectangle on the canvas. <c>Group</c> marks what may meet: the arc's own circles.</summary>
    private List<(string Name, Rect2 Rect, int Group)> ShownRects()
    {
        var found = new List<(string, Rect2, int)>();
        var origin = _safe.GlobalPosition;
        void Part(string name, HudPart part, int group = 0)
        {
            if (part.Shown && part.Rect.Size.X > 0 && part.Rect.Size.Y > 0) found.Add((name, new Rect2(part.Rect.Position + origin, part.Rect.Size), group));
        }
        void Node(string name, Control control)
        {
            if (control.IsVisibleInTree()) found.Add((name, control.GetGlobalRect(), 0));
        }
        Part(TrackerName, _tracker);
        Part("the ID card", _card);
        Part("the status row", _statuses);
        Part("the risk chip", _riskChip);
        Part("the party block", _party);
        Part("the daily track", _dtr);
        Part("the target frame", _target);
        Part("the event chip", _eventChip);
        Part(MinimapName, _mapFrame);
        Part("the Menu button", _menuButton);
        Part("the Bag button", _bagButton);
        if (_chatButton is not null) Part(ChatName, _chatButton);
        Part("the stick zone", _stick);   // T-1064: kept clear for the thumb
        if (_arc.Shown)
        {
            found.Add(("the Attack button", new Rect2(HudContext.R(_layout.Arc.Attack).Position + origin, HudContext.R(_layout.Arc.Attack).Size), 1));
            for (var i = 0; i < _layout.Arc.Slots.Length; i++)
            {
                var reach = HudContext.R(_layout.Arc.Reach(i));
                found.Add(("skill slot " + (i + 1), new Rect2(reach.Position + origin, reach.Size), 1));
            }
            // T-1082: the page button is a square: checked against the slots' squares too, not only their middles.
            if (!_layout.Arc.Page.IsEmpty) found.Add(("the page button", new Rect2(HudContext.R(_layout.Arc.Page).Position + origin, HudContext.R(_layout.Arc.Page).Size), 0));
        }
        if (_chatPanel is { RecentShown: true } && _strip.Shown) found.Add((ChatName + " lines", new Rect2(_strip.Rect.Position + origin, _strip.Rect.Size), 0));
        Node("the reconnect banner", _banner);
        Node(AutopilotName, _autopilot);
        Node("the announcement", _announcement);
        Node("the message line", _message);
        return found;
    }

    private const string TrackerName = "the tracker";
    private const string ChatName = "the chat strip";
    private const string AutopilotName = "the autopilot indicator";
    private const string MinimapName = "the corner map";

    /// <summary>
    /// Every pair of the HUD's parts that lie over each other now, as words; with <paramref name="subject"/>, only the pairs that name it. The layout check wants
    /// none: the tracker must not lie over the party block, the arc, the Bag and Menu buttons or the target frame, and so for every other part.
    /// </summary>
    private List<string> PartOverlaps(string? subject)
    {
        var found = new List<string>();
        var rects = ShownRects();
        for (var i = 0; i < rects.Count; i++)
            for (var j = i + 1; j < rects.Count; j++)
            {
                if (rects[i].Group != 0 && rects[i].Group == rects[j].Group) continue;
                if (subject is not null && !rects[i].Name.StartsWith(subject, StringComparison.Ordinal) && !rects[j].Name.StartsWith(subject, StringComparison.Ordinal)) continue;
                if (rects[i].Rect.Grow(-0.6f).Intersects(rects[j].Rect))
                    found.Add($"{rects[i].Name} {Describe(rects[i].Rect)} lies over {rects[j].Name} {Describe(rects[j].Rect)}");
            }
        return found;
    }

    /// <summary>What the quest tracker (T-406) lies over now: the party block, the arc, the Bag and Menu buttons, the target frame, any other part. The layout check wants none.</summary>
    public List<string> TrackerOverlaps() => PartOverlaps(TrackerName);

    /// <summary>What the chat strip (T-901: its button and its last lines) lies over now. The layout check wants none.</summary>
    public List<string> ChatStripOverlaps() => PartOverlaps(ChatName);

    /// <summary>What the autopilot indicator (T-605) lies over now. The layout check wants none. Empty while the indicator is hidden.</summary>
    public List<string> AutopilotOverlaps() => PartOverlaps(AutopilotName);

    /// <summary>What the corner map (T-812) lies over now. The layout check wants none. Empty while the corner map is hidden.</summary>
    public List<string> MinimapOverlaps() => PartOverlaps(MinimapName);

    /// <summary>
    /// The live events' marks (T-1015) that found no room: a mark that the status row cannot draw. The layout check wants none. Where the events have their chip
    /// under the corner map, the chip names them.
    /// </summary>
    public List<string> EventOverlaps()
    {
        var found = new List<string>();
        if (_marksWanted > _statuses.Fit) found.Add($"{_marksWanted} event marks and the status row has room for {_statuses.Fit}");
        return found;
    }
}
