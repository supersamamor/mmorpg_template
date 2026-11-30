using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Game.Client.Core.Net;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Client.Core.Accounts;

/// <summary>Which account screen shows.</summary>
public enum AccountScreen
{
    /// <summary>Username and password.</summary>
    SignIn,

    /// <summary>The server select (T-820, ADR-004 point 8): the worlds, after signing in and before the character list.</summary>
    Worlds,

    /// <summary>The character slots of the chosen world.</summary>
    Characters,

    /// <summary>Making a new character (T-706).</summary>
    Creation,

    /// <summary>Changing the password (T-710).</summary>
    Password,

    /// <summary>Deleting the account (T-703).</summary>
    DeleteAccount,
}

/// <summary>What the line under the screen's title says. The UI picks the text (<see cref="UiText.Account"/>).</summary>
public enum AccountNotice
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>The server refused; <see cref="AccountFlow.Error"/> says why.</summary>
    Refused,

    /// <summary>The server could not be reached, or did not answer like one.</summary>
    Unreachable,

    /// <summary>The session has ended: sign in again.</summary>
    SessionEnded,

    /// <summary>The new password and its repeat differ; nothing was sent (T-710).</summary>
    PasswordsDiffer,

    /// <summary>The password is changed, and every other device is signed out (T-710).</summary>
    PasswordChanged,

    /// <summary>The account will be erased in <see cref="AccountFlow.RetryAfterSeconds"/> seconds (T-703).</summary>
    AccountDeleted,
}

/// <summary>Where the last world played is kept per account (T-820): the device's preferences. Never the server.</summary>
public interface IWorldChoiceStore
{
    /// <summary>The world last played by the account of <paramref name="accountKey"/> on this device, or null.</summary>
    string? Load(string accountKey);

    /// <summary>Keeps <paramref name="worldId"/> as the account's last world.</summary>
    void Save(string accountKey, string worldId);
}

/// <summary>
/// Signing in, picking a world (T-820) and picking a character (T-701), as a pure state machine over an <see cref="IAccountTransport"/>. The server decides everything; this holds what it
/// said. One request at a time.
/// </summary>
/// <remarks>
/// <para><b>Secrets.</b> The password is written into the request and not kept. The session token lives in this object only: the engine offers no secure storage
/// without native code, so nothing is written to the device and a restarted app signs in again.</para>
/// <para>Every request goes through <see cref="TransportPolicy.AccountBase"/>, so a release build never sends credentials over plain HTTP. Any world's gateway answers the account
/// endpoints (ADR-004 point 2), so they go to the configured address whatever world is chosen; only the game socket goes to the world's <see cref="WorldRecord.Address"/>.</para>
/// <para><b>Worlds.</b> After signing in the server select shows (<see cref="AccountScreen.Worlds"/>). A world whose status is <c>closed</c> or <c>offline</c> is shown but cannot be
/// entered, whatever its row says about new characters (the lead's decision on T-819's open question 1). The list is asked for again at each return to it and, quietly, every
/// <see cref="ClientConfig.WorldListRefreshSeconds"/> while it shows. A server without the list (404 without an account error: a server from before T-819) is shown as one world,
/// "this server", whose requests name no world.</para>
/// </remarks>
public sealed class AccountFlow
{
    private readonly ClientConfig _config;
    private readonly IAccountTransport? _transport;
    private readonly List<CharacterRecord> _characters = new List<CharacterRecord>();
    private readonly List<WorldRecord> _worlds = new List<WorldRecord>();
    private AccountCall _pending;
    private string? _sessionToken;
    private string? _accountKey;      // the device preference's key of the account signed in (a hash of the username), or null
    private string? _pendingKey;      // the same for a sign-in on its way
    private bool _quiet;              // the request on its way is an automatic refresh of the world list: the screen does not wait for it
    private Action? _afterQuiet;      // what the player asked for while it was on its way
    private AccountScreen _returnScreen = AccountScreen.Worlds;   // where the password and deletion screens lead back to
    private double _now;
    private double _worldsDueAt = double.MaxValue;

