using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
using Game.Client.Core.Ui;
using Game.Client.Core.Ui.Kit;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The support sheet (T-1097, ARCHITECTURE §7.4 "Support mode", §6.4.4), built on the component kit (T-1046): a <see cref="PanelFrame"/> titled Support, opened by a party member's
/// Follow in the party panel. One scrolling column: what the run does now for that member (the server's word) or what Follow will do; the heal share (a tap goes to the next
/// choice; "default" is the server's) and assist on or off with a line on what it does; the skill bar's skills as switches with their state in words; then one primary action, Follow (name) or
/// Stop following. An option changed while it runs goes to the server at once. The client only sends start, stop and options (CLAUDE.md rule 1): whom to heal, when to buff, where to
/// walk and whether a share or a member is allowed are the server's. Words come from <see cref="UiText"/>. It redraws only when the autopilot, the skill bar or the party changed.
/// </summary>
public sealed class SupportPanel
{
    private readonly ClientSession _session;
    private readonly DisplayBundle? _bundle;
    private readonly List<Control> _interactive;
    private readonly Action _tap;

    private readonly PanelFrame _frame = new(UiText.SupportTitle, UiKeys.Glyphs.Heal) { Visible = false };
    private readonly VBoxContainer _body = Kit.Kit.Column();
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _column = Kit.Kit.Column();
    private readonly Label _status = Kit.Kit.Text(KitStyle.BodyBold, wrap: true);
    private readonly SectionHeading _skillsHeading = new(UiText.SupportSkillsHeading);
    private readonly VBoxContainer _skills = Kit.Kit.Column();   // one switch a line, the whole width: a long skill name is cut with an ellipsis, never wrapped letter by letter
    private readonly Label _noSkills = Kit.Kit.Text(KitStyle.Muted, UiText.SupportNoSkills, wrap: true);
    private readonly HFlowContainer _options = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly KitButton _heal = new(UiText.SupportHealBelow(null), ButtonKind.Secondary, ButtonSize.Normal, UiKeys.Glyphs.Heal);
    private readonly KitButton _assist = new(UiText.SupportAssist(false), ButtonKind.Secondary, ButtonSize.Normal, UiKeys.Glyphs.Hit);
    private readonly Label _assistHint = Kit.Kit.Text(KitStyle.Caption, UiText.SupportAssistHint, wrap: true);
    private readonly KitButton _go = new(UiText.SupportStart(string.Empty), ButtonKind.Primary, ButtonSize.Normal, UiKeys.Glyphs.Party);
    private readonly List<KitButton> _skillButtons = new();
    private readonly List<string> _skillIds = new();
    private KitMetrics _metrics = KitMetrics.Default;
    private long _leader;
    private string _leaderName = string.Empty;
    private int _shownAutopilot = -1, _shownBar = -1, _shownParty = -1;
    private bool _samples;

    /// <summary>Builds the sheet (closed) into <paramref name="safe"/>.</summary>
    public SupportPanel(Control safe, ClientSession session, DisplayBundle? bundle, List<Control> interactive, Action tap)
    {
        _session = session;
        _bundle = bundle;
        _interactive = interactive;
        _tap = tap;

        safe.AddChild(_frame);
        _frame.Body.AddChild(_body);
        _body.AddChild(_scroll);
        _column.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _scroll.AddChild(_column);
        _column.AddChild(_status);
        _options.AddChild(_heal);
        _options.AddChild(_assist);
        _column.AddChild(_options);   // the two settings first, in view without scrolling; the skill switches under them
        _column.AddChild(_assistHint);
        _column.AddChild(_skillsHeading);
        _column.AddChild(_skills);
        _column.AddChild(_noSkills);
        _go.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _body.AddChild(_go);   // pinned under the scrolling column: the one main action never scrolls away

        _frame.CloseRequested += () =>
        {
            _tap();
            if (_samples) ClearSamples();
            else SetOpen(false);
        };
        _heal.Pressed += () =>
        {
            _tap();
            _session.Autopilot.CycleHealBelow();
            _session.UpdateSupport();
        };
        _assist.Pressed += () =>
        {
            _tap();
            _session.Autopilot.ToggleAssist();
            _session.UpdateSupport();
        };
        _go.Pressed += () =>
        {
            _tap();
            if (_session.Autopilot.Following(_leader)) _session.StopAutopilot();
            else _session.StartSupport(_leader);
        };
        foreach (var control in new Control[] { _frame.Surface, _frame.CloseButton, _heal, _assist, _go }) _interactive.Add(control);
    }

    /// <summary>True while the sheet is open.</summary>
    public bool Open => _frame.Visible;

    /// <summary>Close (for the scripted runs and the layout check).</summary>
    public Button CloseButton => _frame.CloseButton;

    /// <summary>The main action: Follow (name) or Stop following.</summary>
    public Button GoButton => _go;

    /// <summary>The heal share's button.</summary>
    public Button HealButton => _heal;

    /// <summary>The assist switch.</summary>
    public Button AssistButton => _assist;

    /// <summary>The member the sheet is about (0: none).</summary>
    public long Leader => _leader;

    /// <summary>The sheet's words as drawn (for the scripted run).</summary>
    public string Text => string.Join(" | ", new[] { _status.Text }.Concat(_skillButtons.Where(b => b.Visible).Select(b => b.Text)).Append(_heal.Text).Append(_assist.Text).Append(_go.Text));

