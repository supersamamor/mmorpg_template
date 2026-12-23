using Game.Client.Core;
using Game.Client.Core.Bundle;
using Game.Client.Core.Duo;
using Game.Client.Core.Net;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Game.Client.Scene.Kit;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The duo bond on the phone HUD (T-1019, ARCHITECTURE §7.4 and §6.16). Two parts:
/// <list type="bullet">
/// <item><b>The panel</b>, opened from the party panel's Duo button (the HUD's columns and the chat panel's row have no room for another button): a heading with the
/// three pages and Close, and one scroll area. <b>Bond</b>: the partner with the bond's level and where it is, the affinity as a bar and as words, today's points
/// and the check-in, Check in and Break Bond (which asks once before it sends), and a row per unlock whose button says its state in a word (Go, Revive, Locked,
/// or the time left). Without a bond: what to do, the wait after a broken bond, and a name field with Ask. <b>Card</b>: one button per field that moves to the next
/// choice at a tap (playstyle, shift, voice chat), Looking for Duo as a switch that says On or Off, the department tags as toggles with a text mark, and Save.
/// <b>Find</b>: a page of the characters looking for a duo, each with its card in one line and Ask, and Back / More.</item>
/// <item><b>The ask prompt</b>: who asks and the seconds left, Team up and No, at the top of the safe area while an ask waits; it comes up by itself (below a party
/// invite's prompt when both wait).</item>
/// </list>
/// Nothing here is typed but a name to ask: a card is choices from the server's lists. Never colour alone: every state is a word or a text mark. The client decides
/// nothing: a button only sends an intent, and the panel redraws when the book's version moves (and once a second while a cooldown counts down).
/// Words come from <see cref="UiText"/>.
/// </summary>
public sealed class DuoPanel
{
    private const double PanelMaxWidthDp = 460;
    private const double TagWidthDp = 124;
    private const int UnlockRows = 3;

    /// <summary>The panel's pages.</summary>
    public enum Page
    {
        /// <summary>The bond.</summary>
        Bond,

        /// <summary>The own card.</summary>
        Card,

        /// <summary>The discover list.</summary>
        Find,
    }

    private readonly ClientSession _session;
    private readonly DisplayBundle? _bundle;
    private readonly DuoBook _duo;
    private readonly List<Control> _interactive;
    private readonly Action _tap;