    /// <summary>Creates the flow on the sign-in screen. Without a transport every request is unreachable (tests of other things).</summary>
    public AccountFlow(ClientConfig config, IAccountTransport? transport, CharacterCreator? creator = null)
    {
        _config = config;
        _transport = transport;
        Creator = creator;
    }

    /// <summary>The world of a server that has no world list (T-820): its requests name no world, and it is played at the configured address.</summary>
    public static readonly WorldRecord ThisServer = new WorldRecord(string.Empty, string.Empty, null, WorldStatuses.Normal, true, -1);

    /// <summary>What is chosen on the creation screen (T-706), or null (tests of other things).</summary>
    public CharacterCreator? Creator { get; }

    /// <summary>Where the last world played is kept (T-820), or null: nothing is kept.</summary>
    public IWorldChoiceStore? WorldStore { get; set; }

    /// <summary>The screen.</summary>
    public AccountScreen Screen { get; private set; }

    /// <summary>What to tell the player.</summary>
    public AccountNotice Notice { get; private set; }

    /// <summary>The "Account errors" term of the last refusal, for <see cref="AccountNotice.Refused"/>.</summary>
    public string Error { get; private set; } = string.Empty;

    /// <summary>True when the sign-in screen offers to take a deletion back (T-703): the server said the account waits to be erased.</summary>
    public bool KeepOffered { get; private set; }

    /// <summary>True after the first press on the deletion's button: the next one sends it.</summary>
    public bool ConfirmingDeletion { get; private set; }

    /// <summary>Seconds the server asked to wait, or until a deleted account is erased, or 0.</summary>
    public long RetryAfterSeconds { get; private set; }

    /// <summary>True while a request is on its way.</summary>
    public bool Busy { get; private set; }

    /// <summary>True while a request the screen waits for is on its way (not an automatic refresh of the world list): the screen takes no other and says so.</summary>
    public bool Waiting => Busy && !_quiet;

    /// <summary>True while a session token is held.</summary>
    public bool SignedIn => _sessionToken is not null;

    /// <summary>The token for <c>hello</c> and the requests, or null. Never store or log it.</summary>
    public string? SessionToken => _sessionToken;

    /// <summary>How many slots the account has (on each world).</summary>
    public int Slots { get; private set; }

    /// <summary>Shortest character name (the server checks; this is for the hint).</summary>
    public int NameMin { get; private set; }

    /// <summary>Longest character name.</summary>
    public int NameMax { get; private set; }

    /// <summary>The account's characters on <see cref="World"/>, by slot.</summary>
    public IReadOnlyList<CharacterRecord> Characters => _characters;

    /// <summary>The character whose deletion waits for a second press, or null.</summary>
    public string? Deleting { get; private set; }

    /// <summary>Every world the server listed, in its order (T-820).</summary>
    public IReadOnlyList<WorldRecord> Worlds => _worlds;

    /// <summary>True when the server has no world list (T-820): <see cref="Worlds"/> holds <see cref="ThisServer"/> only.</summary>
    public bool NoWorldList { get; private set; }

    /// <summary>The world chosen on the server select, or null when none can be entered.</summary>
    public string? Chosen { get; private set; }

    /// <summary>The world entered (its characters are <see cref="Characters"/>), or null on the sign-in screen and the server select.</summary>
    public WorldRecord? World { get; private set; }

    /// <summary>
    /// Set when the chosen world's address is one this build may not connect to (<see cref="TransportPolicy.Check"/>: plain <c>ws://</c> in a release build, or not an address): the
    /// refusal screen shows until <see cref="ClearRefusal"/>.
    /// </summary>
    public TransportVerdict? AddressRefusal { get; private set; }

    /// <summary>The address to play <see cref="World"/> at: its own, or the configured one when it has none (a single world, or a server without a list).</summary>
    public string PlayAddress => World?.Address is { Length: > 0 } address ? address : _config.ServerUrl;

    /// <summary>True when a character may be made on <see cref="World"/>.</summary>
    public bool CanCreate => World is { } world && CanCreateOn(world);

    /// <summary>Counts changes, so a UI redraws only on one.</summary>
    public int Version { get; private set; }