    /// <summary>Opens the sheet for the party member <paramref name="leader"/> (the party panel's Follow).</summary>
    public void ShowFor(long leader, string name)
    {
        _leader = leader;
        _leaderName = name;
        _shownAutopilot = -1;
        SetOpen(true);
    }

    /// <summary>Opens or closes the sheet.</summary>
    public void SetOpen(bool open)
    {
        if (open == _frame.Visible) return;
        _frame.Visible = open;
        _shownAutopilot = -1;
        if (open) Redraw();
    }

    /// <summary>Lays the sheet out for the HUD's kit metrics.</summary>
    public void ApplyMetrics(KitMetrics metrics)
    {
        _metrics = metrics;
        int Px(double dp) => Mathf.RoundToInt((float)metrics.Px(dp));
        _body.AddThemeConstantOverride("separation", Px(metrics.Short ? 4 : 8));
        _column.AddThemeConstantOverride("separation", Px(metrics.Short ? 4 : 8));
        _skills.AddThemeConstantOverride("separation", Px(6));
        _options.AddThemeConstantOverride("h_separation", Px(8));
        _options.AddThemeConstantOverride("v_separation", Px(6));
        UiSkin.ApplyScale(_frame, metrics);
        _frame.Fit(metrics, Vector2.Zero);
        _shownAutopilot = -1;
    }

    /// <summary>Redraws when something it shows changed; closes off line and when the member it is about left the party.</summary>
    public void Refresh(ConnectionPhase phase)
    {
        if (_samples || !Open) return;
        if (phase != ConnectionPhase.Online || !_session.Party.IsMember(_leader))
        {
            SetOpen(false);
            return;
        }
        if (_shownAutopilot == _session.Autopilot.Version && _shownBar == _session.Skills.BarVersion && _shownParty == _session.Party.Version) return;
        Redraw();
    }

    /// <summary>Fills the sheet with its longest words (the layout check): the longest name, a full skill bar of the longest skill names, all switched on, and a run going.</summary>
    public void ShowSamples(string longName)
    {
        _samples = true;
        _leaderName = longName;
        _frame.Visible = true;
        var name = longName + " of the Far Northern Reaches";
        var skills = new List<(string Id, string Name, bool On)>();
        for (var i = 0; i < _session.Hotbar.PageSize; i++) skills.Add(("sample." + i, name, i % 2 == 0));
        Draw(UiText.SupportStatus(longName, true, Game.Shared.Vocabulary.AutopilotActivities.Following), skills, AutopilotChoiceLongest(), true, UiText.SupportStop);
    }

    /// <summary>Ends <see cref="ShowSamples"/>.</summary>
    public void ClearSamples()
    {
        _samples = false;
        _frame.Visible = false;
        _shownAutopilot = -1;
    }

    private static int? AutopilotChoiceLongest() =>
        Game.Client.Core.Autopilot.AutopilotModel.HealBelowChoices.OrderByDescending(c => UiText.SupportHealBelow(c).Length).First();

    private void Redraw()
    {
        if (!_frame.Visible) return;
        var autopilot = _session.Autopilot;
        _shownAutopilot = autopilot.Version;
        _shownBar = _session.Skills.BarVersion;
        _shownParty = _session.Party.Version;
        var following = autopilot.Following(_leader);
        var skills = new List<(string Id, string Name, bool On)>();
        for (var i = 0; i < _session.Hotbar.PageSize; i++)
            if (_session.Skills.SkillAt(i) is { } id && !skills.Any(s => s.Id == id)) skills.Add((id, _bundle?.Skill(id)?.Name ?? id, autopilot.SupportUses(id)));
        Draw(UiText.SupportStatus(_leaderName, following, autopilot.Doing), skills, autopilot.SupportHealBelow, autopilot.SupportAssist,
            following ? UiText.SupportStop : UiText.SupportStart(_leaderName));
    }

    private void Draw(string status, IReadOnlyList<(string Id, string Name, bool On)> skills, int? healBelow, bool assist, string go)
    {
        if (_status.Text != status) _status.Text = status;
        while (_skillButtons.Count < skills.Count)
        {
            var at = _skillButtons.Count;
            var button = new KitButton(string.Empty, ButtonKind.Secondary, ButtonSize.Normal)
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Alignment = HorizontalAlignment.Left, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            };
            button.Pressed += () =>
            {
                _tap();
                if (_samples || at >= _skillIds.Count) return;
                _session.Autopilot.ToggleSupportSkill(_skillIds[at]);
                _session.UpdateSupport();
            };
            UiSkin.ApplyScale(button, _metrics);
            _skills.AddChild(button);
            _skillButtons.Add(button);
            _interactive.Add(button);
        }
        _skillIds.Clear();
        for (var i = 0; i < _skillButtons.Count; i++)
        {
            var button = _skillButtons[i];
            button.Visible = i < skills.Count;
            if (i >= skills.Count) continue;
            var (id, name, on) = skills[i];
            _skillIds.Add(id);
            button.SetWords(UiText.SupportSkill(name, on));
            button.Glyph = on ? UiKeys.Glyphs.Check : UiKeys.Glyphs.X;   // the state is in the words and the glyph, never in colour alone
        }
        _noSkills.Visible = skills.Count == 0;
        _heal.SetWords(UiText.SupportHealBelow(healBelow));
        _assist.SetWords(UiText.SupportAssist(assist));
        _assist.Glyph = assist ? UiKeys.Glyphs.Check : UiKeys.Glyphs.Hit;
        _go.SetWords(go);
        _go.Kind = go == UiText.SupportStop ? ButtonKind.Secondary : ButtonKind.Primary;
    }
}