    private readonly Control _area = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly PanelContainer _panel = new() { MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly StyleBoxFlat _panelStyle = UiSkin.PaperBox();
    private readonly VBoxContainer _box = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly HBoxContainer _head = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _title = new() { Text = UiText.Duo, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
    private readonly Button _bondTab = new() { Text = UiText.DuoBondPage, ToggleMode = true };
    private readonly Button _cardTab = new() { Text = UiText.DuoCardPage, ToggleMode = true };
    private readonly Button _findTab = new() { Text = UiText.DuoFindPage, ToggleMode = true };
    private readonly Button _close = new() { Text = UiText.Close };
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _pages = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };

    // the bond page
    private readonly VBoxContainer _bondPage = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _partner = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, TextDirection = Control.TextDirection.Ltr };
    private readonly ProgressBar _bar = new() { MinValue = 0, MaxValue = 100, ShowPercentage = false, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _numbers = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };   // affinity and today in one label: a label is a draw call
    private readonly HBoxContainer _actions = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Button _checkIn = new() { Text = UiText.DuoCheckIn, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Button _break = new() { Text = UiText.DuoBreak, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _confirm = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly Label _confirmText = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly HBoxContainer _confirmRow = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Button _breakYes = new() { Text = UiText.DuoBreakYes, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Button _breakNo = new() { Text = UiText.DuoBreakNo, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly List<UnlockRow> _unlocks = new();
    private readonly Label _rebond = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly HBoxContainer _askRow = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly LineEdit _name = new() { PlaceholderText = UiText.DuoNameHint, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MaxLength = Game.Shared.Accounts.CharacterNameRules.LongestAllowed };
    private readonly Button _ask = new() { Text = UiText.DuoAsk };

    // the card page
    private readonly VBoxContainer _cardPage = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly Button _playstyle = Field();
    private readonly Button _shift = Field();
    private readonly Button _voice = Field();
    private readonly Button _looking = Field();
    private readonly Label _tagsTitle = new() { ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
    private readonly HFlowContainer _tagFlow = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly List<(Button Button, string Id)> _tags = new();
    private readonly Button _save = new() { Text = UiText.DuoSave };

    // the find page
    private readonly VBoxContainer _findPage = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly Label _listTitle = new() { ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
    private readonly Label _listEmpty = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly List<ListRow> _rows = new();
    private readonly VBoxContainer _listRows = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly HBoxContainer _pager = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Button _previous = new() { Text = UiText.DuoPrevious, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Button _next = new() { Text = UiText.DuoNext, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };

    // the ask prompt
    private readonly PanelContainer _prompt = new() { MouseFilter = Control.MouseFilterEnum.Stop, Visible = false };
    private readonly StyleBoxFlat _promptStyle = UiSkin.CreamBox();
    private readonly HBoxContainer _promptRow = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _promptText = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Button _accept = new() { Text = UiText.DuoAccept };
    private readonly Button _decline = new() { Text = UiText.DuoDecline };

    private Page _page = Page.Bond;
    private int _shownVersion = -1;
    private int _promptSecond = -1;
    private long _shownSecond = -1;
    private bool _confirming;
    private Func<double, float> _dp = dp => (float)dp;
    private float _target = 48;
    private Vector2 _safeSize;
    private float _promptTop;
    private bool _samples;

    /// <summary>Builds the panel (closed) and the prompt (hidden) into <paramref name="safe"/>.</summary>
    public DuoPanel(Control safe, ClientSession session, DisplayBundle? bundle, List<Control> interactive, Action tap)
    {
        _session = session;
        _bundle = bundle;
        _duo = session.Duo;
        _interactive = interactive;
        _tap = tap;

        safe.AddChild(_area);
        _area.AddChild(_panel);
        _panel.AddThemeStyleboxOverride("panel", _panelStyle);
        UiSkin.OnPaper(_panel);   // T-1046: ink text on paper
        _panel.AddChild(_box);
        foreach (var control in new Control[] { _title, _bondTab, _cardTab, _findTab, _close }) _head.AddChild(control);
        _box.AddChild(_head);
        _scroll.AddChild(_pages);
        _box.AddChild(_scroll);

        _bar.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = new Color(0.95f, 0.75f, 0.3f) });
        _bar.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.5f) });
        _actions.AddChild(_checkIn);
        _actions.AddChild(_break);
        _confirm.AddChild(_confirmText);
        _confirmRow.AddChild(_breakYes);
        _confirmRow.AddChild(_breakNo);
        _confirm.AddChild(_confirmRow);
        _askRow.AddChild(_name);
        _askRow.AddChild(_ask);
        foreach (var control in new Control[] { _partner, _bar, _numbers, _actions, _confirm }) _bondPage.AddChild(control);
        for (var i = 0; i < UnlockRows; i++)
        {
            var row = new UnlockRow();
            var index = i;
            row.Action.Pressed += () => { _tap(); Use(index); };
            _bondPage.AddChild(row.Root);
            _unlocks.Add(row);
            interactive.Add(row.Action);
        }
        _bondPage.AddChild(_rebond);
        _bondPage.AddChild(_askRow);
        _pages.AddChild(_bondPage);

        foreach (var control in new Control[] { _playstyle, _shift, _voice, _looking, _tagsTitle, _tagFlow, _save }) _cardPage.AddChild(control);
        _pages.AddChild(_cardPage);

        _pager.AddChild(_previous);
        _pager.AddChild(_next);
        foreach (var control in new Control[] { _listTitle, _listEmpty, _listRows, _pager }) _findPage.AddChild(control);
        _pages.AddChild(_findPage);

        safe.AddChild(_prompt);
        _prompt.AddThemeStyleboxOverride("panel", _promptStyle);
        UiSkin.OnPaper(_prompt);   // T-1046: ink text on paper
        _prompt.AddChild(_promptRow);
        _promptRow.AddChild(_promptText);
        _promptRow.AddChild(_accept);
        _promptRow.AddChild(_decline);

        _close.Pressed += () => { _tap(); SetOpen(false); };
        _bondTab.Pressed += () => { _tap(); Show(Page.Bond); };
        _cardTab.Pressed += () => { _tap(); Show(Page.Card); };
        _findTab.Pressed += () => { _tap(); Show(Page.Find); };
        _checkIn.Pressed += () => { _tap(); _session.CheckInDuo(); };
        _break.Pressed += () => { _tap(); Confirm(true); };
        _breakNo.Pressed += () => { _tap(); Confirm(false); };
        _breakYes.Pressed += () =>
        {
            _tap();
            Confirm(false);
            _session.BreakDuo();
        };
        _ask.Pressed += () => { _tap(); AskTyped(); };
        _name.TextSubmitted += _ => AskTyped();
        _playstyle.Pressed += () => { _tap(); _duo.NextPlaystyle(); };
        _shift.Pressed += () => { _tap(); _duo.NextShift(); };
        _voice.Pressed += () => { _tap(); _duo.NextVoice(); };
        _looking.Pressed += () => { _tap(); _duo.ToggleLooking(); };
        _save.Pressed += () => { _tap(); _session.SaveDuoCard(); };
        _previous.Pressed += () => { _tap(); _session.DiscoverDuo((_duo.List?.Page ?? 0) - 1); };
        _next.Pressed += () => { _tap(); _session.DiscoverDuo((_duo.List?.Page ?? 0) + 1); };
        _accept.Pressed += () => { _tap(); _session.AnswerDuo(true); };
        _decline.Pressed += () => { _tap(); _session.AnswerDuo(false); };
        foreach (var control in new Control[]
                 {
                     _panel, _bondTab, _cardTab, _findTab, _close, _checkIn, _break, _breakYes, _breakNo, _name, _ask, _playstyle, _shift, _voice, _looking, _save, _previous, _next,
                     _prompt, _accept, _decline,
                 })
            _interactive.Add(control);
    }

    /// <summary>True while the panel is open.</summary>
    public bool Open => _area.Visible;

    /// <summary>The page shown.</summary>
    public Page Shown => _page;

    /// <summary>The name field of the bond page (for the scripted run).</summary>
    public LineEdit NameField => _name;

    /// <summary>Ask beside the name field.</summary>
    public Button AskButton => _ask;

    /// <summary>Close.</summary>
    public Button CloseButton => _close;

    /// <summary>The Card page's button.</summary>
    public Button CardTab => _cardTab;

    /// <summary>The Find page's button.</summary>
    public Button FindTab => _findTab;

    /// <summary>The Bond page's button.</summary>
    public Button BondTab => _bondTab;

    /// <summary>The card page's playstyle picker.</summary>
    public Button PlaystyleButton => _playstyle;

    /// <summary>The card page's Looking for Duo switch.</summary>
    public Button LookingButton => _looking;

    /// <summary>The card page's Save.</summary>
    public Button SaveButton => _save;

    /// <summary>Check in.</summary>
    public Button CheckInButton => _checkIn;

    /// <summary>Break Bond.</summary>
    public Button BreakButton => _break;

    /// <summary>The confirmation's yes.</summary>
    public Button BreakYesButton => _breakYes;

    /// <summary>True while the one confirmation shows.</summary>
    public bool Confirming => _confirm.Visible;

    /// <summary>The ask prompt's Team up.</summary>
    public Button AcceptButton => _accept;

    /// <summary>True while the ask prompt shows.</summary>
    public bool PromptShown => _prompt.Visible;

    /// <summary>The button of the unlock <paramref name="kind"/> (a "Duo unlocks" term), or null when the server listed none.</summary>
    public Button? UnlockButton(string kind) => _unlocks.FirstOrDefault(u => u.Root.Visible && u.Kind == kind)?.Action;

    /// <summary>The Ask button of the discover list's row for <paramref name="name"/>, or null.</summary>
    public Button? ListAskButton(string name) => _rows.FirstOrDefault(r => r.Root.Visible && r.Name.Text == name)?.Ask;

    /// <summary>The bond page as drawn (for the scripted run).</summary>
    public string BondText => string.Join(" | ", new[] { _partner.Text, _numbers.Visible ? _numbers.Text : string.Empty }.Where(t => t.Length > 0)
        .Concat(_unlocks.Where(u => u.Root.Visible).Select(u => u.Title.Text + " [" + u.Action.Text + "]")).Select(t => t.Replace("\n", " | ")));

    /// <summary>The card page as drawn (for the scripted run).</summary>
    public string CardText => string.Join(" | ", new[] { _playstyle.Text, _shift.Text, _voice.Text, _looking.Text }.Concat(_tags.Where(t => t.Button.Visible).Select(t => t.Button.Text)));

    /// <summary>The discover list as drawn (for the scripted run).</summary>
    public string ListText => string.Join(" | ", _rows.Where(r => r.Root.Visible).Select(r => r.Name.Text + ": " + r.Line.Text));

    /// <summary>Where the ask prompt's top goes when another prompt takes the top of the safe area (the party invite's), in canvas units from the safe area's top.</summary>
    public void SetPromptTop(float top)
    {
        if (Mathf.IsEqualApprox(top, _promptTop)) return;
        _promptTop = top;
        Place();
    }

    /// <summary>The ask prompt's height (canvas units), for whatever stacks under it.</summary>
    public float PromptHeight => _prompt.Visible ? _prompt.Size.Y : 0;

    /// <summary>Opens or closes the panel; it opens on the bond page.</summary>
    public void SetOpen(bool open)
    {
        if (open == _area.Visible) return;
        _area.Visible = open;
        if (!open) _name.ReleaseFocus();
        Confirm(false);
        if (open) Show(Page.Bond);
        _shownVersion = -1;
        Refresh(ConnectionPhase.Online);
    }

    /// <summary>Turns to <paramref name="page"/>; the discover list is asked for anew each time it is turned to.</summary>
    public void Show(Page page)
    {
        _page = page;
        _bondPage.Visible = page == Page.Bond;
        _cardPage.Visible = page == Page.Card;
        _findPage.Visible = page == Page.Find;
        _bondTab.SetPressedNoSignal(page == Page.Bond);
        _cardTab.SetPressedNoSignal(page == Page.Card);
        _findTab.SetPressedNoSignal(page == Page.Find);
        _scroll.ScrollVertical = 0;
        if (page != Page.Bond) Confirm(false);
        if (page == Page.Find && !_samples) _session.DiscoverDuo(0);
        _shownVersion = -1;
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
        foreach (var box in new BoxContainer[] { _box, _head, _pages, _bondPage, _cardPage, _findPage, _actions, _confirm, _confirmRow, _askRow, _listRows, _pager, _promptRow })
            box.AddThemeConstantOverride("separation", gap);
        _tagFlow.AddThemeConstantOverride("h_separation", gap);
        _tagFlow.AddThemeConstantOverride("v_separation", gap);
        // 64 dp: at the smallest UI scale (0.75) a button is still the 48 dp touch target wide.
        foreach (var button in new[] { _bondTab, _cardTab, _findTab, _close, _ask, _accept, _decline }) button.CustomMinimumSize = new Vector2(dp(64), target);
        foreach (var button in new[] { _checkIn, _break, _breakYes, _breakNo, _playstyle, _shift, _voice, _looking, _save, _previous, _next })
            button.CustomMinimumSize = new Vector2(dp(96), target);
        _name.CustomMinimumSize = new Vector2(dp(96), target);
        _bar.CustomMinimumSize = new Vector2(dp(96), dp(10));
        foreach (var (button, _) in _tags) button.CustomMinimumSize = new Vector2(dp(TagWidthDp), target);
        foreach (var row in _unlocks) row.Apply(dp, target);
        foreach (var row in _rows) row.Apply(dp, target);
        Place();
        _shownVersion = -1;
        _promptSecond = -1;
        if (_samples) Draw();
    }

    /// <summary>Redraws from the book when it changed, keeps the prompt's seconds and the cooldowns' time left; hides everything off line.</summary>
    public void Refresh(ConnectionPhase phase)
    {
        var online = phase == ConnectionPhase.Online || _samples;
        if (!online && Open) SetOpen(false);
        var ask = _duo.Ask;
        _prompt.Visible = online && (ask is not null || _samples);
        if (ask is not null && !_samples)
        {
            var left = (int)Math.Ceiling(ask.EndsAt - Clocks.Wall());
            if (left != _promptSecond)
            {
                _promptSecond = left;
                _promptText.Text = UiText.DuoAsked(ask.Name, left);
            }
        }
        if (_samples || !Open) return;
        var second = Counting() ? (long)Clocks.Wall() : -1;   // a cooldown or the wait after a break counts down: once a second while one runs
        if (_shownVersion == _duo.Version && second == _shownSecond) return;
        _shownVersion = _duo.Version;
        _shownSecond = second;
        Draw();
    }

    /// <summary>
    /// Fills the panel and the prompt with the longest words they show (the layout check), on <paramref name="page"/>: a bond with the longest names, every unlock
    /// and the confirmation open; a card with the most options of the longest names; a full page of the longest cards.
    /// </summary>
    public void ShowSamples(Page page)
    {
        _samples = true;
        _area.Visible = true;
        var name = new string('W', Game.Shared.Accounts.CharacterNameRules.LongestAllowed);
        var word = new string('W', Game.Shared.Duo.DuoRules.MaxNameLength);
        var options = Enumerable.Range(0, 9).Select(i => new DuoOptionRecord("option." + i, word)).ToArray();
        var card = new DuoCardRecord(options[0].Id, options[0].Id, options[0].Id, options.Take(3).Select(o => o.Id).ToArray(), true);
        _duo.Apply(new DuoProfileMessage(options, options, options, options, 3, card));
        _duo.Apply(new DuoMessage(new DuoPartnerRecord(name, 2, true, string.Empty, true), 123_456, 4, word, 100_000, 999_999, 60, 60, true,
        [
            new DuoUnlockRecord(DuoUnlocks.ExpStatus, word, 2, true, 0), new DuoUnlockRecord(DuoUnlocks.Teleport, word, 3, true, 599_000),
            new DuoUnlockRecord(DuoUnlocks.Revive, word, 4, false, 0),
        ], 0), Clocks.Wall());
        _duo.Apply(new DuoListMessage(9, true, Enumerable.Range(0, 6).Select(i => new DuoListEntryRecord(i + 10, name, card)).ToArray()));
        Show(page);
        Confirm(page == Page.Bond);
        _prompt.Visible = true;
        _promptText.Text = UiText.DuoAsked(name, 30);
        Draw();
        Place();
    }

    /// <summary>Ends <see cref="ShowSamples"/>.</summary>
    public void ClearSamples()
    {
        _samples = false;
        _area.Visible = false;
        _prompt.Visible = false;
        _duo.Clear();
        Confirm(false);
        Show(Page.Bond);
        _shownVersion = -1;
        _promptSecond = -1;
    }

    private bool Counting()
    {
        var now = Clocks.Wall();
        return _duo.RebondLeft(now) > 0 || _duo.CooldownLeft(DuoUnlocks.Teleport, now) > 0 || _duo.CooldownLeft(DuoUnlocks.Revive, now) > 0;
    }

    private void Confirm(bool on)
    {
        _confirming = on && _duo.State?.Partner is not null;
        _confirm.Visible = _confirming;
        _actions.Visible = !_confirming && _duo.Bonded;
        if (_confirming) _confirmText.Text = UiText.DuoBreakConfirm(_duo.State!.Partner!.Name);
    }

    private void AskTyped()
    {
        var name = _name.Text.Trim();
        if (name.Length == 0) return;
        _session.AskDuo(name);
        _name.Clear();
    }

    private void Use(int index)
    {
        if (index >= _unlocks.Count) return;
        switch (_unlocks[index].Kind)
        {
            case DuoUnlocks.Teleport: _session.TeleportToDuo(); break;
            case DuoUnlocks.Revive: _session.ReviveDuo(); break;
        }
    }

    private void Draw()
    {
        switch (_page)
        {
            case Page.Bond: DrawBond(); break;
            case Page.Card: DrawCard(); break;
            case Page.Find: DrawList(); break;
        }
    }

    private void DrawBond()
    {
        var now = Clocks.Wall();
        var state = _duo.State;
        var partner = state?.Partner;
        var bonded = partner is not null;
        if (!bonded) Confirm(false);
        _bar.Visible = _numbers.Visible = bonded;
        _actions.Visible = bonded && !_confirming;
        _askRow.Visible = !bonded;
        var wait = bonded ? string.Empty : UiText.DuoRebond(_duo.RebondLeft(now));
        _rebond.Text = wait;
        _rebond.Visible = wait.Length > 0;
        if (bonded)
        {
            var own = _session.World.MapId;
            var mapName = partner!.Map is { Length: > 0 } map && _bundle is not null && _bundle.TryGetMap(map, out var data) && data is not null ? data.Name
                : _samples ? UiText.LongestMapNameSample : partner.Map;
            _partner.Text = UiText.DuoPartner(partner.Name, state!.LevelName, state.Level) + "\n" + UiText.DuoWhere(partner.Online, partner.Dead, mapName, partner.Map is not null && partner.Map == own);
            var span = state.NextAt is { } next ? Math.Max(1, next - state.LevelAt) : 1;
            _bar.Value = state.NextAt is null ? 100 : Math.Clamp((state.Affinity - state.LevelAt) * 100.0 / span, 0, 100);
            _numbers.Text = UiText.DuoAffinity(state.Affinity, state.NextAt) + "\n" + UiText.DuoToday(state.Today, state.Cap, state.CheckedIn);
        }
        else _partner.Text = UiText.DuoNone;
        var unlocks = state?.Unlocks ?? [];
        for (var i = 0; i < _unlocks.Count; i++)
        {
            var row = _unlocks[i];
            row.Root.Visible = i < unlocks.Count;
            if (i >= unlocks.Count) continue;
            var unlock = unlocks[i];
            row.Kind = unlock.Kind;
            row.Title.Text = UiText.DuoUnlock(unlock.Name, unlock.Level) + "\n" + UiText.DuoUnlockAbout(unlock.Kind);
            var left = _duo.CooldownLeft(unlock.Kind, now);
            var usable = bonded && unlock.Unlocked && left <= 0 && unlock.Kind != DuoUnlocks.ExpStatus;
            row.Action.Text = !unlock.Unlocked || !bonded ? UiText.DuoLocked
                : unlock.Kind == DuoUnlocks.ExpStatus ? UiText.DuoStatusOn
                : left > 0 ? UiText.EventLeft(left)
                : unlock.Kind == DuoUnlocks.Teleport ? UiText.DuoGo : UiText.DuoReviveNow;
            row.Action.Disabled = !usable;
        }
    }

    private void DrawCard()
    {
        var ready = _duo.HasProfile;
        _playstyle.Text = UiText.DuoField(UiText.DuoPlaystyle, DuoBook.NameOf(_duo.Playstyles, _duo.DraftPlaystyle));
        _shift.Text = UiText.DuoField(UiText.DuoShift, DuoBook.NameOf(_duo.Shifts, _duo.DraftShift));
        _voice.Text = UiText.DuoField(UiText.DuoVoice, DuoBook.NameOf(_duo.Voices, _duo.DraftVoice));
        _looking.Text = UiText.DuoLooking(_duo.DraftLooking);
        foreach (var button in new[] { _playstyle, _shift, _voice, _looking }) button.Disabled = !ready;
        while (_tags.Count < _duo.Tags.Count)
        {
            // Flat: nine boxes would be nine more draw calls, and the text mark ([x] / [ ]) says the state, not a colour.
            var button = new Button { ToggleMode = true, Flat = true, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(_dp(TagWidthDp), _target) };
            var index = _tags.Count;
            button.Pressed += () =>
            {
                _tap();
                if (index < _tags.Count) _duo.ToggleTag(_tags[index].Id);
            };
            _tagFlow.AddChild(button);
            _interactive.Add(button);
            _tags.Add((button, string.Empty));
        }
        var chosen = 0;
        for (var i = 0; i < _tags.Count; i++)
        {
            var button = _tags[i].Button;
            button.Visible = i < _duo.Tags.Count;
            if (i >= _duo.Tags.Count) continue;
            var tag = _duo.Tags[i];
            var on = _duo.HasDraftTag(tag.Id);
            if (on) chosen++;
            _tags[i] = (button, tag.Id);
            button.Text = UiText.DuoTag(tag.Name, on);
            button.SetPressedNoSignal(on);
        }
        for (var i = 0; i < _duo.Tags.Count; i++) _tags[i].Button.Disabled = !ready || (chosen >= _duo.MaxTags && !_duo.HasDraftTag(_tags[i].Id));   // a full card takes no more
        _tagsTitle.Text = UiText.DuoTagsTitle(chosen, _duo.MaxTags);
        _tagsTitle.Visible = _tagFlow.Visible = _duo.Tags.Count > 0;
        _save.Disabled = !ready || !_duo.DraftChanged;
    }

    private void DrawList()
    {
        var list = _duo.List;
        var entries = list?.Entries ?? [];
        _listTitle.Text = UiText.DuoListTitle(list?.Page ?? 0);
        _listEmpty.Text = list is null ? UiText.DuoListLoading : UiText.DuoListEmpty;
        _listEmpty.Visible = entries.Count == 0;
        while (_rows.Count < entries.Count)
        {
            var row = new ListRow();
            row.Apply(_dp, _target);
            var index = _rows.Count;
            row.Ask.Pressed += () =>
            {
                _tap();
                if (index < _rows.Count && _rows[index].Id != 0) _session.AskDuo(_rows[index].Id);
            };
            _listRows.AddChild(row.Root);
            _interactive.Add(row.Ask);
            _rows.Add(row);
        }
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            row.Root.Visible = i < entries.Count;
            if (i >= entries.Count) continue;
            var entry = entries[i];
            row.Id = entry.Id;
            row.Name.Text = entry.Name;
            var tags = new List<string>();
            foreach (var tag in entry.Card.Tags)
                if (DuoBook.NameOf(_duo.Tags, tag) is { } tagName) tags.Add(tagName);
            row.Line.Text = UiText.DuoCardLine(DuoBook.NameOf(_duo.Playstyles, entry.Card.Playstyle), DuoBook.NameOf(_duo.Shifts, entry.Card.Shift),
                DuoBook.NameOf(_duo.Voices, entry.Card.Voice), tags);
            row.Ask.Disabled = _duo.Bonded;
        }
        _previous.Disabled = list is null || list.Page <= 0;
        _next.Disabled = list is null || !list.More;
        _pager.Visible = list is not null && (list.Page > 0 || list.More);
    }

    /// <summary>The panel centred in the safe area, as wide as fits, at most as tall as the safe area less margins; the prompt at the top, or under another prompt.</summary>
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
        _prompt.Position = new Vector2((_safeSize.X - width) / 2, margin + (_promptTop > 0 ? _promptTop + _dp(6) : 0));
        _prompt.Size = new Vector2(width, 0);
    }