    /// <summary>True when a world may be entered: any status but <c>closed</c> and <c>offline</c>. A status this build does not know is left to the server.</summary>
    public static bool CanEnter(WorldRecord world) => world.Status != WorldStatuses.Closed && world.Status != WorldStatuses.Offline;

    /// <summary>True when a character may be made on a world: it can be entered and its row says new characters are open.</summary>
    public static bool CanCreateOn(WorldRecord world) => CanEnter(world) && world.NewCharacters;

    /// <summary>
    /// The world chosen when the server select opens: the one last played on this device (<paramref name="stored"/>), else the one that answered (<paramref name="current"/>), else the
    /// first in the list; always one that can be entered, or null when none can.
    /// </summary>
    public static string? DefaultChoice(IReadOnlyList<WorldRecord> worlds, string? stored, string? current)
    {
        foreach (var wanted in new[] { stored, current })
        {
            if (wanted is null) continue;
            for (var i = 0; i < worlds.Count; i++)
                if (worlds[i].Id == wanted && CanEnter(worlds[i])) return worlds[i].Id;
        }
        for (var i = 0; i < worlds.Count; i++)
            if (CanEnter(worlds[i])) return worlds[i].Id;
        return null;
    }

    /// <summary>The device preference's key of an account (T-820): a hash of the username as the server compares it (case does not matter), so the file names no account.</summary>
    public static string AccountKey(string username)
    {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(username.Trim().ToLowerInvariant()));
        var text = new StringBuilder(32);
        for (var i = 0; i < 16; i++) text.Append(hash[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
        return text.ToString();
    }

    /// <summary>Creates an account and signs in.</summary>
    public void Register(string username, string password) => SendCredentials(AccountCall.Register, AccountPaths.Register, username, password);

    /// <summary>Signs in.</summary>
    public void SignIn(string username, string password) => SendCredentials(AccountCall.SignIn, AccountPaths.Login, username, password);

    /// <summary>Signs out: the token is dropped at once, whatever the server answers.</summary>
    public void SignOut()
    {
        if (_sessionToken is null || (Busy && !_quiet)) return;
        var token = _sessionToken;
        Forget();
        Creator?.Reset(); // the next one to sign in starts fresh; a session that ended by itself keeps the choices
        if (Busy) _afterQuiet = () => Send(AccountCall.SignOut, "POST", AccountPaths.Logout, null, token);   // after the refresh on its way, which is then ignored
        else Send(AccountCall.SignOut, "POST", AccountPaths.Logout, null, token);
    }

    /// <summary>Asks for the characters of <see cref="World"/> again.</summary>
    public void Refresh()
    {
        if (_sessionToken is not null) Send(AccountCall.List, "GET", AccountPaths.Characters + WorldQuery(), null, _sessionToken);
    }

    /// <summary>Asks for the world list again (the server select's refresh button); the select shows when it comes.</summary>
    public void ListWorlds()
    {
        if (_sessionToken is null || Busy) return;   // a refresh on its way is as good
        Send(AccountCall.Worlds, "GET", AccountPaths.Worlds, null, _sessionToken);
    }

    /// <summary>Back to the server select from the character list, or after a game ended there (<c>bye wrong_world</c>, <c>bye replaced</c>): the list is asked for again.</summary>
    public void OpenWorlds()
    {
        if (_sessionToken is null || Waiting) return;
        if (Screen is not (AccountScreen.Worlds or AccountScreen.Characters or AccountScreen.Creation)) return;
        World = null;
        _characters.Clear();
        Deleting = null;
        Screen = AccountScreen.Worlds;
        Version++;
        ListWorlds();
    }

    /// <summary>Chooses a world on the server select; one that cannot be entered is not chosen.</summary>
    public void Choose(string id)
    {
        for (var i = 0; i < _worlds.Count; i++)
        {
            if (_worlds[i].Id != id || !CanEnter(_worlds[i]) || Chosen == id) continue;
            Chosen = id;
            Version++;
            return;
        }
    }

    /// <summary>
    /// Enters the chosen world: its characters are asked for and the character list shows when they come. Nothing happens for a world that cannot be entered; a world whose address
    /// this build may not connect to sets <see cref="AddressRefusal"/> instead.
    /// </summary>
    public void EnterWorld()
    {
        if (_sessionToken is null || Screen != AccountScreen.Worlds) return;
        if (Busy && _quiet)
        {
            _afterQuiet = EnterWorld;   // once the refresh on its way has come, with the choice as it then stands
            return;
        }
        if (Busy || Chosen is null || Find(Chosen) is not { } world || !CanEnter(world)) return;
        var verdict = TransportPolicy.Check(world.Address is { Length: > 0 } address ? address : _config.ServerUrl, _config.AllowCleartext);
        if (verdict != TransportVerdict.Allowed)
        {
            AddressRefusal = verdict;
            Version++;
            return;
        }
        World = world;
        _characters.Clear();
        Refresh();
    }

    /// <summary>Leaves the refusal screen of <see cref="AddressRefusal"/>, back to the server select.</summary>
    public void ClearRefusal()
    {
        if (AddressRefusal is null) return;
        AddressRefusal = null;
        Version++;
    }

    /// <summary>Keeps <see cref="World"/> as the account's last world on this device; the session calls it when a character is played there.</summary>
    public void RememberPlayed()
    {
        if (_accountKey is not null && World is { Id.Length: > 0 } world) WorldStore?.Save(_accountKey, world.Id);
    }

    /// <summary>Opens the creation screen with what was chosen there before.</summary>
    public void OpenCreation()
    {
        if (Busy || Screen != AccountScreen.Characters || !CanCreate) return;
        Screen = AccountScreen.Creation;
        ClearNotice();
    }

    /// <summary>Back to the character list; the choices stay.</summary>
    public void CloseCreation()
    {
        if (Busy || Screen != AccountScreen.Creation) return;
        Screen = AccountScreen.Characters;
        ClearNotice();
    }

    /// <summary>Opens the password screen, from the server select or the character list.</summary>
    public void OpenPassword() => OpenAccountScreen(AccountScreen.Password);

    /// <summary>Back to where it was opened; nothing is changed.</summary>
    public void ClosePassword() => CloseAccountScreen(AccountScreen.Password);

    /// <summary>
    /// Asks for a new password. False when nothing was sent because the repeat differs (or another request is on its way). When the server takes it, every session
    /// of the account ends and this client gets a new one.
    /// </summary>
    public bool ChangePassword(string current, string next, string repeat)
    {
        if (Busy || _sessionToken is null) return false;
        if (next != repeat)
        {
            ClearNotice();
            Notice = AccountNotice.PasswordsDiffer;
            return false;
        }
        Send(AccountCall.ChangePassword, "POST", AccountPaths.Password, AccountJson.Write(new ChangePasswordRequest(current, next)), _sessionToken);
        return true;
    }

    /// <summary>Opens the screen that deletes the account, from the server select or the character list.</summary>
    public void OpenDeleteAccount() => OpenAccountScreen(AccountScreen.DeleteAccount);

    /// <summary>Back to where it was opened; nothing is deleted.</summary>
    public void CloseDeleteAccount() => CloseAccountScreen(AccountScreen.DeleteAccount);

    /// <summary>First press: asks again. Second press: asks the server to delete the account (T-703). False while nothing was sent.</summary>
    public bool DeleteAccount(string password)
    {
        if (Busy || _sessionToken is null || Screen != AccountScreen.DeleteAccount) return false;
        if (!ConfirmingDeletion)
        {
            ClearNotice();
            ConfirmingDeletion = true;
            return false;
        }
        Send(AccountCall.DeleteAccount, "POST", AccountPaths.Delete, AccountJson.Write(new DeleteAccountRequest(password)), _sessionToken);
        return true;
    }

    /// <summary>Takes a deletion back and signs in (T-703).</summary>
    public void Keep(string username, string password) => SendCredentials(AccountCall.Keep, AccountPaths.Keep, username, password);

    /// <summary>Creates a character with the chosen look (null: the server's defaults) on <see cref="World"/>; nothing on a world that takes none.</summary>
    public void Create(string name, AppearanceChoice? appearance = null)
    {
        if (_sessionToken is null || (World is { } world && !CanCreateOn(world))) return;
        Send(AccountCall.Create, "POST", AccountPaths.Characters, AccountJson.Write(new CreateCharacterRequest(name, appearance, World?.Id is { Length: > 0 } id ? id : null)), _sessionToken);
    }

    /// <summary>First press: asks whether to delete the character. Second press on the same one: deletes it.</summary>
    public void Delete(string id)
    {
        if (Busy || _sessionToken is null) return;
        if (Deleting != id)
        {
            Deleting = id;
            Version++;
            return;
        }
        Send(AccountCall.Delete, "DELETE", AccountPaths.Characters + "/" + id + WorldQuery(), null, _sessionToken);
    }

    /// <summary>Forgets a deletion that waits for its second press.</summary>
    public void KeepCharacter()
    {
        if (Deleting is null) return;
        Deleting = null;
        Version++;
    }

    /// <summary>
    /// The time, for the world list's own refresh: while the server select shows and nothing is on its way, the list is asked for again every
    /// <see cref="ClientConfig.WorldListRefreshSeconds"/>. Allocates nothing when it is not due.
    /// </summary>
    public void Tick(double wallNow)
    {
        _now = wallNow;
        if (wallNow < _worldsDueAt || Busy || _sessionToken is null || Screen != AccountScreen.Worlds || AddressRefusal is not null) return;
        _worldsDueAt = double.MaxValue;   // set again by the answer
        Send(AccountCall.Worlds, "GET", AccountPaths.Worlds, null, _sessionToken, quiet: true);
    }

    /// <summary>Takes what the transport answered. Allocates nothing when nothing did.</summary>
    public void Update()
    {
        if (_transport is null || !_transport.TryDequeue(out var response)) return;
        Busy = false;
        Version++;
        var quiet = _quiet;
        _quiet = false;
        var after = _afterQuiet;
        _afterQuiet = null;
        Take(_pending, response, quiet);
        after?.Invoke();
    }

    private void Take(AccountCall call, AccountHttpResponse response, bool quiet)
    {
        if (call == AccountCall.SignOut) return; // the session ends here whatever the server said
        if (call == AccountCall.Worlds)
        {
            if (_sessionToken is null || (quiet && Screen != AccountScreen.Worlds)) return;   // signed out, or moved on, meanwhile
            _worldsDueAt = _now + Math.Max(5, _config.WorldListRefreshSeconds);           // the next one, whatever this one was
            if (quiet && Notice == AccountNotice.Unreachable && response.Status is >= 200 and < 300) Notice = AccountNotice.None;   // reached again
        }
        if (response.Status < 200 || response.Status >= 300)
        {
            if (call == AccountCall.Worlds && response.Status == 404 && AccountJson.ReadError(response.Body) is null)
            {
                TakeWorlds(new[] { ThisServer }, null, noList: true);   // a server from before the world list
                return;
            }
            Fail(response);
            return;
        }
        switch (call)
        {
            case AccountCall.Register:
            case AccountCall.SignIn:
            case AccountCall.Keep:
                if (AccountJson.ReadSession(response.Body) is { } session)
                {
                    _sessionToken = session.Token;
                    _accountKey = _pendingKey;
                    ListWorlds();
                }
                else Notice = AccountNotice.Unreachable;
                break;
            case AccountCall.Worlds:
                if (AccountJson.ReadWorlds(response.Body) is { } worlds) TakeWorlds(worlds.Worlds, worlds.Current, noList: false);
                else if (!quiet) Notice = AccountNotice.Unreachable;
                break;
            case AccountCall.List:
                if (AccountJson.ReadCharacters(response.Body) is { } list)
                {
                    Slots = list.Slots;
                    NameMin = list.NameMin;
                    NameMax = list.NameMax;
                    _characters.Clear();
                    _characters.AddRange(list.Characters);
                    Screen = AccountScreen.Characters;
                }
                else Notice = AccountNotice.Unreachable;
                break;
            case AccountCall.DeleteAccount:
                Forget();
                Creator?.Reset();
                Notice = AccountNotice.AccountDeleted;
                RetryAfterSeconds = AccountJson.ReadErasedIn(response.Body) ?? 0;
                KeepOffered = true;
                break;
            case AccountCall.ChangePassword:
                if (AccountJson.ReadSession(response.Body) is { } renewed)
                {
                    _sessionToken = renewed.Token;
                    Screen = _returnScreen;
                    Notice = AccountNotice.PasswordChanged;
                }
                else Notice = AccountNotice.Unreachable; // the old token is dead: the next request says so
                break;
            case AccountCall.Create:
                Creator?.Reset();
                Refresh();
                break;
            case AccountCall.Delete:
                Refresh();
                break;
        }
    }

    private void TakeWorlds(IReadOnlyList<WorldRecord> worlds, string? current, bool noList)
    {
        _worlds.Clear();
        _worlds.AddRange(worlds);
        NoWorldList = noList;
        if (Chosen is null || Find(Chosen) is not { } chosen || !CanEnter(chosen))
            Chosen = DefaultChoice(_worlds, _accountKey is null ? null : WorldStore?.Load(_accountKey), current);
        if (Screen == AccountScreen.SignIn) Screen = AccountScreen.Worlds;
    }

    private WorldRecord? Find(string id)
    {
        for (var i = 0; i < _worlds.Count; i++)
            if (_worlds[i].Id == id) return _worlds[i];
        return null;
    }

    private string WorldQuery() => World is { Id.Length: > 0 } world ? "?" + AccountPaths.WorldParameter + "=" + Uri.EscapeDataString(world.Id) : string.Empty;

    private void OpenAccountScreen(AccountScreen screen)
    {
        if (Waiting || Screen is not (AccountScreen.Worlds or AccountScreen.Characters)) return;
        _returnScreen = Screen;
        Screen = screen;
        ClearNotice();
    }

    private void CloseAccountScreen(AccountScreen screen)
    {
        if (Busy || Screen != screen) return;
        Screen = _returnScreen;
        ClearNotice();
    }

    private void Fail(AccountHttpResponse response)
    {
        if (response.Status == 0 || AccountJson.ReadError(response.Body) is not { } error)
        {
            Notice = AccountNotice.Unreachable;
            return;
        }
        if (error.Error == AccountErrors.InvalidSession)
        {
            Forget();
            Notice = AccountNotice.SessionEnded;
            return;
        }
        if (error.Error == AccountErrors.UnknownWorld && Screen == AccountScreen.Worlds && World is not null) World = null;   // gone since the list: the select stays
        Notice = AccountNotice.Refused;
        Error = error.Error;
        KeepOffered = error.Error == AccountErrors.AccountDeleting || _pending == AccountCall.Keep; // a mistyped password does not take the offer away
        RetryAfterSeconds = error.RetryAfterSeconds;
    }

    private void Forget()
    {
        _sessionToken = null;
        _accountKey = null;
        _characters.Clear();
        _worlds.Clear();
        World = null;
        Chosen = null;
        NoWorldList = false;
        AddressRefusal = null;
        _worldsDueAt = double.MaxValue;
        Deleting = null;
        Screen = AccountScreen.SignIn;
        Version++;
    }

    private void ClearNotice()
    {
        Version++;
        Notice = AccountNotice.None;
        Error = string.Empty;
        RetryAfterSeconds = 0;
        Deleting = null;
        KeepOffered = false;
        ConfirmingDeletion = false;
    }

    private void SendCredentials(AccountCall call, string path, string username, string password)
    {
        if (Busy) return;
        _pendingKey = AccountKey(username);
        Send(call, "POST", path, AccountJson.Write(new CredentialsRequest(username, password)), null);
    }

    private void Send(AccountCall call, string method, string path, byte[]? body, string? token, bool quiet = false)
    {
        if (Busy) return;
        if (!quiet) ClearNotice();
        if (_transport is null || TransportPolicy.AccountBase(_config.ServerUrl, _config.AllowCleartext) is not { } root)
        {
            if (!quiet) Notice = AccountNotice.Unreachable; // Main refuses a bad server address at start-up with a screen; this is the second lock
            return;
        }
        Busy = true;
        _quiet = quiet;
        _pending = call;
        _transport.Send(new AccountHttpRequest(call, method, root + path, body, token));
    }
}
