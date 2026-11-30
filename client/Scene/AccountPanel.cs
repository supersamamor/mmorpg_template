using System.Collections.Generic;
using Game.Client.Core;
using Game.Client.Core.Accounts;
using Game.Client.Core.Bundle;
using Game.Client.Core.Net;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;
using Godot;

namespace Game.Client.Scene;

/// <summary>
/// The sign-in, server-select (T-820) and character-select screens (T-701, ARCHITECTURE §7.4): code-built controls inside the HUD's safe area, sized in dp times the UI scale (every
/// button and field at least the touch target), words from <see cref="UiText"/>. It only asks (<see cref="AccountFlow"/>); the server decides. It redraws only
/// when the flow's or the connection's version moves. The content scrolls, so it fits a small phone at the largest UI scale.
/// </summary>
public sealed class AccountPanel
{
    private const double PanelWidthDp = 460;

    private readonly ClientSession _session;
    private readonly DisplayBundle _bundle;
    private readonly List<Control> _interactive;
    private readonly Action _tap;
    private readonly bool _devLogin;
    private readonly string _devName;
    private readonly CenterContainer _center = new() { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
    private readonly VBoxContainer _box = new() { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Label _title = Wrapped();
    private readonly Label _notice = Wrapped();
    private readonly Label _accountNotice = Wrapped();

    private readonly VBoxContainer _signIn = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly LineEdit _username = new() { PlaceholderText = UiText.Username, MaxLength = 24 };
    private readonly LineEdit _password = new() { PlaceholderText = UiText.Password, Secret = true, MaxLength = 128 };
    private readonly HBoxContainer _signInButtons = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Button _signInButton = new() { Text = UiText.SignIn, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Button _registerButton = new() { Text = UiText.Register, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Button _devButton = new() { Text = UiText.DevLogin };

    private readonly VBoxContainer _worldsBox = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _worldsHint = Wrapped();
    private readonly Label _noWorlds = Wrapped();
    private readonly VBoxContainer _worldRows = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly List<WorldRow> _worldRowList = new();
    private readonly Button _enterButton = new() { Text = UiText.EnterWorld };
    private readonly Button _refreshButton = new() { Text = UiText.RefreshWorlds };

    private readonly VBoxContainer _characters = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _noNewCharacters = Wrapped();
    private readonly Button _changeServerButton = new() { Text = UiText.ChangeServer };
    private readonly VBoxContainer _rows = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly List<Row> _rowList = new();
    private readonly CreationPanel? _creation;
    private readonly Func<LookView>? _picture;
    private readonly Button _newButton = new() { Text = UiText.NewCharacter };
    private readonly Button _passwordButton = new() { Text = UiText.ChangePassword };
    private readonly Button _signOutButton = new() { Text = UiText.SignOut };
    private readonly Button _deleteAccountButton = new() { Text = UiText.DeleteAccount };
    private readonly Button _keepButton = new() { Text = UiText.KeepAccount };

    private readonly VBoxContainer _deleteBox = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _deleteHelp = Wrapped();
    private readonly LineEdit _deletePassword = new() { PlaceholderText = UiText.DeleteAccountPassword, Secret = true, MaxLength = 128 };
    private readonly HBoxContainer _deleteButtons = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Button _deleteBack = new() { Text = UiText.Back, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Button _deleteConfirm = new() { Text = UiText.DeleteAccount, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };

    private readonly VBoxContainer _passwordBox = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _passwordHelp = Wrapped();
    private readonly LineEdit _currentPassword = new() { PlaceholderText = UiText.CurrentPassword, Secret = true, MaxLength = 128 };
    private readonly LineEdit _newPassword = new() { PlaceholderText = UiText.NewPassword, Secret = true, MaxLength = 128 };
    private readonly LineEdit _repeatPassword = new() { PlaceholderText = UiText.RepeatPassword, Secret = true, MaxLength = 128 };
    private readonly HBoxContainer _passwordButtons = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Button _passwordBack = new() { Text = UiText.Back, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Button _changeButton = new() { Text = UiText.ChangePassword, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };

    private float _target = 48;
    private float _playWidth = 96;
    private float _pictureSize = 64;
    private bool _open;
    private double _lastFrame;
    private int _shownFlow = -1;
    private int _shownConnection = -1;
    private IReadOnlyList<CharacterRecord>? _samples;
    private IReadOnlyList<WorldRecord>? _worldSamples;
    private AccountScreen _sampleScreen;
    private bool _creationSamples;

    /// <summary>Builds the panel (hidden) under <paramref name="parent"/>; every control that takes touches goes into <paramref name="interactive"/>.</summary>
    /// <param name="parent">The HUD's full-screen panel.</param>
    /// <param name="session">The client.</param>
    /// <param name="bundle">Job names.</param>
    /// <param name="config">Settings.</param>
    /// <param name="interactive">Takes every control that takes touches.</param>
    /// <param name="tap">The tap sound.</param>
    /// <param name="looks">Makes a view of a character (T-706; true: a turning one), or null when there is no theme to draw with.</param>
    public AccountPanel(Control parent, ClientSession session, DisplayBundle bundle, ClientConfig config, List<Control> interactive, Action tap, Func<bool, LookView>? looks = null)
    {
        if (looks is not null) _picture = () => looks(false);
        if (session.Accounts.Creator is not null) _creation = new CreationPanel(parent, session, looks?.Invoke(true), interactive, tap);
        _session = session;
        _bundle = bundle;
        _interactive = interactive;
        _tap = tap;
        _devLogin = config.AllowCleartext; // a debug build; the server refuses the dev login outside development anyway
        _devName = config.DevName;
        parent.AddChild(_center);
        _center.AddChild(_scroll);
        _scroll.AddChild(_box);
        _box.AddChild(_title);
        _box.AddChild(_notice);
        _box.AddChild(_accountNotice);

        _box.AddChild(_signIn);
        _signIn.AddChild(_username);
        _signIn.AddChild(_password);
        _signIn.AddChild(_signInButtons);
        _signInButtons.AddChild(_signInButton);
        _signInButtons.AddChild(_registerButton);
        _signIn.AddChild(_keepButton);
        _keepButton.Visible = false;
        _keepButton.Pressed += () => Submit(_session.Accounts.Keep);
        _signIn.AddChild(_devButton);
        _devButton.Visible = _devLogin;
        _signInButton.Pressed += () => Submit(_session.Accounts.SignIn);
        _registerButton.Pressed += () => Submit(_session.Accounts.Register);
        _password.TextSubmitted += _ => Submit(_session.Accounts.SignIn);
        _devButton.Pressed += () =>
        {
            _tap();
            var typed = _username.Text.Trim();
            _session.Login(typed.Length > 0 ? typed : _devName, Clocks.Wall());
        };

        // T-820: the server select. Account-wide things (password, deletion, signing out) are here; the character list has its world's characters and the way back.
        _box.AddChild(_worldsBox);
        _worldsBox.AddChild(_worldsHint);
        _worldsBox.AddChild(_worldRows);
        _worldsBox.AddChild(_noWorlds);
        _worldsBox.AddChild(_enterButton);
        _worldsBox.AddChild(_refreshButton);
        _worldsBox.AddChild(_passwordButton);
        _worldsBox.AddChild(_deleteAccountButton);
        _worldsBox.AddChild(_signOutButton);
        _worldsHint.Text = UiText.WorldsHint(config.WorldListRefreshSeconds);
        _noWorlds.Text = UiText.NoWorlds;
        _enterButton.Pressed += () =>
        {
            _tap();
            if (_samples is null) _session.Accounts.EnterWorld();
        };
        _refreshButton.Pressed += () =>
        {
            _tap();
            if (_samples is null) _session.Accounts.ListWorlds();
        };

        _box.AddChild(_characters);
        _characters.AddChild(_rows);
        _characters.AddChild(_noNewCharacters);
        _characters.AddChild(_newButton);
        _characters.AddChild(_changeServerButton);
        _noNewCharacters.Text = UiText.NoNewCharactersHere;
        _changeServerButton.Pressed += () =>
        {
            _tap();
            if (_samples is null) _session.Accounts.OpenWorlds();
        };
        _newButton.Pressed += () =>
        {
            _tap();
            if (_samples is null) _session.Accounts.OpenCreation();
        };
        _signOutButton.Pressed += () =>
        {
            _tap();
            _session.Accounts.SignOut();
        };
        _passwordButton.Pressed += () =>
        {
            _tap();
            if (_samples is null) _session.Accounts.OpenPassword();
        };

        _box.AddChild(_passwordBox);
        _passwordBox.AddChild(_passwordHelp);
        _passwordBox.AddChild(_currentPassword);
        _passwordBox.AddChild(_newPassword);
        _passwordBox.AddChild(_repeatPassword);
        _passwordBox.AddChild(_passwordButtons);
        _passwordButtons.AddChild(_passwordBack);
        _passwordButtons.AddChild(_changeButton);
        _passwordHelp.Text = UiText.PasswordHelp;
        _passwordBack.Pressed += () =>
        {
            _tap();
            ClearPasswords();
            if (_samples is null) _session.Accounts.ClosePassword();
        };
        _changeButton.Pressed += SubmitPassword;
        _repeatPassword.TextSubmitted += _ => SubmitPassword();
        _deleteAccountButton.Pressed += () =>
        {
            _tap();
            if (_samples is null) _session.Accounts.OpenDeleteAccount();
        };
        _box.AddChild(_deleteBox);
        _deleteBox.AddChild(_deleteHelp);
        _deleteBox.AddChild(_deletePassword);
        _deleteBox.AddChild(_deleteButtons);
        _deleteButtons.AddChild(_deleteBack);
        _deleteButtons.AddChild(_deleteConfirm);
        _deleteHelp.Text = UiText.DeleteAccountHelp;
        _deleteBack.Pressed += () =>
        {
            _tap();
            ClearPasswords();
            if (_samples is null) _session.Accounts.CloseDeleteAccount();
        };
        _deleteConfirm.Pressed += () =>
        {
            _tap();
            if (_samples is null && _session.Accounts.DeleteAccount(_deletePassword.Text)) _deletePassword.Text = string.Empty; // sent: not kept, whatever comes of it
        };
        foreach (var control in Controls()) interactive.Add(control);
    }

    /// <summary>True while it shows.</summary>
    public bool Open => _open;

    /// <summary>The creation screen (T-706), or null.</summary>
    public CreationPanel? Creation => _creation;

    /// <summary>The line the screen shows about the connection, then the account (for the scripted run).</summary>
    public string Text => _creation is { Open: true } ? UiText.NewCharacter + (_creation.Notice.Length > 0 ? " | " + _creation.Notice : string.Empty) : string.Join(" | ", new[] { _title.Text, _notice.Text, _accountNotice.Text }.Where(t => t.Length > 0));

    /// <summary>The username field (for the scripted run).</summary>
    public LineEdit Username => _username;

    /// <summary>The password field (for the scripted run).</summary>
    public LineEdit Password => _password;

    /// <summary>The sign-in button (for the scripted run).</summary>
    public Button SignInButton => _signInButton;

    /// <summary>The register button (for the scripted run).</summary>
    public Button RegisterButton => _registerButton;

    /// <summary>The button that opens the creation screen (for the scripted run).</summary>
    public Button NewButton => _newButton;

    /// <summary>The pictures of the characters now listed, in order (for the scripted run); empty without a theme.</summary>
    public IReadOnlyList<LookView> Pictures => _rowList.Where(r => r.Box.Visible && r.Picture is not null).Select(r => r.Picture!).ToList();

    /// <summary>The sign-out button, on the server select (for the scripted run).</summary>
    public Button SignOutButton => _signOutButton;

    /// <summary>True while the server select's "no servers" line shows (for the scripted run).</summary>
    public bool NoWorldsShown => _noWorlds.IsVisibleInTree();

    /// <summary>The server select's buttons, and the character list's way back to it (T-820, for the scripted run).</summary>
    public (Button Enter, Button Refresh, Button ChangeServer) WorldButtons => (_enterButton, _refreshButton, _changeServerButton);

    /// <summary>The world rows now shown: the world's id, what the row says and its button (T-820, for the scripted run).</summary>
    public IReadOnlyList<(string Id, string Text, Button Choose)> WorldRows => _worldRowList.Where(r => r.Box.Visible).Select(r => (r.Id ?? string.Empty, r.Label.Text, r.Choose)).ToList();

    /// <summary>
    /// For the scripted runs (T-820): true once the character list shows with nothing on its way; on the server select it presses Enter for the world chosen there (the last one
    /// played, else the one signed in on), as a player who keeps the default would. Call it in a wait's condition.
    /// </summary>
    public bool ReachCharacters()
    {
        var flow = _session.Accounts;
        if (flow.Screen == AccountScreen.Characters) return !flow.Busy;
        if (flow.Screen == AccountScreen.Worlds && !flow.Busy && flow.Chosen is not null && _enterButton.IsVisibleInTree() && !_enterButton.Disabled)
            _enterButton.EmitSignal(BaseButton.SignalName.Pressed);
        return false;
    }

    /// <summary>The button that opens the password screen (for the scripted run).</summary>
    public Button PasswordButton => _passwordButton;

    /// <summary>The password screen's fields (current, new, repeat) and buttons (for the scripted run).</summary>
    public (LineEdit Current, LineEdit New, LineEdit Repeat, Button Back, Button Change) PasswordScreen => (_currentPassword, _newPassword, _repeatPassword, _passwordBack, _changeButton);

    /// <summary>The button that opens the deletion screen, and the sign-in screen's that takes a deletion back (for the scripted run).</summary>
    public (Button Open, Button Keep) DeletionButtons => (_deleteAccountButton, _keepButton);

    /// <summary>The deletion screen's field and buttons (for the scripted run).</summary>
    public (LineEdit Password, Button Back, Button Confirm) DeletionScreen => (_deletePassword, _deleteBack, _deleteConfirm);

    /// <summary>The character rows now shown: what each says and its buttons (for the scripted run).</summary>
    public IReadOnlyList<(string Text, Button Play, Button Delete)> Rows => _rowList.Where(r => r.Box.Visible).Select(r => (r.Label.Text, r.Play, r.Delete)).ToList();

    /// <summary>Shows or hides the panel.</summary>
    public void SetOpen(bool open)
    {
        if (open == _open) return;
        _open = open;
        _shownFlow = -1;
        if (open)
        {
            _lastFrame = Clocks.View();
            Refresh();
            return;
        }
        _password.Text = string.Empty;
        ClearPasswords();
        _center.Visible = false;
        _creation?.SetOpen(false);
        foreach (var row in _rowList) row.Picture?.Clear(); // the characters drawn here are freed while playing
    }

    /// <summary>Lays the panel out for the HUD's safe area (canvas units); <paramref name="dp"/> converts dp to canvas units.</summary>
    public void ApplyMetrics(Func<double, float> dp, float target, Rect2 safe)
    {
        _target = target;
        _playWidth = dp(96);
        _pictureSize = Mathf.Max(dp(72), target);
        _creation?.ApplyMetrics(dp, target, safe);
        var margin = dp(8);
        var width = Mathf.Min(dp(PanelWidthDp), safe.Size.X - 2 * margin);
        _scroll.CustomMinimumSize = new Vector2(width, safe.Size.Y - 2 * margin);
        var inner = width - dp(12); // beside the scroll bar
        var gap = Mathf.RoundToInt(dp(8));
        foreach (var box in new BoxContainer[] { _box, _signIn, _signInButtons, _worldsBox, _worldRows, _characters, _rows, _passwordBox, _passwordButtons, _deleteBox, _deleteButtons }) box.AddThemeConstantOverride("separation", gap);
        _box.CustomMinimumSize = new Vector2(inner, 0);
        foreach (var label in new[] { _title, _notice, _accountNotice, _passwordHelp, _deleteHelp, _worldsHint, _noWorlds, _noNewCharacters }) label.CustomMinimumSize = new Vector2(inner, 0);
        foreach (var control in Controls())
            control.CustomMinimumSize = new Vector2(_target, _target);
        foreach (var row in _rowList) Size(row);
        foreach (var row in _worldRowList) Size(row);
        // Last: a control never gets smaller than what its children need, so a smaller screen must have shrunk them first.
        _center.Position = safe.Position;
        _center.Size = safe.Size;
    }

    /// <summary>Redraws what changed.</summary>
    public void Refresh()
    {
        if (!_open) return;
        var flow = _session.Accounts;
        var now = Clocks.View();
        var dt = now - _lastFrame;
        _lastFrame = now;
        var creating = _samples is null && flow.Screen == AccountScreen.Creation && _creation is not null;
        _center.Visible = !creating && !_creationSamples;
        _creation?.SetOpen(creating || _creationSamples);
        _creation?.Refresh();
        _creation?.Update(dt);
        if (!creating)
            for (var i = 0; i < _rowList.Count; i++) _rowList[i].Picture?.Update(dt); // two comparisons each once drawn
        var connection = _session.Connection;
        if (_shownFlow == flow.Version && _shownConnection == connection.Version) return;
        _shownFlow = flow.Version;
        _shownConnection = connection.Version;
        var screen = _samples is null ? flow.Screen : _sampleScreen;
        var characters = _samples ?? flow.Characters;
        var waiting = flow.Waiting;   // T-820: the world list's own refresh does not hold the screen
        _title.Text = screen switch
        {
            AccountScreen.SignIn => UiText.SignInTitle,
            AccountScreen.Worlds => UiText.WorldsTitle,
            AccountScreen.Password => UiText.PasswordTitle,
            AccountScreen.DeleteAccount => UiText.DeleteAccount,
            _ => _samples is not null ? UiText.CharactersOn(SampleWorldName) : flow.World is { } shown ? UiText.CharactersOn(WorldName(shown)) : UiText.CharactersTitle,
        };
        Set(_notice, screen is AccountScreen.Password or AccountScreen.DeleteAccount ? string.Empty
            : _samples is not null ? UiText.LongestNotice   // T-806: the layout check sees the longest (a ban's)
            : UiText.Notice(connection.Notice, connection.NoticeSeconds)); // how the last game ended is said on the screens around it
        if (_samples is null)
            Set(_accountNotice, waiting ? UiText.AccountBusy
                : screen is (AccountScreen.Password or AccountScreen.DeleteAccount) && flow.Notice == AccountNotice.Refused && flow.Error == AccountErrors.InvalidCredentials ? UiText.WrongCurrentPassword
                : UiText.Account(flow.Notice, flow.Error, flow.RetryAfterSeconds));
        _signIn.Visible = screen == AccountScreen.SignIn;
        _worldsBox.Visible = screen == AccountScreen.Worlds;
        _characters.Visible = screen == AccountScreen.Characters;
        _passwordBox.Visible = screen == AccountScreen.Password;
        _deleteBox.Visible = screen == AccountScreen.DeleteAccount;
        _deleteConfirm.Text = flow.ConfirmingDeletion || _samples is not null ? UiText.ConfirmDeleteAccount : UiText.DeleteAccount;
        _keepButton.Visible = flow.KeepOffered || _samples is not null;
        if (screen is not (AccountScreen.Password or AccountScreen.DeleteAccount)) ClearPasswords(); // changed, or the session ended: none is kept
        foreach (var button in new[] { _signInButton, _registerButton, _newButton, _passwordButton, _signOutButton, _passwordBack, _changeButton, _deleteAccountButton, _keepButton, _deleteBack, _deleteConfirm, _refreshButton, _changeServerButton }) button.Disabled = waiting;
        RefreshWorlds(flow, waiting);

        while (_rowList.Count < characters.Count) AddRow();
        for (var i = 0; i < _rowList.Count; i++)
        {
            var row = _rowList[i];
            row.Box.Visible = i < characters.Count;
            row.Id = i < characters.Count ? characters[i].Id : null;
            row.Picture?.Show(row.Id is null ? null : characters[i].Job, row.Id is null || creating || screen != AccountScreen.Characters ? null : characters[i].Appearance);
            if (row.Id is null) continue;
            row.Label.Text = UiText.CharacterRow(characters[i].Name, _bundle.NameOf(characters[i].Job));
            row.Delete.Text = flow.Deleting == row.Id || _samples is not null ? UiText.ConfirmDelete : UiText.DeleteCharacter;
            row.Play.Disabled = row.Delete.Disabled = waiting;
        }
        var canCreate = _samples is not null || flow.CanCreate;   // T-820: never on a world that takes none (nor on a closed or offline one, which cannot be entered)
        _newButton.Visible = canCreate && characters.Count < (_samples is null ? flow.Slots : characters.Count + 1);
        _noNewCharacters.Visible = !canCreate || (_samples is not null && screen == AccountScreen.Characters);   // the layout check sees it with the button
    }

    /// <summary>Fills the screens with the longest words they can show, so a layout check sees the worst case; null characters is the sign-in screen.</summary>
    public void ShowSamples(AccountScreen screen, string longName)
    {
        _sampleScreen = screen;
        _samples = screen != AccountScreen.Characters
            ? []
            : [new CharacterRecord("a", 0, longName, longName, _session.Accounts.Creator?.Look), new CharacterRecord("b", 1, longName, longName, _session.Accounts.Creator?.Look),
                new CharacterRecord("c", 2, longName, longName, _session.Accounts.Creator?.Look)];
        _shownFlow = -1;
        Set(_accountNotice, UiText.LongestAccount);
        Refresh();
    }

    /// <summary>
    /// T-820: fills the server select for the layout check: a row for every status with the longest world name (<see cref="WorldIds.MaxNameLength"/> wide letters), the most
    /// characters a row says, and the marks; or (<paramref name="empty"/>) no world at all.
    /// </summary>
    public void ShowWorldSamples(bool empty)
    {
        _sampleScreen = AccountScreen.Worlds;
        _samples = [];
        var list = new List<WorldRecord>();
        if (!empty)
            foreach (var status in WorldStatuses.All)
                list.Add(new WorldRecord("sample-" + status, SampleWorldName, null, status, status == WorldStatuses.Busy, 3));
        _worldSamples = list;
        _shownFlow = -1;
        Set(_accountNotice, UiText.LongestAccount);
        Refresh();
    }

    /// <summary>The widest world name a row can show: as long as one may be, in wide letters.</summary>
    private static readonly string SampleWorldName = (new string('W', WorldIds.MaxNameLength / 2) + " " + new string('M', WorldIds.MaxNameLength)).Substring(0, WorldIds.MaxNameLength);

    /// <summary>Shows the creation screen filled with its longest words (T-706), for the layout check.</summary>
    public void ShowCreationSamples(string longName)
    {
        _creationSamples = true;
        _center.Visible = false;
        _creation?.ShowSamples(longName);
    }

    /// <summary>Back to what the server said.</summary>
    public void ClearSamples()
    {
        _creationSamples = false;
        _creation?.ClearSamples();
        _samples = null;
        _worldSamples = null;
        _shownFlow = -1;
        Refresh();
    }

    private void RefreshWorlds(AccountFlow flow, bool waiting)
    {
        var worlds = _worldSamples ?? flow.Worlds;
        var chosen = _worldSamples is null ? flow.Chosen : worlds.Count > 0 ? worlds[0].Id : null;
        while (_worldRowList.Count < worlds.Count) AddWorldRow();
        for (var i = 0; i < _worldRowList.Count; i++)
        {
            var row = _worldRowList[i];
            row.Box.Visible = i < worlds.Count;
            row.Id = i < worlds.Count ? worlds[i].Id : null;
            if (row.Id is null) continue;
            var world = worlds[i];
            var canEnter = AccountFlow.CanEnter(world);
            // A closed or offline world is listed, dimmed, saying so in words; its button says it is unavailable and cannot be pressed.
            row.Label.Text = UiText.WorldRow(WorldName(world), world.Status, world.Characters, world.NewCharacters, canEnter);
            row.Label.Modulate = canEnter ? Colors.White : new Color(1, 1, 1, 0.6f);
            row.Choose.Text = !canEnter ? UiText.WorldUnavailable : world.Id == chosen ? UiText.ChosenWorld : UiText.ChooseWorld;
            row.Choose.Disabled = !canEnter || waiting;
        }
        _noWorlds.Visible = worlds.Count == 0;
        _enterButton.Disabled = waiting || chosen is null;
    }

    private static string WorldName(WorldRecord world) => world.Id.Length == 0 ? UiText.ThisServer : world.Name;

    private void AddWorldRow()
    {
        var row = new WorldRow();
        row.Label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.Box.AddChild(row.Label);
        row.Box.AddChild(row.Choose);
        _worldRows.AddChild(row.Box);
        _worldRowList.Add(row);
        row.Choose.Pressed += () =>
        {
            _tap();
            if (row.Id is { } id && _samples is null) _session.Accounts.Choose(id);
        };
        _interactive.Add(row.Choose);
        Size(row);
    }

    private void Size(WorldRow row)
    {
        row.Label.CustomMinimumSize = new Vector2(_playWidth, _target);
        row.Choose.CustomMinimumSize = new Vector2(_playWidth, _target);
    }

    private void Submit(Action<string, string> send)
    {
        _tap();
        var password = _password.Text;
        _password.Text = string.Empty; // not kept on screen or in the field, whatever the server answers
        send(_username.Text.Trim(), password);
    }

    private void SubmitPassword()
    {
        _tap();
        if (_samples is not null) return;
        var (current, next, repeat) = (_currentPassword.Text, _newPassword.Text, _repeatPassword.Text);
        _newPassword.Text = _repeatPassword.Text = string.Empty; // not kept, whatever comes of it
        if (_session.Accounts.ChangePassword(current, next, repeat)) _currentPassword.Text = string.Empty;
    }

    private void ClearPasswords() => _currentPassword.Text = _newPassword.Text = _repeatPassword.Text = _deletePassword.Text = string.Empty;

    private Control[] Controls() =>
    [
        _username, _password, _signInButton, _registerButton, _devButton, _newButton, _passwordButton, _signOutButton, _currentPassword, _newPassword, _repeatPassword, _passwordBack, _changeButton,
        _deleteAccountButton, _keepButton, _deletePassword, _deleteBack, _deleteConfirm, _enterButton, _refreshButton, _changeServerButton,
    ];

    private void AddRow()
    {
        var row = new Row();
        row.Label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.Picture = _picture?.Invoke();
        if (row.Picture is not null) row.Box.AddChild(row.Picture.Frame);
        row.Box.AddChild(row.Label);
        row.Box.AddChild(row.Play);
        row.Box.AddChild(row.Delete);
        _rows.AddChild(row.Box);
        _rowList.Add(row);
        row.Play.Pressed += () =>
        {
            _tap();
            if (row.Id is { } id && _samples is null) _session.Play(id, Clocks.Wall());
        };
        row.Delete.Pressed += () =>
        {
            _tap();
            if (row.Id is { } id && _samples is null) _session.Accounts.Delete(id);
        };
        _interactive.Add(row.Play);
        _interactive.Add(row.Delete);
        Size(row);
    }

    private void Size(Row row)
    {
        if (row.Picture is not null) row.Picture.Frame.CustomMinimumSize = new Vector2(_pictureSize, _pictureSize);
        row.Label.CustomMinimumSize = new Vector2(_playWidth, _target);
        row.Play.CustomMinimumSize = new Vector2(_playWidth * 0.75f, _target);
        row.Delete.CustomMinimumSize = new Vector2(_playWidth * 0.75f, _target);
    }

    private static void Set(Label label, string text)
    {
        label.Text = text;
        label.Visible = text.Length > 0;
    }

    private static Label Wrapped() => new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center };

    private sealed class WorldRow
    {
        public readonly HBoxContainer Box = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
        public readonly Label Label = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
        public readonly Button Choose = new() { Text = UiText.ChooseWorld };
        public string? Id;
    }

    private sealed class Row
    {
        public readonly HBoxContainer Box = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
        public readonly Label Label = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
        public readonly Button Play = new() { Text = UiText.Play };
        public readonly Button Delete = new() { Text = UiText.DeleteCharacter };
        public LookView? Picture;
        public string? Id;
    }
}