    private static Button Field() => new() { ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, Alignment = HorizontalAlignment.Left };

    /// <summary>One unlock: its name and, on a second line, what it is (one label: a label is a draw call), then the button that says its state.</summary>
    private sealed class UnlockRow
    {
        public readonly HBoxContainer Root = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        public readonly Label Title = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        public readonly Button Action = new() { ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        public string Kind = string.Empty;

        public UnlockRow()
        {
            Root.AddChild(Title);
            Root.AddChild(Action);
        }

        public void Apply(Func<double, float> dp, float target)
        {
            Root.AddThemeConstantOverride("separation", Mathf.RoundToInt(dp(6)));
            Title.CustomMinimumSize = new Vector2(dp(60), 0);
            Action.CustomMinimumSize = new Vector2(dp(104), target);
        }
    }

    /// <summary>One card of the discover list: the name and the card in one line, then Ask.</summary>
    private sealed class ListRow
    {
        public readonly HBoxContainer Root = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
        public readonly VBoxContainer Text = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        public readonly Label Name = new() { ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, TextDirection = Control.TextDirection.Ltr };
        public readonly Label Line = new() { ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        public readonly Button Ask = new() { Text = UiText.DuoAsk };
        public long Id;

        public ListRow()
        {
            Text.AddChild(Name);
            Text.AddChild(Line);
            Root.AddChild(Text);
            Root.AddChild(Ask);
        }

        public void Apply(Func<double, float> dp, float target)
        {
            Root.AddThemeConstantOverride("separation", Mathf.RoundToInt(dp(6)));
            Text.AddThemeConstantOverride("separation", 0);
            Name.CustomMinimumSize = new Vector2(dp(60), 0);
            Ask.CustomMinimumSize = new Vector2(dp(64), target);
        }
    }
}
