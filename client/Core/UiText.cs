using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Client.Core.Accounts;
using Game.Client.Core.Net;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Client.Core;

/// <summary>
/// The client's own words: the only place UI text is written (T-211, ADR-002 row 120: see ARCHITECTURE §7.4), so a later translation has one table to replace. Names of game things never
/// come from here; they come from the bundle by <c>display_key</c>.
/// </summary>
public static class UiText
{
    /// <summary>The login button.</summary>
    public const string Play = "Play";

    /// <summary>The logout button.</summary>
    public const string Logout = "Log out";

    /// <summary>The death screen's title.</summary>
    public const string YouDied = "You died";

    /// <summary>The respawn button.</summary>
    public const string Respawn = "Respawn";

    /// <summary>The button that leaves a stop for the login screen.</summary>
    public const string BackToLogin = "Back to login";

    /// <summary>The update button.</summary>
    public const string GoToStore = "Get the update";

    /// <summary>The screen when the packed bundle has another format.</summary>
    public static string BundleRefused(int version) =>
        "This build cannot read its game data (format " + version.ToString(CultureInfo.InvariantCulture) + "). Please update the app.";

    /// <summary>The screen when the packed bundle cannot be read at all.</summary>
    public const string BundleCorrupt = "The game data in this build is damaged. Please reinstall the app.";

    /// <summary>The screen when the server names a map the bundle does not have.</summary>
    public const string MapMissing = "This build does not know the map you are on. Please update the app.";

    /// <summary>The screen when a release build is pointed at a plain <c>ws://</c> server (ARCHITECTURE §10).</summary>
    public const string CleartextRefused = "This build only connects over a secure connection (wss://). The server address in this build is not secure. Please update the app.";

    /// <summary>The screen when the server address is not a <c>ws://</c> or <c>wss://</c> URL.</summary>
    public const string ServerAddressInvalid = "The server address in this build is not valid. Please update the app.";

    /// <summary>The refusal screen's text for a verdict that is not <see cref="TransportVerdict.Allowed"/>.</summary>
    public static string TransportRefused(TransportVerdict verdict) => verdict == TransportVerdict.CleartextRefused ? CleartextRefused : ServerAddressInvalid;

    /// <summary>The line for a connection notice.</summary>
    public static string Notice(ConnectionNotice notice) => Notice(notice, null);

    /// <summary>The line for a connection notice; <paramref name="seconds"/> is how long a ban had left (T-806; null: it has no end).</summary>
    public static string Notice(ConnectionNotice notice, long? seconds)
    {
        switch (notice)
        {
            case ConnectionNotice.Banned: return Banned(seconds);
            case ConnectionNotice.Maintenance: return "The server is closed for maintenance. Please try again later.";
            case ConnectionNotice.WrongWorld: return "That character lives on another server. Pick its server, then play it.";   // T-819, T-820: back at the server select
            case ConnectionNotice.Reconnecting: return "Connection lost. Reconnecting...";
            case ConnectionNotice.SessionExpired: return "You were away too long. Please log in again.";
            case ConnectionNotice.ResumeFailed: return "Your session has ended. Please log in again.";
            case ConnectionNotice.ResumeRateLimited: return "Too many reconnect attempts. Please log in again.";
            case ConnectionNotice.LoginRefused: return "The server refused this login.";
            case ConnectionNotice.ServerFull: return "The server is full. Please try again soon.";
            case ConnectionNotice.LoadFailed: return "Your character could not be loaded. Nothing was lost. Please try again later.";
            case ConnectionNotice.SavePending: return "Your character is still being saved. Please try again in a moment.";
            case ConnectionNotice.SaveLost: return "The server lost touch with your character's save. Please log in again.";
            case ConnectionNotice.SessionEnded: return "You were signed out from another device, or your password was changed.";
            case ConnectionNotice.Kicked: return "A game master ended your session. Please sign in again.";
            case ConnectionNotice.ConnectionFailed: return "Could not reach the server.";
            case ConnectionNotice.UpdateRequired: return "A new version is required to play. Please update the app.";
            case ConnectionNotice.Replaced: return "Your account is now playing on another device or server, so this game has ended.";   // T-820: across worlds too
            case ConnectionNotice.LoggedOut: return "You have logged out.";
            case ConnectionNotice.ServerShutdown: return "The server is restarting. Trying again soon...";
            default: return string.Empty;
        }
    }

    /// <summary>The longest line <see cref="Notice(ConnectionNotice, long?)"/> can return, for the layout check (T-806: a ban's line is the longest).</summary>
    public static string LongestNotice
    {
        get
        {
            var longest = Banned(9_999L * 86_400);
            foreach (ConnectionNotice notice in Enum.GetValues(typeof(ConnectionNotice)))
                if (Notice(notice, null).Length > longest.Length) longest = Notice(notice, null);
            return longest;
        }
    }

    /// <summary>
    /// A ban's line (T-806): how long is left, or that it has no end, and where to turn. Staff's reason is never shown: it is written for staff and may name others.
    /// </summary>
    public static string Banned(long? seconds) => seconds is { } left && left > 0
        ? "This account is banned for " + BanTime(left) + ". If you think this is a mistake, contact support."
        : "This account is banned. If you think this is a mistake, contact support.";

    /// <summary>How long a ban has left, in its largest whole unit, rounded up: "3 days", "an hour", "12 minutes".</summary>
    public static string BanTime(long seconds)
    {
        if (seconds >= 86_400) return Plural((seconds + 86_399) / 86_400, "day");
        if (seconds >= 3_600) return Plural((seconds + 3_599) / 3_600, "hour");
        return Plural(Math.Max(1, (seconds + 59) / 60), "minute");
    }

    private static string Plural(long n, string unit) => n == 1 ? (unit == "hour" ? "an hour" : "a " + unit) : n.ToString(CultureInfo.InvariantCulture) + " " + unit + "s";

    /// <summary>An <c>announcement</c> on the HUD (T-806): staff's words as they wrote them, or when maintenance ends the games.</summary>
    public static string Announcement(string kind, string? text, long? inSeconds)
    {
        if (kind == AnnouncementKinds.Maintenance)
            return inSeconds is { } left && left > 0
                ? "The server closes for maintenance in " + BanTime(left) + ". Your character is saved."
                : "The server closes for maintenance now. Your character is saved.";
        return text ?? string.Empty;   // staff's words as they wrote them, on a line of their own
    }

    /// <summary>The longest announcement line, for the layout check: the most staff may write, in ordinary words (as the long names of the other samples are).</summary>
    public static string LongestAnnouncement
    {
        get
        {
            const string words = "The northern bridge closes for repairs at noon today; travellers should take the ferry from the harbour until the evening bell. ";
            var text = string.Concat(System.Linq.Enumerable.Repeat(words, 2)).Substring(0, AnnouncementKinds.MaxTextLength).TrimEnd();
            return Announcement(AnnouncementKinds.Staff, text, null);
        }
    }

    /// <summary>The flash line when staff gave or took items or currency (T-806).</summary>
    public const string StaffChangedItems = "A game master changed your items.";

    /// <summary>T-801: a development server reloaded content this build shows differently.</summary>
    public const string ContentChanged = "Content changed on the server. Restart the game to see it.";

    // ---- chat (T-901) ----

    /// <summary>The HUD button that opens the chat, and the panel's title.</summary>
    public const string Chat = "Chat";

    /// <summary>The chat button when lines came that were not read.</summary>
    public const string ChatUnread = "Chat •";

    /// <summary>The send button.</summary>
    public const string ChatSend = "Send";

    /// <summary>The text field's hint.</summary>
    public const string ChatHint = "Say something";

    /// <summary>The whisper target field's hint.</summary>
    public const string ChatWhisperHint = "Name";

    /// <summary>The line's action buttons.</summary>
    public const string ChatReport = "Report";

    /// <summary>Blocks the line's sender.</summary>
    public const string ChatBlock = "Block";

    /// <summary>Takes a block back.</summary>
    public const string ChatUnblock = "Unblock";

    /// <summary>Whispers back to the line's sender.</summary>
    public const string ChatReply = "Whisper";

    /// <summary>A whisper with no name to send it to.</summary>
    public const string ChatNoWhisperTarget = "Type the name of the one you whisper to.";

    /// <summary>A report was stored.</summary>
    public const string ChatReported = "Thank you. The line was reported to the game masters.";

    /// <summary>The channel switch's text: the channel the next line goes to.</summary>
    public static string ChatChannel(string channel) => channel switch
    {
        ChatChannels.Map => "Map",
        ChatChannels.Whisper => "Whisper",
        ChatChannels.Party => "Party",
        ChatChannels.Guild => "Guild",
        ChatChannels.System => "Server",
        _ => channel,
    };

    /// <summary>
    /// Who said a line, drawn apart from its text: "Ada", "Ada > Bo" (a whisper), "Server" for the server's lines. Only the server's name and channel go in it, never anything the sender
    /// typed.
    /// </summary>
    public static string ChatSpeaker(string channel, string name, string? to) => channel switch
    {
        ChatChannels.System => ChatChannel(ChatChannels.System),
        ChatChannels.Whisper => name + " > " + to,
        _ => name,
    };

    /// <summary>Why the server refused a chat line, block, unblock or report.</summary>
    public static string ChatRefused(string reason, long? retryAfterSeconds, string? to) => reason switch
    {
        ChatReasons.Muted => retryAfterSeconds is { } left ? "A game master muted you. You can talk again in " + BanTime(left) + "." : "A game master muted you.",
        ChatReasons.RateLimited => retryAfterSeconds is { } wait ? "You are talking too fast. Wait " + BanTimeSeconds(wait) + "." : "You are talking too fast.",
        ChatReasons.NotOnline => (to is { Length: > 0 } ? to : "That character") + " is not online.",
        ChatReasons.InvalidTarget => "You cannot do that to yourself.",
        ChatReasons.Empty => "There is nothing to send.",
        ChatReasons.TooLong => "That line is too long.",
        ChatReasons.InvalidChannel => "You cannot talk there.",
        ChatReasons.UnknownCharacter => "Nobody has that name.",
        ChatReasons.AlreadyBlocked => (to ?? "That character") + " is blocked already.",
        ChatReasons.NotBlocked => (to ?? "That character") + " is not blocked.",
        ChatReasons.BlockLimit => "You block as many characters as you can.",
        ChatReasons.UnknownLine => "That line can no longer be reported.",
        ChatReasons.AlreadyReported => "You reported that line already.",
        _ => "Chat is not available right now. Try again later.",   // unavailable, and anything newer
    };

    // ---- duo (T-1019): plain and friendly; a duo is two colleagues who team up ----

    /// <summary>The party panel's button that opens the duo panel, and the duo panel's heading.</summary>
    public const string Duo = "Duo";

    /// <summary>The duo panel's page with the bond.</summary>
    public const string DuoBondPage = "Bond";

    /// <summary>The duo panel's page with the own profile card.</summary>
    public const string DuoCardPage = "Card";

    /// <summary>The duo panel's page with the discover list.</summary>
    public const string DuoFindPage = "Find";

    /// <summary>The bond page without a bond.</summary>
    public const string DuoNone = "No duo yet. Fill in your card, then find a duo or ask someone by name.";

    /// <summary>The bond page's name field.</summary>
    public const string DuoNameHint = "Name";

    /// <summary>Ask someone to be one's duo.</summary>
    public const string DuoAsk = "Ask";

    /// <summary>Accept an ask.</summary>
    public const string DuoAccept = "Team up";

    /// <summary>Decline an ask.</summary>
    public const string DuoDecline = "No";

    /// <summary>The daily check-in with the partner.</summary>
    public const string DuoCheckIn = "Check in";

    /// <summary>The button that starts breaking the bond.</summary>
    public const string DuoBreak = "Break Bond";

    /// <summary>The one confirmation's yes.</summary>
    public const string DuoBreakYes = "Yes, break it";

    /// <summary>The one confirmation's no.</summary>
    public const string DuoBreakNo = "Keep it";

    /// <summary>Store the card.</summary>
    public const string DuoSave = "Save card";

    /// <summary>An unlock the bond's level has not reached, on its button.</summary>
    public const string DuoLocked = "Locked";

    /// <summary>The teleport's button when it may be used.</summary>
    public const string DuoGo = "Go";

    /// <summary>The revive's button when it may be used.</summary>
    public const string DuoReviveNow = "Revive";

    /// <summary>The shared-EXP status's state once unlocked: it needs no button.</summary>
    public const string DuoStatusOn = "On when near";

    /// <summary>The discover list with nobody on it.</summary>
    public const string DuoListEmpty = "Nobody is looking for a duo right now. Turn on Looking for Duo on your card so others find you.";

    /// <summary>The discover list before the server answered.</summary>
    public const string DuoListLoading = "Looking...";

    /// <summary>The discover list's page buttons.</summary>
    public const string DuoPrevious = "Back";

    /// <summary>The discover list's next page.</summary>
    public const string DuoNext = "More";

    /// <summary>A card field nobody filled in.</summary>
    public const string DuoNotSaid = "not said";

    /// <summary>The ask prompt, e.g. <c>Ada asks to be your duo (25 s)</c>.</summary>
    public static string DuoAsked(string name, int secondsLeft) =>
        name + " asks to be your duo (" + Math.Max(0, secondsLeft).ToString(CultureInfo.InvariantCulture) + " s)";

    /// <summary>A picker of the card page: the field and what it is set to, e.g. <c>Playstyle: Chill lang</c>. A tap moves it to the next choice.</summary>
    public static string DuoField(string field, string? value) => field + ": " + (value ?? DuoNotSaid);

    /// <summary>The card page's field names.</summary>
    public const string DuoPlaystyle = "Playstyle";

    /// <summary>The shift field.</summary>
    public const string DuoShift = "Shift";

    /// <summary>The voice chat field.</summary>
    public const string DuoVoice = "Voice chat";

    /// <summary>The looking-for-duo switch: its state in words, never colour alone.</summary>
    public static string DuoLooking(bool on) => "Looking for Duo: " + (on ? "On" : "Off");

    /// <summary>A department tag's toggle: a text mark and the name.</summary>
    public static string DuoTag(string name, bool on) => (on ? "[x] " : "[ ] ") + name;

    /// <summary>The line over the tags, e.g. <c>Departments (2 of 3)</c>.</summary>
    public static string DuoTagsTitle(int chosen, int max) =>
        "Departments (" + chosen.ToString(CultureInfo.InvariantCulture) + " of " + max.ToString(CultureInfo.InvariantCulture) + ")";

    /// <summary>A card in one line for the discover list: what it says, in the fields' order; a card that says nothing reads so.</summary>
    public static string DuoCardLine(string? playstyle, string? shift, string? voice, IReadOnlyList<string> tags)
    {
        var parts = new List<string>();
        if (playstyle is { Length: > 0 }) parts.Add(playstyle);
        if (shift is { Length: > 0 }) parts.Add(shift);
        if (voice is { Length: > 0 }) parts.Add("Voice: " + voice);
        if (tags.Count > 0) parts.Add(string.Join(", ", tags));
        return parts.Count == 0 ? "Card not filled in" : string.Join(" · ", parts);
    }

    /// <summary>The discover list's heading, e.g. <c>Looking for Duo, page 2</c>.</summary>
    public static string DuoListTitle(int page) => "Looking for Duo, page " + (page + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>The partner's line, e.g. <c>Bo: Lunch Buddies (level 2)</c>.</summary>
    public static string DuoPartner(string name, string? levelName, int level) =>
        name + ": " + (levelName is { Length: > 0 } ? levelName + " (level " + level.ToString(CultureInfo.InvariantCulture) + ")" : "level " + level.ToString(CultureInfo.InvariantCulture));

    /// <summary>Where the partner is, under its name: its map (the bundle's name), fallen, or not playing.</summary>
    public static string DuoWhere(bool online, bool dead, string? mapName, bool sameMap) =>
        !online ? "Not playing now" : dead ? "Fallen" + (sameMap ? ", on this map" : mapName is { Length: > 0 } ? ", " + mapName : string.Empty) : sameMap ? "On this map" : mapName ?? "Elsewhere";

    /// <summary>The affinity under its bar, e.g. <c>Affinity 120 / 300</c>; at the last level only the number.</summary>
    public static string DuoAffinity(long affinity, long? nextAt) =>
        "Affinity " + affinity.ToString(CultureInfo.InvariantCulture) + (nextAt is { } next ? " / " + next.ToString(CultureInfo.InvariantCulture) : " (top level)");

    /// <summary>Today's points and the check-in, e.g. <c>Today 14 / 60. Checked in.</c></summary>
    public static string DuoToday(int today, int cap, bool checkedIn) =>
        "Today " + today.ToString(CultureInfo.InvariantCulture) + " / " + cap.ToString(CultureInfo.InvariantCulture) + (checkedIn ? ". Checked in." : ". Not checked in yet.");

    /// <summary>An unlock's line, e.g. <c>Sabay Uwi (level 3)</c>.</summary>
    public static string DuoUnlock(string name, int level) => name + " (level " + level.ToString(CultureInfo.InvariantCulture) + ")";

    /// <summary>What an unlock is, under its name.</summary>
    public static string DuoUnlockAbout(string kind) => kind switch
    {
        DuoUnlocks.ExpStatus => "A little more EXP while you two are near.",
        DuoUnlocks.Teleport => "Travel to your duo, on maps you have been to.",
        DuoUnlocks.Revive => "Get your fallen duo back up when you stand close.",
        _ => string.Empty,
    };

    /// <summary>The wait before a new bond, e.g. <c>You can team up again in 45m.</c>; empty when there is none.</summary>
    public static string DuoRebond(double seconds) => EventLeft(seconds) is { Length: > 0 } left ? "You can team up again in " + left + "." : string.Empty;

    /// <summary>The one confirmation before a bond is broken.</summary>
    public static string DuoBreakConfirm(string name) => "Break the bond with " + name + "? Affinity is lost. Nothing else changes.";

    /// <summary>The words of a "Duo notices" term, e.g. <c>You and Bo are a duo now.</c></summary>
    public static string DuoNotice(string notice, string? name) => notice switch
    {
        DuoNotices.AskSent => "Asked " + (name ?? "them") + " to be your duo.",
        DuoNotices.Declined => (name ?? "They") + " said no.",
        DuoNotices.Expired => "The duo ask ran out.",
        DuoNotices.Bonded => "You and " + (name ?? "your partner") + " are a duo now.",
        DuoNotices.Broken => name is { Length: > 0 } ? "Your bond with " + name + " is over." : "Your bond is over.",
        DuoNotices.CheckedIn => "Checked in with " + (name ?? "your duo") + ".",
        DuoNotices.LevelUp => "Your bond is now " + (name ?? "a level higher") + ".",
        DuoNotices.CardSaved => "Card saved.",
        _ => "Your duo changed.",
    };

    /// <summary>The words of a "Duo reasons" term (a <c>duo_refused</c>); <paramref name="intent"/> says what was asked for.</summary>
    public static string DuoRefused(string intent, string reason, long? retryAfterSeconds, string? name) => reason switch
    {
        DuoReasons.NotOnline => (name is { Length: > 0 } ? name : "That character") + " is not online.",
        DuoReasons.InvalidTarget => "You cannot team up with yourself.",
        DuoReasons.AlreadyBonded => "One of you has a duo already.",
        DuoReasons.AskPending => "There is an ask waiting for an answer first.",
        DuoReasons.NoAsk => "That ask is no longer there.",
        DuoReasons.Cooldown => retryAfterSeconds is { } wait ? "You can team up again in " + BanTimeSeconds(wait) + "." : "It is too soon after a broken bond.",
        DuoReasons.NotBonded => "You have no duo.",
        DuoReasons.InvalidCard => "That card has a choice the game does not know.",
        DuoReasons.Locked => "Your bond's level has not unlocked that yet.",
        DuoReasons.PartnerAway => "Your duo is not playing now.",
        DuoReasons.TooFar => "Your duo is too far away.",
        DuoReasons.Dead => intent == MessageTypes.DuoCheckIn ? "Both of you must be standing." : "You cannot do that while fallen.",
        DuoReasons.NotDead => "Your duo is fine.",
        DuoReasons.InCombat => "Not while you are fighting.",
        DuoReasons.UnreachedMap => "You have not been to that map yet.",
        DuoReasons.Instance => "Your duo is in a dungeon. Walk in.",
        DuoReasons.AlreadyThere => "You are with your duo already.",
        DuoReasons.OnCooldown => retryAfterSeconds is { } left ? "Ready again in " + BanTimeSeconds(left) + "." : "Not ready yet.",
        DuoReasons.RateLimited => retryAfterSeconds is { } slow ? "Too fast. Wait " + BanTimeSeconds(slow) + "." : "Too fast.",
        _ => "Duo is not available right now.",
    };

    // ---- party (T-902) ----

    /// <summary>The chat panel's button that opens the party panel (the HUD has no room for one of its own).</summary>
    public const string Party = "Party";

    /// <summary>The party panel's heading while in no party.</summary>
    public const string PartyNone = "No party. Invite someone by name, or tap a player.";

    /// <summary>The party panel's name field.</summary>
    public const string PartyNameHint = "Name";

    /// <summary>The invite button beside the name field.</summary>
    public const string PartyInvite = "Invite";

    /// <summary>The button that invites the player tapped in the world.</summary>
    public const string PartyInviteTapped = "Invite tapped player";

    /// <summary>Leave the party.</summary>
    public const string PartyLeave = "Leave";

    /// <summary>The leader's button that takes a member out.</summary>
    public const string PartyKick = "Kick";

    /// <summary>The leader's button that hands the leader over.</summary>
    public const string PartyLead = "Lead";

    /// <summary>Accept an invite.</summary>
    public const string PartyAccept = "Join";

    /// <summary>Decline an invite.</summary>
    public const string PartyDecline = "No";

    /// <summary>The mark before the leader's name.</summary>
    public const string PartyLeaderMark = "★ ";

    /// <summary>The party panel's heading, e.g. <c>Party (3 / 5)</c>.</summary>
    public static string PartyTitle(int members, int max) =>
        "Party (" + members.ToString(CultureInfo.InvariantCulture) + (max > 0 ? " / " + max.ToString(CultureInfo.InvariantCulture) : string.Empty) + ")";

    /// <summary>The invite prompt, e.g. <c>Ada invites you to a party (25 s)</c>.</summary>
    public static string PartyInvited(string name, int secondsLeft) =>
        name + " invites you to a party (" + Math.Max(0, secondsLeft).ToString(CultureInfo.InvariantCulture) + " s)";

    /// <summary>Where a member is, under its name: its map (the bundle's name), dead, away, or not known yet.</summary>
    public static string PartyWhere(bool known, bool away, bool dead, string? mapName, bool sameMap) =>
        !known ? "..." : away ? "Away" : dead ? "Fallen" + (sameMap ? string.Empty : ", " + mapName) : sameMap ? "Here" : mapName ?? "Elsewhere";

    /// <summary>A member's line in the panel: the leader's mark, its name, and (you) for this character.</summary>
    public static string PartyMemberName(string name, bool leader, bool mine) => (leader ? PartyLeaderMark : string.Empty) + name + (mine ? " (you)" : string.Empty);

    /// <summary>A mark at the screen's edge for a member off the screen: an arrow toward it and its name.</summary>
    public static string PartyMark(string arrow, string name) => arrow + " " + name;

    /// <summary>The longest map name the layout check puts in the party panel.</summary>
    public const string LongestMapNameSample = "Extraordinarily Long Map Name of the North";

    /// <summary>The words of a "Party notices" term, e.g. <c>Bo joined the party.</c></summary>
    public static string PartyNotice(string notice, string? name) => notice switch
    {
        PartyNotices.InviteSent => "Invite sent to " + (name ?? "them") + ".",
        PartyNotices.Declined => (name ?? "They") + " said no.",
        PartyNotices.Expired => "The party invite ran out.",
        PartyNotices.Joined => (name ?? "Someone") + " joined the party.",
        PartyNotices.Left => (name ?? "Someone") + " left the party.",
        PartyNotices.Kicked => (name ?? "Someone") + " was taken out of the party.",
        PartyNotices.Leader => (name ?? "Someone") + " leads the party now.",
        PartyNotices.Disbanded => "The party has ended.",
        _ => "The party changed.",
    };

    /// <summary>The words of a "Party reasons" term (a <c>party_refused</c>).</summary>
    public static string PartyRefused(string reason, long? retryAfterSeconds, string? name) => reason switch
    {
        PartyReasons.NotOnline => (name is { Length: > 0 } ? name : "That character") + " is not online.",
        PartyReasons.InvalidTarget => "You cannot do that to yourself.",
        PartyReasons.Full => "The party is full.",
        PartyReasons.AlreadyInParty => (name is { Length: > 0 } ? name + " is" : "You are") + " in a party already.",
        PartyReasons.InvitePending => (name is { Length: > 0 } ? name : "That character") + " has an invite to answer first.",
        PartyReasons.NotLeader => "Only the party's leader can do that.",
        PartyReasons.NotInParty => "That is not in your party.",
        PartyReasons.NoInvite => "That invite is no longer there.",
        PartyReasons.RateLimited => retryAfterSeconds is { } wait ? "Too many invites. Wait " + BanTimeSeconds(wait) + "." : "Too many invites.",
        _ => "The party is not available right now.",
    };

    // ---- risk modes and the pouch (T-1023) ----

    /// <summary>The bag's button that opens the risk panel when the game has more than one mode; with one mode the button wears its name.</summary>
    public const string RiskButton = "Modes";

    /// <summary>Switch the row's mode on (opens the confirmation).</summary>
    public const string RiskSwitchOn = "Switch on";

    /// <summary>Switch the mode off.</summary>
    public const string RiskSwitchOff = "Switch off";

    /// <summary>The confirmation's yes.</summary>
    public const string RiskConfirm = "I accept the risk";

    /// <summary>Beside the name of the mode that is on.</summary>
    public const string RiskOn = "ON";

    /// <summary>Under the pouch's heading, always: what happens to it.</summary>
    public const string RiskPouchRule = "Lost if you die. Banked when you stand in a safe zone.";

    /// <summary>The pouch with nothing in it.</summary>
    public const string RiskPouchEmpty = "Nothing in it yet.";

    /// <summary>The panel before the server has said which modes there are.</summary>
    public const string RiskNone = "Nothing to switch on here.";

    /// <summary>The confirmation's question, over the mode's own risk text.</summary>
    public static string RiskAsk(string mode) => "Switch " + mode + " on?";

    /// <summary>The pouch's heading: its name and how many of its item slots are used.</summary>
    public static string RiskPouchTitle(string pouch, int used, int slots) => pouch + " (" + used + "/" + slots + ")";

    /// <summary>One line of the pouch.</summary>
    public static string RiskPouchLine(string item, int quantity) => item + " x" + quantity;

    /// <summary>The wait before the next switch, on the row's button.</summary>
    public static string RiskWait(int seconds) => "Wait " + Math.Max(1, seconds) + " s";

    /// <summary>The words of a "Risk notices" term (a <c>risk</c> message's notice); empty for one that needs no line (a pick-up into the pouch).</summary>
    public static string RiskNotice(string notice, string? reason, Game.Shared.Protocol.RiskModeRecord? mode)
    {
        var name = mode?.Name ?? "The mode";
        var pouch = mode?.PouchName ?? "The pouch";
        return notice switch
        {
            RiskNotices.On => name + " is on. Loot goes to: " + pouch + ".",
            RiskNotices.Off => name + " is off. Bank the pouch in a safe zone.",
            RiskNotices.Ended => name + " has ended.",
            RiskNotices.Banked => pouch + ": banked into your bag.",
            RiskNotices.BankRefused => reason == ItemReasons.TooHeavy ? pouch + ": too heavy to bank it all." : pouch + ": your bag is full. The rest stays.",
            RiskNotices.Lost => "You died. " + pouch + " is lost.",
            _ => string.Empty,
        };
    }

    /// <summary>Why a switch was refused (a "Risk reasons" term).</summary>
    public static string RiskRefused(string reason) => reason switch
    {
        RiskReasons.SafeZone => "Not in a safe zone. Step outside first.",
        RiskReasons.InCombat => "Not in the middle of a fight.",
        RiskReasons.OnCooldown => "Too soon. Wait a moment.",
        RiskReasons.AlreadyOn => "It is already on.",
        RiskReasons.NotOn => "It is not on.",
        RiskReasons.NotHere => "Not during a guild war's match.",
        _ => "That cannot be switched now.",
    };

    // ---- vending stalls (T-1024) ----

    /// <summary>The stall window's heading while a stall is put together.</summary>
    public const string StallSetupTitle = "Set up your stall";

    /// <summary>The stall window's heading while the own stall is open.</summary>
    public const string StallOwnTitle = "Your stall is open";

    /// <summary>Opens the stall with the list put together.</summary>
    public const string StallOpenButton = "Open stall";

    /// <summary>Closes the own stall.</summary>
    public const string StallCloseButton = "Close stall";

    /// <summary>Buys the chosen units of a listing.</summary>
    public const string StallBuyButton = "Buy";

    /// <summary>The price field of a line being listed.</summary>
    public const string StallPriceHint = "Price";

    /// <summary>Nothing in the bag can be listed.</summary>
    public const string StallNothingToList = "Nothing you carry can be sold here.";

    /// <summary>The stall being looked at has closed.</summary>
    public const string StallHasClosed = "This stall has closed.";

    /// <summary>What a seller reads under its open stall: how to come back to the window, and that the stall outlives the session.</summary>
    public const string StallOwnHint = "It keeps selling after you log out. Tap your character to see it again.";

    /// <summary>What a seller reads while putting its list together: where a stall may open, and how to get the window back.</summary>
    public const string StallSetupHint = "Stand in a stall area to open. Tap your character to see this list again.";

    /// <summary>The words of a "Stall signs" term, as the sign over a stall and its window show them.</summary>
    public static string StallSign(string? sign) => sign switch
    {
        StallSigns.Gear => "Gear",
        StallSigns.Supplies => "Supplies",
        StallSigns.Materials => "Materials",
        StallSigns.Cards => "Cards",
        _ => "Sari-Sari",
    };

    /// <summary>The button that picks the sign, e.g. <c>Sign: Gear</c>.</summary>
    public static string StallSignButton(string sign) => "Sign: " + StallSign(sign);

    /// <summary>The heading of another player's stall, e.g. <c>Ada's stall (Gear)</c>.</summary>
    public static string StallTitle(string name, string sign) => name + "'s stall (" + StallSign(sign) + ")";

    /// <summary>The server's rules of opening a stall in one line: the fee, the tax, how many listings, the highest price, and how long it stands alone.</summary>
    public static string StallRules(Game.Shared.Protocol.StallRulesRecord rules, string currencyName) =>
        "Fee " + rules.Fee.ToString(CultureInfo.InvariantCulture) + " " + currencyName + " · tax " + rules.TaxPercent.ToString(CultureInfo.InvariantCulture) + "% of each sale · up to "
        + rules.MaxListings.ToString(CultureInfo.InvariantCulture) + " items, " + rules.MaxPrice.ToString(CultureInfo.InvariantCulture) + " each at most · stays open "
        + StallHours(rules.OfflineSeconds) + " after you log out";

    private static string StallHours(int seconds) => seconds >= 3600 ? (seconds / 3600).ToString(CultureInfo.InvariantCulture) + " h" : Math.Max(1, seconds / 60).ToString(CultureInfo.InvariantCulture) + " min";

    /// <summary>How many lines are listed, e.g. <c>3 / 12 listed</c>.</summary>
    public static string StallListed(int listed, int most) => listed.ToString(CultureInfo.InvariantCulture) + " / " + most.ToString(CultureInfo.InvariantCulture) + " listed";

    /// <summary>The units picked of a line, e.g. <c>2 / 5</c>.</summary>
    public static string StallQuantity(int chosen, int of) => chosen.ToString(CultureInfo.InvariantCulture) + " / " + of.ToString(CultureInfo.InvariantCulture);

    /// <summary>One listing, e.g. <c>Iron Blade +4 [1] x1 · 900 each</c>; the item part is the trade window's line.</summary>
    public static string StallLine(string itemLine, long price) => itemLine + " · " + price.ToString(CultureInfo.InvariantCulture) + " each";

    /// <summary>What the stall holds for its owner, e.g. <c>Held for you: 855 pesos</c>.</summary>
    public static string StallHeld(long proceeds, string currencyName) => "Held for you: " + proceeds.ToString(CultureInfo.InvariantCulture) + " " + currencyName;

    /// <summary>The longest listing a stall window may show, for the layout check.</summary>
    public static string LongestStallLine => StallLine(LongestTradeLineWithCrafter, Game.Shared.Shop.ShopRules.MaxUnitPrice);

    /// <summary>The words of a "Stall notices" term (a <c>stall</c> message's notice), with its "Stall ends" reason and its amount.</summary>
    public static string StallNotice(string notice, string? reason, long amount, string currencyName)
    {
        var money = amount.ToString(CultureInfo.InvariantCulture) + " " + currencyName;
        return notice switch
        {
            StallNotices.Opened => amount > 0 ? "Your stall is open. Fee paid: " + money + "." : "Your stall is open.",
            StallNotices.Sold => "Sold! " + money + " held at your stall.",
            StallNotices.Collected => "Collected " + money + " from your stall.",
            StallNotices.Closed => StallEnded(reason) + (amount > 0 ? " Collected " + money + "." : string.Empty),
            _ => string.Empty,
        };
    }

    /// <summary>The words of a "Stall ends" term.</summary>
    public static string StallEnded(string? reason) => reason switch
    {
        StallEnds.SoldOut => "Your stall sold out and closed.",
        StallEnds.Expired => "Your stall closed: its shift without you was over.",
        StallEnds.Left => "Your stall closed when you left the area.",
        StallEnds.Dead => "Your stall closed: you were knocked out.",
        StallEnds.Zone => "Your stall closed: it was moved out of the stall area.",
        StallEnds.Restart => "Your stall closed while you were away.",
        _ => "Your stall is closed.",
    };

    /// <summary>Why a stall intent was refused (a "Stall reasons" term).</summary>
    public static string StallRefused(string reason) => reason switch
    {
        StallReasons.ServiceRequired => "Use the stall skill first.",
        StallReasons.NotInStallZone => "Stand in a stall area to open a stall.",
        StallReasons.CellTaken => "Another stall stands here. Pick the next spot.",
        StallReasons.LevelTooLow => "Your level is too low to open a stall.",
        StallReasons.AlreadyOpen => "Your own stall is open.",
        StallReasons.NotOpen => "You have no stall open.",
        StallReasons.InCombat => "Not in the middle of a fight.",
        StallReasons.RiskOn => "Switch your risk mode off first.",
        StallReasons.Dead => "You are knocked out.",
        StallReasons.InvalidSign => "That sign is not available.",
        StallReasons.DuplicateItem => "That item is listed twice.",
        StallReasons.NoListings => "List something first.",
        StallReasons.TooManyListings => "Too many items for one stall.",
        StallReasons.InvalidQuantity => "That quantity is not available.",
        StallReasons.InvalidPrice => "That price is not allowed.",
        StallReasons.StallValueLimit => "The stall is worth too much in all. Lower a price or list less.",
        StallReasons.ItemGone => "That is gone.",
        StallReasons.ItemEquipped => "Take it off before selling it.",
        StallReasons.NotTradeable => "That cannot be sold.",
        StallReasons.CannotAfford => "You cannot afford that.",
        StallReasons.StallClosed => "That stall is closed.",
        StallReasons.Stale => "The stall changed. Look again.",
        StallReasons.TooFar => "Step closer to the stall.",
        StallReasons.OwnStall => "That is your own stall.",
        StallReasons.Blocked => "This stall is not serving you.",
        StallReasons.CannotTrade => "You cannot buy from this seller.",
        StallReasons.InventoryFull => "Your bag is full.",
        StallReasons.TooHeavy => "That is too heavy for you to carry.",
        StallReasons.CurrencyFull => "The seller cannot take more money right now.",
        StallReasons.RateLimited => "Too fast. Wait a moment.",
        _ => "The stall could not do that.",
    };

    // ---- channels of a hub map (T-1025) ----

    /// <summary>The chat panel's button that opens the channel list; shown on a map with channels only.</summary>
    public const string ChannelButton = "Channel";

    /// <summary>The channel panel's heading.</summary>
    public const string ChannelTitle = "Channels";

    /// <summary>A row's button: stand on that channel.</summary>
    public const string ChannelSwitch = "Switch";

    /// <summary>On the row of the channel the character is on, in place of the button.</summary>
    public const string ChannelHere = "You are here";

    /// <summary>On the row of a channel that takes nobody, in place of the button.</summary>
    public const string ChannelFull = "Full";

    /// <summary>While the list has not come.</summary>
    public const string ChannelLoading = "Counting heads...";

    /// <summary>A channel's name, also what the HUD's connection line says while online on a map with channels.</summary>
    public static string ChannelName(int number) => "Channel " + number;

    /// <summary>How full a channel is.</summary>
    public static string ChannelLoad(int players, int capacity) => players + " / " + capacity + " players";

    /// <summary>Who of the reader's own is on a channel, in words; empty when nobody is.</summary>
    public static string ChannelFriends(int party, bool duo)
    {
        var members = party <= 0 ? string.Empty : party == 1 ? "1 party member" : party + " party members";
        if (!duo) return members;
        return members.Length == 0 ? "Your duo partner" : members + " and your duo partner";
    }

    /// <summary>The panel's first line: where the character is, and how long until it may switch again.</summary>
    public static string ChannelStatus(int current, int cooldownSeconds) =>
        "You are on " + ChannelName(current).ToLowerInvariant() + "." + (cooldownSeconds > 0 ? " You can switch again in " + cooldownSeconds + " s." : string.Empty);

    /// <summary>Said in the chat line when a switch went through.</summary>
    public static string ChannelNotice(int current) => "You are on " + ChannelName(current).ToLowerInvariant() + " now.";

    /// <summary>Why a channel intent was refused (a "Channel reasons" term).</summary>
    public static string ChannelRefused(string reason) => reason switch
    {
        ChannelReasons.NotChanneled => "This place has no channels.",
        ChannelReasons.UnknownChannel => "That channel has closed.",
        ChannelReasons.SameChannel => "You are on that channel already.",
        ChannelReasons.ChannelFull => "That channel is full.",
        ChannelReasons.Dead => "Not while you are down.",
        ChannelReasons.InCombat => "Not in the middle of a fight.",
        ChannelReasons.Trading => "Finish your trade first.",
        ChannelReasons.StallOpen => "Close your stall first. It stays on its channel.",
        ChannelReasons.OnCooldown => "Too soon. Wait a moment.",
        ChannelReasons.RateLimited => "Too fast. Wait a moment.",
        _ => "You cannot switch channels now.",
    };

    // ---- guild wars (T-1026) ----

    /// <summary>The guild panel's button that opens the war panel.</summary>
    public const string War = "Guild war";

    /// <summary>The war panel's heading.</summary>
    public const string WarTitle = "Guild war";

    /// <summary>The war panel before the server's answer.</summary>
    public const string WarLoading = "Asking how the wars stand...";

    /// <summary>The war panel when the game has no war.</summary>
    public const string WarNone = "No guild war is planned.";

    /// <summary>The leader's button during the sign-up.</summary>
    public const string WarSignUp = "Sign up";

    /// <summary>The leader's button once signed up.</summary>
    public const string WarWithdraw = "Withdraw";

    /// <summary>A member's button while its guild's match runs.</summary>
    public const string WarJoin = "Join";

    /// <summary>A fighter's button inside the match.</summary>
    public const string WarLeave = "Leave";

    /// <summary>The result prompt's button.</summary>
    public const string WarResultOk = "OK";

    /// <summary>A team by name and shape: never by colour alone. Team 1 is blue and round, team 2 orange and square, in the panel and in the world.</summary>
    public static string WarTeam(int team) => team == WarTeams.First ? "Blue ●" : team == WarTeams.Second ? "Orange ■" : "Nobody ○";

    /// <summary>A team's mark alone: the shape that stands for it in a row of capture points.</summary>
    public static string WarTeamMark(int team) => team == WarTeams.First ? "●" : team == WarTeams.Second ? "■" : "○";

    /// <summary>The letter of a capture point: A for the first.</summary>
    public static string WarPointName(int number) => ((char)('A' + Math.Max(0, Math.Min(25, number - 1)))).ToString();

    /// <summary>A time as m:ss, or h:mm:ss from an hour.</summary>
    public static string WarClock(long seconds)
    {
        seconds = Math.Max(0, seconds);
        var tail = (seconds / 60 % 60).ToString(seconds >= 3600 ? "00" : "0", CultureInfo.InvariantCulture) + ":" + (seconds % 60).ToString("00", CultureInfo.InvariantCulture);
        return seconds >= 3600 ? (seconds / 3600).ToString(CultureInfo.InvariantCulture) + ":" + tail : tail;
    }

    /// <summary>The panel's first line: whose guild, and what this character may do.</summary>
    public static string WarGuildLine(string? guild, bool leader) =>
        guild is null ? "You are in no guild. Wars are fought by guilds." : leader ? "You lead " + guild + ": you sign it up." : "You fight for " + guild + ". Its leader signs it up.";

    /// <summary>A war's line under its name: where it stands and for how long.</summary>
    public static string WarPhaseLine(string phase, long seconds, int guilds, int teamSize, string mapName) => phase switch
    {
        WarPhases.SignUp => "Sign-up open, " + WarClock(seconds) + " left · " + (guilds == 1 ? "1 guild" : guilds.ToString(CultureInfo.InvariantCulture) + " guilds") + " signed up",
        WarPhases.Match => "Fighting on " + mapName + ", " + WarClock(seconds) + " left",
        WarPhases.Over => "Over. The next one comes with the next sign-up.",
        _ => (seconds > 0 ? "Sign-up opens in " + WarClock(seconds) : "Not planned yet") + " · " + teamSize.ToString(CultureInfo.InvariantCulture) + " a side on " + mapName,
    };

    /// <summary>The guild's part in a war, under the phase line; empty when there is nothing to say.</summary>
    public static string WarOwnLine(WarRecord war, bool inGuild)
    {
        if (!inGuild) return string.Empty;
        if (war.Match is { } match)
            return "Against " + match.Opponent + ". You are " + WarTeam(match.Team) + ". Inside: " + match.Own.ToString(CultureInfo.InvariantCulture) + " of yours, "
                + match.Other.ToString(CultureInfo.InvariantCulture) + " of theirs." + (match.Over ? " The match is over." : string.Empty);
        if (war.Phase == WarPhases.SignUp) return war.SignedUp ? "Your guild is signed up." : "Your guild is not signed up.";
        if (war.Phase == WarPhases.Match) return "Your guild has no match this time.";
        return string.Empty;
    }

    /// <summary>The score line of the match a fighter is inside, e.g. <c>Blue ● 310 : 295 Orange ■ · 8:32 · A● B○ C■</c>, the own team named first as "You".</summary>
    public static string WarScore(int team, long first, long second, int target, long seconds, IReadOnlyList<WarPointRecord> points)
    {
        var line = (team == WarTeams.First ? "You " : string.Empty) + WarTeam(WarTeams.First) + " " + first.ToString(CultureInfo.InvariantCulture) + " : "
            + second.ToString(CultureInfo.InvariantCulture) + " " + WarTeam(WarTeams.Second) + (team == WarTeams.Second ? " you" : string.Empty)
            + " · first to " + target.ToString(CultureInfo.InvariantCulture) + " · " + WarClock(seconds);
        for (var i = 0; i < points.Count; i++)
            line += (i == 0 ? " · " : " ") + WarPointName(points[i].Number) + WarTeamMark(points[i].Holder) + (points[i].Contested ? "!" : string.Empty);
        return line;
    }

    /// <summary>The result of a match, for the fighter: the outcome, the score and what it was paid; <paramref name="items"/> are item names with their counts.</summary>
    public static string WarResult(string outcome, int team, long first, long second, string reward, long currency, string currencyName, IReadOnlyList<string> items)
    {
        var head = outcome switch
        {
            WarOutcomes.Win => "Takeover complete: your guild won.",
            WarOutcomes.Loss => "The bid failed: your guild lost.",
            _ => "A tie: nobody took the floor.",
        };
        var score = " " + WarTeam(WarTeams.First) + " " + first.ToString(CultureInfo.InvariantCulture) + " : " + second.ToString(CultureInfo.InvariantCulture) + " " + WarTeam(WarTeams.Second)
            + ". You were " + WarTeam(team) + ".";
        var paid = new List<string>();
        if (currency > 0) paid.Add(currency.ToString(CultureInfo.InvariantCulture) + " " + (currencyName.Length > 0 ? currencyName : "money"));
        paid.AddRange(items);
        var pay = reward switch
        {
            WarRewardStates.Withheld => " No reward: too few fighters on a side, or the two guilds had met today already.",
            WarRewardStates.BagFull => " Your bag had no room for the items." + (paid.Count > 0 ? " You got " + string.Join(", ", paid) + "." : string.Empty),
            WarRewardStates.Reduced => paid.Count > 0 ? " A reduced reward: " + string.Join(", ", paid) + "." : " No reward.",
            _ => paid.Count > 0 ? " You got " + string.Join(", ", paid) + "." : string.Empty,
        };
        return head + score + pay;
    }

    /// <summary>A war notice (a "War notices" term), for the flash line; <paramref name="name"/> is the war's or the other guild's name.</summary>
    public static string WarNotice(string notice, string? name) => notice switch
    {
        WarNotices.SignUpOpen => "Sign-up is open for " + (name ?? "the guild war") + ".",
        WarNotices.SignedUp => "Your guild is signed up for " + (name ?? "the guild war") + ".",
        WarNotices.Withdrawn => "Your guild is no longer signed up.",
        WarNotices.Paired => "The war begins: your guild fights " + (name ?? "another guild") + ". Open Guild war to join.",
        WarNotices.Bye => "An odd number of guilds signed up: yours has no match this time.",
        WarNotices.Entering => "Entering " + (name ?? "the match") + ".",
        WarNotices.Left => "You left the match.",
        WarNotices.Removed => "You are no longer in the guild: you were taken out of the match.",
        WarNotices.Ended => "Your guild's match is over.",
        _ => "Guild war news.",
    };

    /// <summary>Why a war intent was refused (a "War reasons" term).</summary>
    public static string WarRefused(string reason, long? retryAfterSeconds) => reason switch
    {
        WarReasons.UnknownWar => "That war is not planned any more.",
        WarReasons.NoGuild => "You are in no guild.",
        WarReasons.NotLeader => "Only your guild's leader does that.",
        WarReasons.NotOpen => "The sign-up is not open.",
        WarReasons.AlreadySignedUp => "Your guild is signed up already.",
        WarReasons.NotSignedUp => "Your guild is not signed up.",
        WarReasons.NotRunning => "No match is running now.",
        WarReasons.NoMatch => "Your guild has no match this time.",
        WarReasons.MatchOver => "The match is over.",
        WarReasons.TeamFull => "Your team is full. Try again when someone leaves.",
        WarReasons.AlreadyInside => "You have a place in the match already.",
        WarReasons.NotInside => "You are not in a match.",
        WarReasons.Dead => "Not while you are down.",
        WarReasons.InCombat => "Not in the middle of a fight.",
        WarReasons.StallOpen => "Close your stall first.",
        WarReasons.RiskOn => "Clock out and bank your pouch first: nothing may be at risk in a war.",
        WarReasons.InInstance => "Leave the dungeon first.",
        WarReasons.RateLimited => retryAfterSeconds is { } wait && wait > 0 ? "Too fast. Wait " + wait.ToString(CultureInfo.InvariantCulture) + " s." : "Too fast. Wait a moment.",
        _ => "The match cannot take you in now. Try again.",
    };

    // ---- the dungeon queue (T-1021) ----

    /// <summary>The party panel's button that opens the queue.</summary>
    public const string Queue = "Queue";

    /// <summary>The queue panel's heading.</summary>
    public const string QueueTitle = "Dungeon queue";

    /// <summary>The row that queues for whichever dungeon fills first.</summary>
    public const string QueueAny = "Any dungeon";

    /// <summary>Under <see cref="QueueAny"/>.</summary>
    public const string QueueAnyLine = "Whichever group fills first.";

    /// <summary>Queue for the row's dungeon.</summary>
    public const string QueueJoin = "Queue up";

    /// <summary>Leave the queue.</summary>
    public const string QueueLeave = "Leave queue";

    /// <summary>The match prompt's yes.</summary>
    public const string QueueAccept = "Enter";

    /// <summary>The match prompt's no.</summary>
    public const string QueueDecline = "No";

    /// <summary>The panel before the server has answered.</summary>
    public const string QueueLoading = "Asking the front desk...";

    /// <summary>The panel when the game has no dungeon with a queue.</summary>
    public const string QueueNone = "No dungeon has a queue.";

    /// <summary>A row this character is queued for.</summary>
    public const string QueueQueued = "Queued";

    /// <summary>The display name of a "Queue slot roles" term.</summary>
    public static string QueueRole(string? role) => role switch
    {
        JobRoles.Tank => "Tank",
        JobRoles.Healer => "Healer",
        JobRoles.Damage => "Damage",
        JobRoles.Support => "Support",
        QueueSlotRoles.Any => "Any",
        _ => "?",
    };

    /// <summary>The panel's first line: the role this character's job fills, and where it stands.</summary>
    public static string QueueStatus(string? role, string state, double waitedSeconds)
    {
        var mine = role is null ? string.Empty : "You queue as " + QueueRole(role) + ". ";
        var total = (long)Math.Max(0, waitedSeconds);
        var waited = (total / 60) + ":" + (total % 60).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        return state switch
        {
            QueueStates.Queued => mine + "Waiting " + waited + ".",
            QueueStates.Matched => mine + "Group found.",
            _ => mine + "Not queued.",
        };
    }

    /// <summary>What a short role gets, as the panel's second line: the bonus's name and its text from the content.</summary>
    public static string QueueOffer(string name, string? text) => text is { Length: > 0 } ? name + ". " + text : name + ".";

    /// <summary>A dungeon's line: what a full group is made of and who may queue ("1 Tank, 1 Healer, 3 Any. Lv 10+").</summary>
    public static string QueueNeeds(IReadOnlyList<Game.Shared.Protocol.QueueSlotRecord> needs, int minLevel, int maxLevel)
    {
        var parts = new List<string>(needs.Count);
        foreach (var need in needs) parts.Add(need.Count + " " + QueueRole(need.Role));
        var levels = maxLevel > 0 ? "Lv " + minLevel + "-" + maxLevel : "Lv " + minLevel + "+";
        return string.Join(", ", parts) + ". " + levels;
    }

    /// <summary>A dungeon's mark line: the roles in short supply, in words, after the bonus's name ("Hazard Pay now: Tank, Healer"); empty with none.</summary>
    public static string QueueShort(IReadOnlyList<string> roles, string? bonusName)
    {
        if (roles.Count == 0 || bonusName is null) return string.Empty;
        var names = new List<string>(roles.Count);
        foreach (var role in roles) names.Add(QueueRole(role));
        return bonusName + " now: " + string.Join(", ", names);
    }

    /// <summary>Why a dungeon's row has no button for this character (a "Queue reasons" term).</summary>
    public static string QueueClosed(string reason) => reason switch
    {
        QueueReasons.Level => "Your level is outside its range.",
        QueueReasons.LockedOut => "Cleared today. Back after the daily reset.",
        QueueReasons.PartyTooLarge => "Your party does not fit its group.",
        _ => "Not open to you now.",
    };

    /// <summary>The match prompt: the dungeon, the seconds left and, for a short role, the bonus.</summary>
    public static string QueueMatch(string dungeon, int secondsLeft, string? bonusName) =>
        "Group found: " + dungeon + ". " + (bonusName is { Length: > 0 } ? bonusName + " is yours. " : string.Empty) + "Enter? " + Math.Max(0, secondsLeft) + " s";

    /// <summary>The words of a "Queue notices" term (a <c>queue_notice</c>).</summary>
    public static string QueueNotice(string notice, string? name) => notice switch
    {
        QueueNotices.Queued => "You are in the dungeon queue.",
        QueueNotices.Left => "You left the dungeon queue.",
        QueueNotices.Requeued => "Someone was not ready. You keep your place in the queue.",
        QueueNotices.Dropped => "You were not ready, and left the queue.",
        QueueNotices.JobChanged => "A job changed. You left the queue: a place is a role's.",
        QueueNotices.PartyChanged => "Your party changed. You left the queue.",
        QueueNotices.InInstance => "You entered a dungeon. You left the queue.",
        QueueNotices.Entering => "Everyone is ready. Entering " + (name ?? "the dungeon") + ".",
        QueueNotices.BonusOn => (name ?? "The bonus") + " is on for this run.",
        QueueNotices.BonusOff => (name ?? "The bonus") + " ended with the run.",
        QueueNotices.BonusLost => (name ?? "The bonus") + " is lost.",
        QueueNotices.NotEntered => "You were not taken in. Walk in through the dungeon's door.",
        _ => "The queue changed.",
    };

    /// <summary>The words of a "Queue reasons" term (a <c>queue_refused</c>); <paramref name="name"/> is the party member it is about, if not oneself.</summary>
    public static string QueueRefused(string reason, long? retryAfterSeconds, string? name)
    {
        var who = name is { Length: > 0 } ? name : null;
        return reason switch
        {
            QueueReasons.AlreadyQueued => "You are in the queue already.",
            QueueReasons.NotQueued => "You are not in the queue.",
            QueueReasons.NotLeader => "Only the party's leader can do that.",
            QueueReasons.MemberAway => "Everyone in the party must be online.",
            QueueReasons.NoDungeon => "That dungeon has no queue.",
            QueueReasons.Level => (who is null ? "Your level is" : who + "'s level is") + " outside the dungeon's range.",
            QueueReasons.LockedOut => (who is null ? "You have" : who + " has") + " cleared it today.",
            QueueReasons.InInstance => (who is null ? "You are" : who + " is") + " inside a dungeon.",
            QueueReasons.PartyTooLarge => "Your party does not fit that dungeon's group.",
            QueueReasons.NoMatch => "That group is no longer there.",
            QueueReasons.RateLimited => retryAfterSeconds is { } wait ? "Too many requests. Wait " + BanTimeSeconds(wait) + "." : "Too many requests.",
            _ => "The queue is not available right now. Try again.",
        };
    }

    /// <summary>The flash when the world pays currency by itself (T-1021: a cleared dungeon's reward).</summary>
    public const string RewardPaid = "Clear reward paid.";

    // ---- guilds (T-904) ----

    /// <summary>The chat panel's button that opens the guild panel, and the panel's heading when in none.</summary>
    public const string Guild = "Guild";

    /// <summary>The guild panel when in none.</summary>
    public const string GuildNone = "No guild. Found one with a name and an emblem, or join one when invited.";

    /// <summary>The name field's hint when founding.</summary>
    public const string GuildNameHint = "Guild name";

    /// <summary>Found, beside the name field.</summary>
    public const string GuildFound = "Found";

    /// <summary>The emblem picker's label.</summary>
    public const string GuildEmblem = "Emblem:";

    /// <summary>The invite field's hint.</summary>
    public const string GuildInviteHint = "Name";

    /// <summary>Invite, beside the name field.</summary>
    public const string GuildInvite = "Invite";

    /// <summary>Leave, in the heading.</summary>
    public const string GuildLeave = "Leave";

    /// <summary>A member row's Kick.</summary>
    public const string GuildKick = "Kick";

    /// <summary>A member row's Up (one rank higher, still below one's own).</summary>
    public const string GuildPromote = "Up";

    /// <summary>A member row's Down (one rank lower).</summary>
    public const string GuildDemote = "Down";

    /// <summary>A member row's Lead (the leader hands over).</summary>
    public const string GuildLead = "Lead";

    /// <summary>The notice field's hint.</summary>
    public const string GuildNoticeHint = "Notice";

    /// <summary>Save beside the notice field.</summary>
    public const string GuildNoticeSave = "Save";

    /// <summary>The invite prompt's Join.</summary>
    public const string GuildAccept = "Join";

    /// <summary>The invite prompt's No.</summary>
    public const string GuildDecline = "No";

    /// <summary>The guild panel's heading, e.g. <c>Iron Oaks (12 / 30)</c>.</summary>
    public static string GuildTitle(string name, int members, int online) =>
        name + " (" + online.ToString(CultureInfo.InvariantCulture) + " / " + members.ToString(CultureInfo.InvariantCulture) + " online)";

    /// <summary>One member's line: name, rank, level and whether it is online (a dot), e.g. <c>● Ada · Officer · Lv 12</c>.</summary>
    public static string GuildMemberLine(string name, string rank, int level, bool online, bool mine) =>
        (online ? "● " : "○ ") + name + (mine ? " (you)" : string.Empty) + " · " + rank + " · Lv " + level.ToString(CultureInfo.InvariantCulture);

    /// <summary>The invite prompt, e.g. <c>Ada invites you to Iron Oaks (28 s)</c>.</summary>
    public static string GuildInvited(string name, string title, int secondsLeft) =>
        name + " invites you to " + title + " (" + Math.Max(0, secondsLeft).ToString(CultureInfo.InvariantCulture) + " s)";

    /// <summary>The notice shown once when it is new (at sign-in, and when it changed).</summary>
    public static string GuildNoticeShown(string guild, string notice) => guild + ": " + notice;

    /// <summary>The longest guild name the layout check shows.</summary>
    public static readonly string LongestGuildNameSample = new string('W', 20);

    // ---- the rank editor (T-810) ----

    /// <summary>The guild panel's button that opens the rank editor (the leader's), and the editor's heading.</summary>
    public const string GuildRanks = "Ranks";

    /// <summary>The editor's button for a new rank.</summary>
    public const string GuildRankAdd = "Add";

    /// <summary>A rank row's button that takes the rank out of the list.</summary>
    public const string GuildRankRemove = "Remove";

    /// <summary>The editor's Save.</summary>
    public const string GuildRanksSave = "Save";

    /// <summary>A rank's name field, empty.</summary>
    public const string GuildRankNameHint = "Rank name";

    /// <summary>The name a new rank starts with.</summary>
    public const string GuildRankNew = "New rank";

    /// <summary>Under Save while the server has not answered.</summary>
    public const string GuildRanksSaving = "Saving...";

    /// <summary>The server took the ranks.</summary>
    public const string GuildRanksSaved = "Ranks saved.";

    /// <summary>What the server does with members when ranks move or go.</summary>
    public const string GuildRanksHint =
        "Members stay at their place in this list. If you move or remove a rank, the members at that place get the rank that is there then. Members past the end go to the last rank, where new members join too. Nothing changes until you save.";

    /// <summary>Under a rank's name: who holds that place once saved.</summary>
    public static string GuildRankMembers(int place, int count) =>
        "Place " + place.ToString(CultureInfo.InvariantCulture) + ": " + count.ToString(CultureInfo.InvariantCulture) + (count == 1 ? " member" : " members");

    /// <summary>The box's words for a "Guild permissions" term.</summary>
    public static string GuildPermission(string permission) => permission switch
    {
        Game.Shared.Vocabulary.GuildPermissions.Invite => "Invite",
        Game.Shared.Vocabulary.GuildPermissions.Kick => "Kick",
        Game.Shared.Vocabulary.GuildPermissions.EditNotice => "Write notice",
        Game.Shared.Vocabulary.GuildPermissions.SetRank => "Set ranks",
        Game.Shared.Vocabulary.GuildPermissions.StorageDeposit => "Put in storage",
        Game.Shared.Vocabulary.GuildPermissions.StorageItems => "Take items",
        Game.Shared.Vocabulary.GuildPermissions.StorageCurrency => "Take money",
        Game.Shared.Vocabulary.GuildPermissions.StorageLog => "Read storage log",
        _ => permission,
    };

    // ---- guild storage (T-905) ----

    /// <summary>The guild panel's button that opens the storage, and the storage window's tab of its entries.</summary>
    public const string GuildStorage = "Storage";

    /// <summary>The storage window's tab of the bag (what can be put in).</summary>
    public const string GuildStorageBag = "Bag";

    /// <summary>The storage window's tab of the log.</summary>
    public const string GuildStorageLog = "Log";

    /// <summary>Take an entry (or coins) out.</summary>
    public const string GuildStorageTake = "Take";

    /// <summary>Put an entry (or coins) in.</summary>
    public const string GuildStoragePut = "Put";

    /// <summary>The amount field for coins.</summary>
    public const string GuildStorageAmountHint = "Amount";

    /// <summary>An empty list.</summary>
    public const string GuildStorageEmpty = "Nothing here.";

    /// <summary>The window's heading, e.g. <c>Storage 12/50 · Crowns: 1200</c>.</summary>
    public static string GuildStorageTitle(int entries, int size, string currencyName, long currency) =>
        "Storage " + entries.ToString(CultureInfo.InvariantCulture) + "/" + size.ToString(CultureInfo.InvariantCulture) + " · " + Currency(currencyName, currency);

    /// <summary>One log line, e.g. <c>11-28 09:14 Ada put Healing Draught x5</c> or <c>11-28 09:15 (gone) took 300 crowns</c>. The time is the device's local time.</summary>
    public static string GuildStorageLogLine(long at, string name, string move, string? itemName, int quantity, string currencyName, long currency)
    {
        var when = DateTimeOffset.FromUnixTimeSeconds(at).ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        var who = name.Length > 0 ? name : "(gone)";
        var verb = move == Game.Shared.Vocabulary.GuildStorageMoves.Deposit ? " put " : " took ";
        var what = itemName is not null ? itemName + (quantity > 1 ? " " + QuantityLabel(quantity) : string.Empty)
            : currency.ToString(CultureInfo.InvariantCulture) + " " + (currencyName.Length > 0 ? currencyName : "money");
        return when + " " + who + verb + what;
    }

    /// <summary>The longest log line the window shows (the layout check).</summary>
    public static string LongestGuildStorageLogLine => GuildStorageLogLine(0, new string('W', Game.Shared.Accounts.CharacterNameRules.LongestAllowed), Game.Shared.Vocabulary.GuildStorageMoves.Withdraw,
        new string('W', 24), 99, string.Empty, 0);

    /// <summary>The words of a "Guild news" term, e.g. <c>Bo joined the guild.</c></summary>
    public static string GuildNews(string news, string? name) => news switch
    {
        Game.Shared.Vocabulary.GuildNews.InviteSent => "Guild invite sent to " + (name ?? "them") + ".",
        Game.Shared.Vocabulary.GuildNews.Declined => (name ?? "They") + " said no.",
        Game.Shared.Vocabulary.GuildNews.Expired => "The guild invite ran out.",
        Game.Shared.Vocabulary.GuildNews.Founded => (name ?? "The guild") + " is founded.",
        Game.Shared.Vocabulary.GuildNews.Joined => (name ?? "Someone") + " joined the guild.",
        Game.Shared.Vocabulary.GuildNews.Left => (name ?? "Someone") + " left the guild.",
        Game.Shared.Vocabulary.GuildNews.Kicked => (name ?? "Someone") + " was taken out of the guild.",
        Game.Shared.Vocabulary.GuildNews.Rank => (name ?? "Someone") + " has a new rank.",
        Game.Shared.Vocabulary.GuildNews.Leader => (name ?? "Someone") + " leads the guild now.",
        Game.Shared.Vocabulary.GuildNews.Ranks => "The guild's ranks changed.",
        Game.Shared.Vocabulary.GuildNews.Notice => "The guild notice changed.",
        Game.Shared.Vocabulary.GuildNews.Disbanded => "The guild has ended.",
        _ => "Something happened in the guild.",
    };

    /// <summary>The words of a "Guild reasons" term (a <c>guild_refused</c>).</summary>
    public static string GuildRefused(string reason, long? retryAfterSeconds, string? name) => reason switch
    {
        GuildReasons.NotOnline => (name is { Length: > 0 } ? name : "That character") + " is not online.",
        GuildReasons.InvalidTarget => "You cannot do that to them.",
        GuildReasons.InvalidName => "That guild name is not allowed.",
        GuildReasons.NameTaken => "A guild has that name already.",
        GuildReasons.InvalidEmblem => "Pick one of the emblems.",
        GuildReasons.AlreadyInGuild => (name is { Length: > 0 } ? name + " is" : "You are") + " in a guild already.",
        GuildReasons.NotInGuild => "You are not in a guild.",
        GuildReasons.InvitePending => (name is { Length: > 0 } ? name : "That character") + " has an invite to answer first.",
        GuildReasons.NoInvite => "That invite is no longer there.",
        GuildReasons.Full => "The guild is full.",
        GuildReasons.NotAllowed => "Your rank cannot do that.",
        GuildReasons.RankTooHigh => "Their rank is not below yours.",
        GuildReasons.InvalidRanks => "Those ranks are not allowed. Each needs a short name, and a guild has only so many ranks.",
        GuildReasons.TooLong => "The notice is too long.",
        GuildReasons.CannotAfford => "You cannot pay for a guild.",
        GuildReasons.Busy => "Your guild is being founded.",
        GuildReasons.RateLimited => retryAfterSeconds is { } wait ? "Too fast. Wait " + BanTimeSeconds(wait) + "." : "Too fast.",
        GuildReasons.ItemGone => "That is not there any more.",
        GuildReasons.ItemEquipped => "Take it off first.",
        GuildReasons.NotTradeable => "That cannot go into the storage.",
        GuildReasons.StorageFull => "The guild storage is full.",
        GuildReasons.InventoryFull => "Your bag is full.",
        GuildReasons.TooHeavy => "That is too heavy to carry.",
        GuildReasons.CurrencyFull => "You cannot carry that much money.",
        GuildReasons.StorageNotEmpty => "Empty the guild storage first.",
        _ => "Guilds are not available right now.",
    };

    // ---- personal storage (T-818) ----

    /// <summary>The words of a "Storage reasons" term (a refused <c>storage_deposit</c> or <c>storage_withdraw</c>).</summary>
    public static string StorageRefused(string reason) => reason switch
    {
        StorageReasons.ServiceRequired => "Talk to a storage keeper first.",
        StorageReasons.OutOfRange => "You walked away from the storage keeper.",
        StorageReasons.ItemGone => "That is not there any more.",
        StorageReasons.ItemEquipped => "Take it off first.",
        StorageReasons.NotTradeable => "That cannot go into the storage.",
        StorageReasons.StorageFull => "Your storage is full.",
        StorageReasons.InventoryFull => "Your bag is full.",
        StorageReasons.TooHeavy => "That is too heavy to carry.",
        StorageReasons.CurrencyFull => "You cannot carry that much money.",
        StorageReasons.RateLimited => "Too fast.",
        _ => "The storage is not available right now.",
    };

    // ---- trade (T-903) ----

    /// <summary>The trade window's heading, e.g. <c>Trade with Bo</c>.</summary>
    public static string TradeTitle(string name) => "Trade with " + name;

    /// <summary>The Trade button beside a tapped player or a party member.</summary>
    public const string TradeAskButton = "Trade";

    /// <summary>The ask prompt's accept.</summary>
    public const string TradeAccept = "Trade";

    /// <summary>The ask prompt's decline.</summary>
    public const string TradeDecline = "No";

    /// <summary>The ask prompt, e.g. <c>Ada wants to trade (18 s)</c>.</summary>
    public static string TradeAsked(string name, int secondsLeft) =>
        name + " wants to trade (" + Math.Max(0, secondsLeft).ToString(CultureInfo.InvariantCulture) + " s)";

    /// <summary>This side's column heading.</summary>
    public const string TradeYouOffer = "You give";

    /// <summary>The other side's column heading, e.g. <c>Bo gives</c>.</summary>
    public static string TradeTheyOffer(string name) => name + " gives";

    /// <summary>An offer with nothing in it.</summary>
    public const string TradeNothing = "Nothing yet.";

    /// <summary>Opens the bag's list of what can be offered.</summary>
    public const string TradeAdd = "Add";

    /// <summary>Back from the list of what can be offered.</summary>
    public const string TradeBack = "Back";

    /// <summary>The list of what can be offered, when nothing can.</summary>
    public const string TradeNothingToOffer = "Nothing you carry can be traded.";

    /// <summary>One unit fewer in the quantity picker.</summary>
    public const string TradeLess = "-";

    /// <summary>One unit more in the quantity picker.</summary>
    public const string TradeMore = "+";

    /// <summary>Puts the chosen units in the offer.</summary>
    public const string TradeOfferButton = "Offer";

    /// <summary>The currency field's hint.</summary>
    public const string TradeCurrencyHint = "Amount";

    /// <summary>Puts the typed amount in the offer.</summary>
    public const string TradeSetCurrency = "Set";

    /// <summary>Lock.</summary>
    public const string TradeLock = "Lock";

    /// <summary>Unlock.</summary>
    public const string TradeUnlock = "Unlock";

    /// <summary>Confirm.</summary>
    public const string TradeConfirm = "Confirm";

    /// <summary>Cancel.</summary>
    public const string TradeCancel = "Cancel";

    /// <summary>One offered entry, e.g. <c>Iron Blade +4 [1]</c> or <c>Healing Draught x3</c>.</summary>
    public static string TradeLine(string itemName, int quantity, int refine, int cards) =>
        itemName + (refine > 0 ? " +" + refine.ToString(CultureInfo.InvariantCulture) : string.Empty) + (cards > 0 ? " [" + cards.ToString(CultureInfo.InvariantCulture) + "]" : string.Empty)
        + (quantity > 1 ? " " + QuantityLabel(quantity) : string.Empty);

    /// <summary>The quantity picker, e.g. <c>2 / 5</c>.</summary>
    public static string TradeQuantity(int chosen, int carried) => chosen.ToString(CultureInfo.InvariantCulture) + " / " + carried.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The state line under the offers: who has locked and confirmed, and what to do next. Locked offers are final; the confirm is for the two offers shown.
    /// </summary>
    public static string TradeState(string name, bool mineLocked, bool theirsLocked, bool mineConfirmed, bool theirsConfirmed)
    {
        if (mineConfirmed && theirsConfirmed) return "Both confirmed. Trading...";
        if (mineConfirmed) return "You confirmed these offers. Waiting for " + name + ".";
        if (theirsConfirmed) return name + " confirmed these offers. Check them, then confirm.";
        if (mineLocked && theirsLocked) return "Both locked. Check both offers, then confirm.";
        if (mineLocked) return "You locked. Waiting for " + name + " to lock.";
        if (theirsLocked) return name + " locked. Lock yours when it is ready.";
        return "Any change unlocks both offers.";
    }

    /// <summary>The words of a "Trade notices" term.</summary>
    public static string TradeNotice(string notice, string? name) => notice switch
    {
        TradeNotices.AskSent => "Trade asked of " + (name is { Length: > 0 } ? name : "them") + ".",
        TradeNotices.Declined => (name is { Length: > 0 } ? name : "They") + " said no to trading.",
        TradeNotices.Expired => "The trade request ran out.",
        _ => "Trade news.",
    };

    /// <summary>The words of a "Trade ends" term (a <c>trade_closed</c>); <paramref name="own"/> when this side caused it.</summary>
    public static string TradeClosed(string reason, string? name, bool own)
    {
        var who = name is { Length: > 0 } ? name : "The other player";
        return reason switch
        {
            TradeEnds.Done => "Trade done.",
            TradeEnds.Cancelled => own ? "You cancelled the trade." : who + " cancelled the trade.",
            TradeEnds.TooFar => "Trade cancelled: you moved too far apart.",
            TradeEnds.Dead => "Trade cancelled: " + (own ? "you were" : who + " was") + " knocked out.",
            TradeEnds.LeftMap => "Trade cancelled: " + (own ? "you" : who) + " left the area.",
            TradeEnds.Disconnected => "Trade cancelled: " + (own ? "your" : who + "'s") + " connection dropped.",
            TradeEnds.Left => "Trade cancelled: " + (own ? "you" : who) + " left the game.",
            TradeEnds.TooHeavy => "Trade cancelled: " + (own ? "you" : who) + " could not carry that much. Nothing moved.",
            TradeEnds.InventoryFull => "Trade cancelled: " + (own ? "your" : who + "'s") + " bag is full. Nothing moved.",
            TradeEnds.CurrencyFull => "Trade cancelled: " + (own ? "you" : who) + " cannot hold that much money. Nothing moved.",
            TradeEnds.OfferChanged => "Trade cancelled: " + (own ? "your" : who + "'s") + " offer changed. Nothing moved.",
            _ => "Trade cancelled. Nothing moved.",
        };
    }

    /// <summary>The words of a "Trade reasons" term (a <c>trade_refused</c>).</summary>
    public static string TradeRefused(string reason, long? retryAfterSeconds) => reason switch
    {
        TradeReasons.NotOnline => "That player is not online here.",
        TradeReasons.InvalidTarget => "You cannot trade with that.",
        TradeReasons.Busy => "That player is busy with another trade.",
        TradeReasons.TooFar => "Stand closer to trade.",
        TradeReasons.Dead => "Nobody can trade while knocked out.",
        TradeReasons.AskPending => "Wait for an answer to your last request.",
        TradeReasons.NoAsk => "That trade request is no longer there.",
        TradeReasons.RateLimited => retryAfterSeconds is { } wait ? "Too many trade requests. Wait " + BanTimeSeconds(wait) + "." : "Too many trade requests.",
        TradeReasons.NotTrading => "You are not trading.",
        TradeReasons.NotTradeable => "That item cannot be traded.",
        TradeReasons.ItemGone => "You no longer have that.",
        TradeReasons.ItemEquipped => "Take it off first.",
        TradeReasons.InvalidQuantity => "You do not have that many.",
        TradeReasons.OfferFull => "Your offer is full.",
        TradeReasons.NotLocked => "Both offers must be locked first.",
        TradeReasons.Stale => "The offers changed. Check them again.",
        TradeReasons.Swapping => "The trade is going through.",
        TradeReasons.CannotTrade => "You cannot trade with that player.",
        _ => "Trading is not available right now.",
    };

    /// <summary>The longest item line the trade window may show, for the layout check.</summary>
    public static string LongestTradeLine => TradeLine(new string('W', 24), 99, 10, 4);

    /// <summary>T-1022: the longest offered entry a trade's side may show, for the layout check: the longest line with the longest crafter's name under it.</summary>
    public static string LongestTradeLineWithCrafter => WithCrafter(LongestTradeLine, new string('W', Game.Shared.Accounts.CharacterNameRules.LongestAllowed));

    private static string BanTimeSeconds(long seconds) => seconds < 60 ? (seconds == 1 ? "a second" : seconds.ToString(CultureInfo.InvariantCulture) + " seconds") : BanTime(seconds);

    /// <summary>The longest speaker the log may show, for the layout check: a whisper between two names of the longest length.</summary>
    public static string LongestChatSpeaker => ChatSpeaker(ChatChannels.Whisper, new string('W', Game.Shared.Accounts.CharacterNameRules.LongestAllowed), new string('W', Game.Shared.Accounts.CharacterNameRules.LongestAllowed));

    // ---- sign-in and character select (T-701) ----

    /// <summary>The sign-in screen's title.</summary>
    public const string SignInTitle = "Sign in";

    /// <summary>The username field's hint.</summary>
    public const string Username = "Username";

    /// <summary>The password field's hint.</summary>
    public const string Password = "Password (at least 10 characters)";

    /// <summary>The sign-in button.</summary>
    public const string SignIn = "Sign in";

    /// <summary>The register button.</summary>
    public const string Register = "New account";

    /// <summary>The development login's button (debug builds only).</summary>
    public const string DevLogin = "Dev login";

    /// <summary>The character screen's title.</summary>
    public const string CharactersTitle = "Your characters";

    /// <summary>The button that creates a character.</summary>
    public const string CreateCharacter = "Create character";

    /// <summary>The button that opens the creation screen (T-706).</summary>
    public const string NewCharacter = "New character";

    /// <summary>The creation screen's random button.</summary>
    public const string RandomLook = "Random";

    /// <summary>The creation screen's way back to the character list.</summary>
    public const string Back = "Back";

    /// <summary>The title over the genders.</summary>
    public const string CreationGender = "Body";

    /// <summary>The title over the faces.</summary>
    public const string CreationFace = "Face";

    /// <summary>The title over the hairstyles.</summary>
    public const string CreationHairstyle = "Hairstyle";

    /// <summary>The title over the skin tones.</summary>
    public const string CreationSkin = "Skin tone";

    /// <summary>The title over the hair colours.</summary>
    public const string CreationHairColor = "Hair colour";

    /// <summary>The chosen option's button: marked in words as well as by its frame.</summary>
    public static string Chosen(string name) => "[ " + name + " ]";

    /// <summary>The button that deletes a character.</summary>
    public const string DeleteCharacter = "Delete";

    /// <summary>The same button, once pressed.</summary>
    public const string ConfirmDelete = "Really?";

    /// <summary>The button that leaves the account.</summary>
    public const string SignOut = "Sign out";

    /// <summary>The button that opens the password screen (T-710).</summary>
    public const string ChangePassword = "Change password";

    /// <summary>The password screen's title.</summary>
    public const string PasswordTitle = "Change password";

    /// <summary>The hint of the current password's field.</summary>
    public const string CurrentPassword = "Current password";

    /// <summary>The hint of the new password's field.</summary>
    public const string NewPassword = "New password (at least 10 characters)";

    /// <summary>The hint of the repeat's field.</summary>
    public const string RepeatPassword = "New password again";

    /// <summary>What a password change does besides.</summary>
    public const string PasswordHelp = "This signs out every other device and ends a game running there.";

    /// <summary>The refusal of a password change whose current password is wrong.</summary>
    public const string WrongCurrentPassword = "The current password is wrong.";

    /// <summary>The button that opens the deletion screen, and its title (T-703).</summary>
    public const string DeleteAccount = "Delete account";

    /// <summary>What deleting the account means.</summary>
    public const string DeleteAccountHelp = "This deletes your account and all your characters, with everything they own and have done. You are signed out on every device. The server says how long you have to change your mind; after that nothing can be brought back.";

    /// <summary>The hint of the password's field on the deletion screen.</summary>
    public const string DeleteAccountPassword = "Your password";

    /// <summary>The deletion's button, once pressed.</summary>
    public const string ConfirmDeleteAccount = "Really delete everything?";

    /// <summary>The sign-in screen's button that takes a deletion back.</summary>
    public const string KeepAccount = "Keep my account";

    /// <summary>How long until a deleted account is erased.</summary>
    public static string EraseTime(long seconds)
    {
        if (seconds <= 0) return "soon";
        var days = (seconds + 86_399) / 86_400;
        var hours = (seconds + 3_599) / 3_600;
        return seconds > 86_400 ? "in " + days.ToString(CultureInfo.InvariantCulture) + " days" : hours == 1 ? "in an hour" : "in " + hours.ToString(CultureInfo.InvariantCulture) + " hours";
    }

    /// <summary>The line while the server is asked.</summary>
    public const string AccountBusy = "One moment...";

    // ---- the server select (T-820, ADR-004 point 8): players say "server", code says "world" ----

    /// <summary>The server select's title.</summary>
    public const string WorldsTitle = "Choose a server";

    /// <summary>The server select's hint: when its list refreshes by itself.</summary>
    public static string WorldsHint(double seconds) =>
        "The list refreshes by itself every " + Math.Round(seconds).ToString(CultureInfo.InvariantCulture) + " seconds, and each time you come back to it.";

    /// <summary>The server select with no world in its list.</summary>
    public const string NoWorlds = "No servers are listed right now. Please refresh in a moment.";

    /// <summary>The name shown for a server that has no world list (one from before T-819).</summary>
    public const string ThisServer = "This server";

    /// <summary>A world's status term in words; a term this build does not know is said as such.</summary>
    public static string WorldStatus(string status)
    {
        switch (status)
        {
            case WorldStatuses.Normal: return "Open";
            case WorldStatuses.Busy: return "Busy";
            case WorldStatuses.Full: return "Full";
            case WorldStatuses.Closed: return "Closed";
            case WorldStatuses.Offline: return "Offline";
            default: return "Unknown";
        }
    }

    /// <summary>
    /// A world's row on the server select: its name, then its status in words, the account's characters there (when known), and a mark when it takes no new characters or
    /// cannot be entered.
    /// </summary>
    public static string WorldRow(string name, string status, int characters, bool newCharacters, bool canEnter)
    {
        var line = WorldStatus(status);
        if (characters >= 0) line += " · " + (characters == 1 ? "1 character" : characters.ToString(CultureInfo.InvariantCulture) + " characters");
        if (!canEnter) line += " · cannot be entered now";
        else if (!newCharacters) line += " · no new characters";
        return name + "\n" + line;
    }

    /// <summary>A world row's button: choosing it.</summary>
    public const string ChooseWorld = "Choose";

    /// <summary>The same button on the chosen world.</summary>
    public static string ChosenWorld => Chosen("Chosen");

    /// <summary>The same button on a world that cannot be entered (closed or offline): it cannot be pressed.</summary>
    public const string WorldUnavailable = "Unavailable";

    /// <summary>The server select's button that enters the chosen world.</summary>
    public const string EnterWorld = "Enter server";

    /// <summary>The server select's refresh button.</summary>
    public const string RefreshWorlds = "Refresh";

    /// <summary>The character list's title: whose world it is.</summary>
    public static string CharactersOn(string world) => "Characters on " + world;

    /// <summary>The character list's way back to the server select.</summary>
    public const string ChangeServer = "Change server";

    /// <summary>The character list's line on a world that takes no new characters now.</summary>
    public const string NoNewCharactersHere = "This server takes no new characters now.";

    /// <summary>The stop screen's button after <c>bye replaced</c> for an account's character: it leads to the server select.</summary>
    public const string BackToServers = "Back to servers";

    /// <summary>The refusal screen for a world whose address this build may not connect to (T-820, ARCHITECTURE §10 <c>TransportPolicy</c>).</summary>
    public static string WorldAddressRefused(TransportVerdict verdict) => verdict == TransportVerdict.CleartextRefused
        ? "This server's address is not secure (wss://), so this build will not connect to it. Please pick another server."
        : "This server's address is not valid, so this build cannot connect to it. Please pick another server.";

    /// <summary>A character's line: its name and its job.</summary>
    public static string CharacterRow(string name, string job) => name + "\n" + job;

    /// <summary>The hint of the new character's name field.</summary>
    public static string NewCharacterName(int min, int max) =>
        "Name (" + min.ToString(CultureInfo.InvariantCulture) + " to " + max.ToString(CultureInfo.InvariantCulture) + " letters)";

    /// <summary>The line for an account notice: for a refusal, the sentence of its "Account errors" term.</summary>
    public static string Account(AccountNotice notice, string error, long retryAfterSeconds)
    {
        switch (notice)
        {
            case AccountNotice.Unreachable: return "Could not reach the server.";
            case AccountNotice.SessionEnded: return "Your session has ended. Please sign in again.";
            case AccountNotice.PasswordsDiffer: return "The two new passwords are not the same.";
            case AccountNotice.PasswordChanged: return "Your password is changed.";
            case AccountNotice.AccountDeleted: return "Your account will be erased " + EraseTime(retryAfterSeconds) + ". Until then you can keep it.";
            case AccountNotice.Refused: break;
            default: return string.Empty;
        }
        switch (error)
        {
            case AccountErrors.InvalidUsername: return "A username has 3 to 24 letters, digits, dots, dashes or underscores, and starts with a letter or digit.";
            case AccountErrors.InvalidPassword: return "A password has 10 to 128 characters.";
            case AccountErrors.SamePassword: return "The new password is the same as the old one.";
            case AccountErrors.AccountDeleting: return "This account will be erased " + EraseTime(retryAfterSeconds) + ". You can still keep it.";
            case AccountErrors.AccountBanned: return Banned(retryAfterSeconds);   // T-806
            case AccountErrors.UsernameTaken: return "That username is taken.";
            case AccountErrors.InvalidSession: return Account(AccountNotice.SessionEnded, error, 0);
            case AccountErrors.InvalidCredentials: return "Wrong username or password.";
            case AccountErrors.RateLimited:
                return retryAfterSeconds > 0
                    ? "Too many tries. Please wait " + retryAfterSeconds.ToString(CultureInfo.InvariantCulture) + " seconds."
                    : "Too many tries. Please wait a moment.";
            case AccountErrors.InvalidName: return "That name cannot be used. Use letters or digits, with a single - ' or _ between them.";
            case AccountErrors.InvalidAppearance: return "That look is not available. Pick another.";
            case AccountErrors.NameTaken: return "That name is taken.";
            case AccountErrors.NoFreeSlot: return "You have no free character slot.";
            case AccountErrors.UnknownCharacter: return "That character no longer exists.";
            case AccountErrors.CharacterInUse: return "That character is still in the world. Please try again in a minute.";
            case AccountErrors.GuildStorageNotEmpty: return "That character is the last of its guild. Empty the guild storage first.";
            case AccountErrors.UnknownWorld: return "That server does not exist.";   // T-819
            case AccountErrors.WorldClosed: return "That server takes no new characters now.";   // T-819
            case AccountErrors.Unavailable: return "The server is busy. Please try again.";
            default: return "The server could not use that. Please try again.";
        }
    }

    /// <summary>The longest line <see cref="Account"/> can return, for the layout check.</summary>
    public static string LongestAccount
    {
        get
        {
            var a = Account(AccountNotice.Refused, AccountErrors.InvalidUsername, 0);
            var b = Account(AccountNotice.Refused, AccountErrors.AccountBanned, 9_999L * 86_400);   // T-806
            return a.Length >= b.Length ? a : b;
        }
    }

    /// <summary>The line while a connection is being made, with no notice.</summary>
    public const string Connecting = "Connecting...";

    /// <summary>The word a floating number shows for a missed attack.</summary>
    public const string MissWord = "Miss";

    /// <summary>The flash when this client hits something.</summary>
    public static string YouHit(string target, int amount, string result)
    {
        if (result == HitResults.Miss) return "You miss " + target;
        var verb = result == HitResults.Crit ? "You crit " : "You hit ";
        return verb + target + " for " + amount.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The flash when something hits this client.</summary>
    public static string HitYou(string attacker, int amount, string result)
    {
        if (result == HitResults.Miss) return attacker + " misses you";
        var verb = result == HitResults.Crit ? " crits you for " : " hits you for ";
        return attacker + verb + amount.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The flash when a drop this client may take appears.</summary>
    public static string Dropped(string item, int quantity) =>
        quantity > 1 ? "Dropped: " + item + " x" + quantity.ToString(CultureInfo.InvariantCulture) : "Dropped: " + item;

    /// <summary>
    /// The flash for a move or attack a status refused (T-501: a "Movement reasons" <c>cannot_move</c> or "Attack reasons" <c>cannot_attack</c> term);
    /// empty for every other reason, which needs no word.
    /// </summary>
    public static string Held(string reason) => reason switch
    {
        "cannot_move" => "You cannot move right now.",
        AttackReasons.CannotAttack => "You cannot attack right now.",
        _ => string.Empty,
    };

    /// <summary>
    /// Under a status icon in the HUD (T-501): its stacks when above 1 and the whole seconds left, e.g. <c>"x2 7s"</c>; a status with no time
    /// shown yet reads just its stacks. T-1019: so does a status that is held with no timer (an aura's, the duo bond's shared-EXP status), which the server sends
    /// with the longest time there is: more than <see cref="StatusNoTimerSeconds"/> is "no timer", not a countdown.
    /// </summary>
    public static string StatusLeft(int stacks, int seconds) =>
        (stacks > 1 ? "x" + stacks.ToString(CultureInfo.InvariantCulture) + (seconds > StatusNoTimerSeconds ? string.Empty : " ") : string.Empty) +
        (seconds > StatusNoTimerSeconds ? string.Empty : seconds.ToString(CultureInfo.InvariantCulture) + "s");

    /// <summary>A status with more seconds left than this (a week) has no timer: it lasts while something holds it.</summary>
    public const int StatusNoTimerSeconds = 7 * 86_400;

    /// <summary>The chat log's line for a live event that was already on at login (T-1015): its name and what it gives.</summary>
    public static string EventOn(string name, string? text) => string.IsNullOrEmpty(text) ? "Event on now: " + name : "Event on now: " + name + ". " + text;

    /// <summary>
    /// How long a live event has left, under its mark on the HUD (T-1015), in its largest whole unit, rounded up: "3d", "7h", "45m"; empty when no end is known
    /// or it is over. The seconds come from the server's end time and its own time (<c>EventBook.SecondsLeft</c>): a read-out, nothing is decided by it.
    /// </summary>
    public static string EventLeft(double? seconds)
    {
        if (seconds is not { } left || left <= 0) return string.Empty;
        var whole = (long)Math.Ceiling(left);
        if (whole >= 86_400) return ((whole + 86_399) / 86_400).ToString(CultureInfo.InvariantCulture) + "d";
        if (whole >= 3_600) return ((whole + 3_599) / 3_600).ToString(CultureInfo.InvariantCulture) + "h";
        return Math.Max(1, (whole + 59) / 60).ToString(CultureInfo.InvariantCulture) + "m";
    }

    /// <summary>The letter drawn for a status whose icon the theme does not have (§7.7 fallback): the first letter of its name.</summary>
    public static string StatusLetter(string name) => name.Length > 0 ? name.Substring(0, 1).ToUpperInvariant() : "?";

    /// <summary>The flash when something went into the bag.</summary>
    public static string PickedUp(string item) => "Picked up: " + item;

    /// <summary>The flash for a refused item intent (an "Item reasons" term); empty for one that needs no word.</summary>
    public static string ItemRefused(string reason) => reason switch
    {
        ItemReasons.ItemGone => "That item is gone.",
        ItemReasons.NotYours => "Someone else may take that first.",
        ItemReasons.Unreachable => "You cannot get there.",
        ItemReasons.TooHeavy => "Too heavy to carry.",
        ItemReasons.InventoryFull => "Your bag is full.",
        ItemReasons.PouchFull => "Your pouch is full. Bank it in a safe zone.",
        ItemReasons.StallOpen => "Your stall is open. Close it first.",
        ItemReasons.NotUsable => "That cannot be used.",
        ItemReasons.Cooldown => "Not yet.",
        ItemReasons.NotEquipment => "That cannot be worn.",
        ItemReasons.WrongSlot => "That does not go there.",
        ItemReasons.LevelTooLow => "Your level is too low for that.",
        ItemReasons.WrongJob => "Your job cannot use that.",
        ItemReasons.NotEquipped => "Nothing is worn there.",
        ItemReasons.ItemEquipped => "Take it off first.",
        ItemReasons.InvalidQuantity => "You do not have that many.",
        ItemReasons.NotACard => "That is not a card.",
        ItemReasons.CardDoesNotFit => "That card does not fit there.",
        ItemReasons.NoFreeSocket => "No free card slot.",
        ItemReasons.NotRefinable => "That cannot be refined.",
        ItemReasons.AtMaxRefine => "It cannot be refined any further.",
        ItemReasons.MissingMaterial => "You do not have enough material.",
        ItemReasons.ResetInCombat => "Not while you are fighting.",
        ItemReasons.ResetDead => "You cannot do that now.",
        ItemReasons.NothingToReset => "There is nothing to take back.",
        ItemReasons.ServiceRequired => "Find a refining desk for your gear.",
        ItemReasons.OutOfRange => "Step closer to the shop.",
        ItemReasons.NotInStock => "The shop does not sell that.",
        ItemReasons.QuantityLimit => "That is more than the shop will sell at once.",
        ItemReasons.CannotAfford => "You cannot afford that.",
        ItemReasons.NotSellable => "The shop will not buy that.",
        ItemReasons.CurrencyFull => "You cannot carry any more money.",
        ItemReasons.Dead => "You cannot trade now.",
        _ => string.Empty,   // cancelled: the player moved on, nothing to say
    };

    /// <summary>The flash for a card socketed into <paramref name="item"/>.</summary>
    public static string CardInserted(string item) => "Card set in " + item + ".";

    /// <summary>The flash for a refine's outcome (a "Refine results" term), with the name the item has now (+level).</summary>
    public static string RefineResult(string item, string result, int level) => result switch
    {
        RefineResults.Success => "Refined: " + Refined(item, level) + "!",
        RefineResults.Keep => "The refine failed. " + Refined(item, level) + " is unchanged.",
        RefineResults.Down => "The refine failed. " + Refined(item, level) + " lost a level.",
        RefineResults.Break => "The refine failed and " + Refined(item, level) + " broke.",
        _ => string.Empty,
    };

    /// <summary>An item's name with its refine level, e.g. <c>+3 Bone Dirk</c> (just the name at 0).</summary>
    public static string Refined(string item, int level) => level > 0 ? "+" + level.ToString(CultureInfo.InvariantCulture) + " " + item : item;

    /// <summary>An equipment entry's line: name with refine level, then its cards (filled and free sockets), e.g. <c>+2 Padded Vest [Gelcap Card]</c>.</summary>
    public static string EquipmentLine(string item, int level, IReadOnlyList<string> cards, int cardSlots)
    {
        var line = Refined(item, level);
        if (cardSlots <= 0 && cards.Count == 0) return line;
        var sockets = new List<string>(cards);
        for (var i = cards.Count; i < cardSlots; i++) sockets.Add(EmptySocket);
        return line + " [" + string.Join(", ", sockets) + "]";
    }

    /// <summary>An empty card socket.</summary>
    public const string EmptySocket = "free slot";

    /// <summary>Socket a card: the action button that lists the equipment it fits.</summary>
    public const string InsertCard = "Set card";

    /// <summary>Refine: the action button that shows the next step.</summary>
    public const string Refine = "Refine";

    /// <summary>The refine confirmation button.</summary>
    public const string ConfirmRefine = "Refine now";

    /// <summary>The skills button (T-502).</summary>
    public const string Skills = "Skills";

    /// <summary>The button in the skill panel that opens the stats panel (T-503).</summary>
    public const string Stats = "Stats";

    /// <summary>The stats panel's title.</summary>
    public const string StatsTitle = "Stats";

    /// <summary>The button in the stats panel that goes back to the skill panel.</summary>
    public const string BackToSkills = "Skills";

    /// <summary>The label over the derived stats.</summary>
    public const string DerivedTitle = "Derived";

    /// <summary>Stat points left to spend, e.g. <c>Stat points: 4</c>.</summary>
    public static string StatPoints(int points) => "Stat points: " + points.ToString(CultureInfo.InvariantCulture);

    /// <summary>A primary stat's row, e.g. <c>STR 12</c>.</summary>
    public static string StatLine(string stat, int value) => StatName(stat) + " " + value.ToString(CultureInfo.InvariantCulture);

    /// <summary>A stat's + button with the server's cost, e.g. <c>+ (2)</c>; just <c>max</c> when it cannot be raised.</summary>
    public static string RaiseButton(int cost) => cost > 0 ? "+ (" + cost.ToString(CultureInfo.InvariantCulture) + ")" : "max";

    /// <summary>One derived stat, e.g. <c>ATK 24</c>.</summary>
    public static string DerivedLine(string stat, int value) => StatName(stat) + " " + value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The short name of a primary or derived stat id.</summary>
    public static string StatName(string stat) => stat switch
    {
        "str" => "STR", "agi" => "AGI", "vit" => "VIT", "int" => "INT", "dex" => "DEX", "luk" => "LUK",
        "atk" => "ATK", "matk" => "MATK", "def" => "DEF", "mdef" => "MDEF", "hit" => "HIT", "flee" => "FLEE", "crit" => "CRIT",
        "aspd" => "ASPD", "max_hp" => "Max HP", "max_sp" => "Max SP", _ => stat.ToUpperInvariant(),
    };

    /// <summary>The flash for a refused <c>raise_stat</c> (a "Stat reasons" term).</summary>
    public static string StatRefused(string reason) => reason switch
    {
        StatReasons.NotEnoughPoints => "Not enough stat points.",
        StatReasons.AtMaxValue => "That stat is at its highest.",
        StatReasons.Dead => "You cannot do that now.",
        _ => "That is not possible.",
    };

    /// <summary>The confirm button for using a reset item (T-503).</summary>
    public const string ConfirmUse = "Use it";

    /// <summary>What the bag says before a reset item is used, e.g. <c>Use Realign Tonic? This cannot be undone.</c></summary>
    public static string UseOffer(string item, string? description) =>
        "Use " + item + "?" + (description is { Length: > 0 } ? " " + description : string.Empty) + " Tap Use it to confirm.";

    /// <summary>The skill panel's title.</summary>
    public const string SkillsTitle = "Skills";

    /// <summary>The skill panel's hint when nothing is selected.</summary>
    public const string PickASkill = "Tap a skill to read it or learn it.";

    /// <summary>The learn button.</summary>
    public const string Learn = "Learn";

    /// <summary>Points left to spend, e.g. <c>Skill points: 3</c>.</summary>
    public static string SkillPoints(int points) => "Skill points: " + points.ToString(CultureInfo.InvariantCulture);

    /// <summary>The player's job line in the skill panel.</summary>
    public static string JobLine(string job) => "Job: " + job;

    /// <summary>A skill's level in the tree, e.g. <c>Lv 2/5</c>.</summary>
    public static string SkillLevel(int level, int max) => "Lv " + level.ToString(CultureInfo.InvariantCulture) + "/" + max.ToString(CultureInfo.InvariantCulture);

    /// <summary>A requirement that is not met, e.g. <c>Needs Ember Bolt Lv 2</c>.</summary>
    public static string Needs(string skill, int level) => "Needs " + skill + " Lv " + level.ToString(CultureInfo.InvariantCulture);

    /// <summary>A passive skill's tag.</summary>
    public const string Passive = "Passive";

    /// <summary>T-816: a learned active skill's row in the Skills panel, while the skill is on the skill bar: which slot (numbered as the bar numbers them).</summary>
    public static string OnBarSlot(int index) => "Bar " + (index + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>T-1082: the number on the skill arc's page button: the page shown, 1 first.</summary>
    public static string SkillPageNumber(int page) => (page + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>T-1082: the page button's name for a screen reader and a tooltip: which page shows, of how many, and what a tap does.</summary>
    public static string SkillPageName(int page, int pages) =>
        "Skill page " + (page + 1).ToString(CultureInfo.InvariantCulture) + " of " + pages.ToString(CultureInfo.InvariantCulture) + ". Tap for the next page.";

    /// <summary>T-1082: the word under the page button in the Skills panel's bar, where the slots have their numbers.</summary>
    public const string SkillPageWord = "Page";

    /// <summary>T-1082: the page button in the Skills panel's bar, beside the slots: the page shown of how many.</summary>
    public static string SkillPageShort(int page, int pages) =>
        "Page " + (page + 1).ToString(CultureInfo.InvariantCulture) + "/" + pages.ToString(CultureInfo.InvariantCulture);

    /// <summary>T-816: a learned active skill's row in the Skills panel, while the skill is off the skill bar.</summary>
    public const string OffTheBar = "Not on bar";

    /// <summary>T-816: the hint under a learned active skill's row: how to put it on the bar or take it off.</summary>
    public const string HoldToPlace = "Hold the row, then drag it onto the bar. Drag a bar skill onto Remove to take it off.";

    /// <summary>T-816: the remove target (the Skills button while a skill on the bar is dragged): a drop there takes the skill off the bar.</summary>
    public const string RemoveFromBar = "Remove";

    /// <summary>T-1031: the heading over the skill panel's job list.</summary>
    public const string JobListHeading = "Change job";

    /// <summary>T-1031: a job row's state in words (never by colour alone): the server lets the player change to it now.</summary>
    public const string JobOpen = "Open to you now";

    /// <summary>T-1031: a job row's state in words: not open, and the client is not told which requirement is missing.</summary>
    public const string JobClosed = "Not available yet";

    /// <summary>
    /// T-1031: a job's row in the skill panel: its name and its state, and under them its short description, e.g.
    /// <c>Scout   (Open to you now)</c> over <c>Fast and far-sighted.</c>. The selected row's name is in square brackets, as chosen options are elsewhere.
    /// </summary>
    public static string JobRow(string job, bool open, string? description, bool selected) =>
        (selected ? Chosen(job) : job) + "   (" + (open ? JobOpen : JobClosed) + ")" + (description is { Length: > 0 } ? "\n" + description : string.Empty);

    /// <summary>T-1031: the button under the rows while open jobs are further down the list: a tap scrolls to them.</summary>
    public static string JobsOpen(int count) => "Jobs open: " + count.ToString(CultureInfo.InvariantCulture);

    /// <summary>T-1031: the button that starts a job change for the selected job (it asks once more).</summary>
    public const string ChangeJob = "Change job";

    /// <summary>T-1031: the button that confirms the job change.</summary>
    public const string ConfirmChangeJob = "Yes, change job";

    /// <summary>T-1031: the hint for a selected job that is open.</summary>
    public static string JobOffer(string job) => job + " is open to you now. Tap " + ChangeJob + " to move to it.";

    /// <summary>T-1031: the hint for a selected job that is not open; the server has not said what is missing.</summary>
    public static string JobUnavailable(string job) => job + " is not available yet. It shows as open here once you qualify.";

    /// <summary>T-1031: what the skill panel asks before a job change, naming the job and the one left, e.g. <c>Become Scout and leave Wanderer? There may be no way back.</c> Kept short: it stands outside the scroll list, over its two buttons.</summary>
    public static string ChangeJobQuestion(string job, string current) =>
        "Become " + job + " and leave " + current + "? There may be no way back.";

    /// <summary>The skill bar's cooldown text, whole seconds left rounded up.</summary>
    public static string CooldownLeft(double seconds) => Math.Ceiling(seconds).ToString(CultureInfo.InvariantCulture) + "s";

    /// <summary>The flash when a skill needs a target (T-502): tap an enemy.</summary>
    public static string TapTarget(string skill) => skill + ": tap a target";

    /// <summary>The flash when a skill needs a cell: tap the ground.</summary>
    public static string TapGround(string skill) => skill + ": tap the ground";

    /// <summary>The flash for a refused skill intent (a "Skill reasons" term); empty for a reason that needs no word.</summary>
    public static string SkillRefused(string reason) => reason switch
    {
        SkillReasons.NotLearned => "You have not learned that.",
        SkillReasons.LevelTooHigh => "You have not learned that level.",
        SkillReasons.PassiveSkill => "That works by itself.",
        SkillReasons.NotEnoughSp => "Not enough SP.",
        SkillReasons.CannotAfford => "You cannot afford that.",   // T-1009: a skill's currency cost
        SkillReasons.OnCooldown => "Not ready yet.",
        SkillReasons.WrongWeapon => "Your weapon cannot do that.",
        SkillReasons.OutOfRange or "no_line_of_sight" => "You cannot reach that.",
        SkillReasons.SafeZone => "Not here.",
        SkillReasons.InvalidTarget => "That is not a target for it.",
        SkillReasons.TargetGone or SkillReasons.TargetDead => "That target is gone.",
        SkillReasons.CannotUseSkills => "You cannot use skills right now.",
        SkillReasons.NotEnoughPoints => "No skill points left.",
        SkillReasons.NotInTree => "Your job cannot learn that.",
        SkillReasons.AtMaxLevel => "Already at its highest level.",
        SkillReasons.PrerequisiteNotMet => "Learn the skill before it first.",
        SkillReasons.BaseLevelTooLow => "Your level is too low for that job.",
        SkillReasons.JobLevelTooLow => "Your job level is too low for that job.",
        SkillReasons.QuestNotCompleted => "A quest for that job is not done yet.",
        SkillReasons.NotUnlocked => "That job is not open to you yet.",
        SkillReasons.WrongParentJob or SkillReasons.SameJob or SkillReasons.UnknownJob or SkillReasons.UnknownSkill => "That is not possible.",
        _ => string.Empty,
    };

    /// <summary>Cancels a pending choice (card target or refine).</summary>
    public const string Cancel = "Cancel";

    /// <summary>The hint above the equipment a selected card fits.</summary>
    public const string PickEquipmentForCard = "Set the card in (it stays there for good):";

    /// <summary>A selected card that fits nothing the player has.</summary>
    public const string NothingFitsCard = "Nothing you have can hold this card.";

    /// <summary>A card target button: the equipment's line and, while worn, its slot.</summary>
    public static string CardTarget(string equipmentLine, string? slot) => slot is null ? equipmentLine : equipmentLine + " (" + SlotName(slot) + ")";

    /// <summary>
    /// What refining offers, from the bundle's refine step for the next level: the chance, the material (with how many are carried) and what a failure does.
    /// Every number comes from the bundle; nothing here is a client constant.
    /// </summary>
    public static string RefineOffer(string item, int nextLevel, int successPercent, string material, int quantity, int carried, string failure)
    {
        var outcome = failure switch
        {
            RefineFailures.Down => "it loses a level",
            RefineFailures.Break => "it breaks and is gone, with its cards",
            _ => "it stays as it is",
        };
        return "Refine " + item + " to +" + nextLevel.ToString(CultureInfo.InvariantCulture) + ": " + successPercent.ToString(CultureInfo.InvariantCulture)
            + "% chance. Uses " + material + " x" + quantity.ToString(CultureInfo.InvariantCulture) + " (you have " + carried.ToString(CultureInfo.InvariantCulture)
            + "), success or not. If it fails, " + outcome + ".";
    }

    /// <summary>
    /// T-1022: under the refine offer while the refine service was opened by the player's own skill. The chance above is the bundle's (the NPC's); the server adds
    /// the skill's bonus, which the client is not told as a number, so the text says only that it is better.
    /// </summary>
    public const string RefineBySkill = "Opened by your skill: your refine bonus is added to this chance, and your name goes on the item if it works.";

    /// <summary>T-1022: the crafter's stamp of an item, as the server named it, e.g. <c>Refined by Mika</c>.</summary>
    public static string RefinedBy(string crafter) => "Refined by " + crafter;

    /// <summary>T-1022: an item's line with its crafter's stamp on a second line when it has one (the bag's selected item, a trade's offered entry).</summary>
    public static string WithCrafter(string line, string? crafter) => string.IsNullOrEmpty(crafter) ? line : line + "\n" + RefinedBy(crafter);

    /// <summary>Refining is over for this item.</summary>
    public static string RefineMaxed(string item) => item + " cannot be refined any further.";

    /// <summary>The button that opens the inventory panel.</summary>
    public const string Bag = "Bag";

    /// <summary>The inventory panel's title.</summary>
    public const string BagTitle = "Bag and equipment";

    /// <summary>Uses a consumable.</summary>
    public const string Use = "Use";

    /// <summary>Puts an item on.</summary>
    public const string Equip = "Equip";

    /// <summary>Takes an item off.</summary>
    public const string Unequip = "Take off";

    /// <summary>Puts an item on the ground.</summary>
    public const string Drop = "Drop";

    /// <summary>The panel's hint while nothing is selected.</summary>
    public const string PickAnItem = "Tap an item to use, wear, refine or drop it.";

    /// <summary>An empty equipment slot.</summary>
    public const string EmptySlot = "(empty)";

    /// <summary>An inventory button: the item's name and, for a stack, the count.</summary>
    public static string ItemCount(string name, int quantity) =>
        quantity > 1 ? name + " x" + quantity.ToString(CultureInfo.InvariantCulture) : name;

    /// <summary>The weight line, with the weight state when it limits anything.</summary>
    public static string Weight(int weight, int limit, string load)
    {
        var line = "Weight " + weight.ToString(CultureInfo.InvariantCulture) + " / " + limit.ToString(CultureInfo.InvariantCulture);
        return load switch
        {
            WeightStates.Burdened => line + " (heavy: no regeneration)",
            WeightStates.Overweight => line + " (too heavy to fight)",
            _ => line,
        };
    }

    /// <summary>The entry count, e.g. <c>12 / 100 items</c>.</summary>
    public static string EntryCount(int count, int slots) => count.ToString(CultureInfo.InvariantCulture) + " / " + slots.ToString(CultureInfo.InvariantCulture) + " items";

    /// <summary>An equipment slot's label (an "Equipment slots" term).</summary>
    public static string SlotName(string slot) => slot switch
    {
        EquipSlots.HeadTop => "Head",
        EquipSlots.HeadMid => "Face",
        EquipSlots.HeadLow => "Mouth",
        EquipSlots.Body => "Body",
        EquipSlots.Weapon => "Weapon",
        EquipSlots.Shield => "Shield",
        EquipSlots.Garment => "Cloak",
        EquipSlots.Footgear => "Feet",
        EquipSlots.Accessory1 => "Ring 1",
        EquipSlots.Accessory2 => "Ring 2",
        _ => slot,
    };

    /// <summary>An equipment slot button: its label and what is worn there.</summary>
    public static string SlotButton(string slot, string? item) => SlotName(slot) + ": " + (item ?? EmptySlot);

    /// <summary>The flash for a level reached.</summary>
    public static string LevelUp(int level) => "Level " + level.ToString(CultureInfo.InvariantCulture) + "!";

    /// <summary>The flash for a job level reached.</summary>
    public static string JobLevelUp(int level) => "Job level " + level.ToString(CultureInfo.InvariantCulture) + "!";

    /// <summary>The info panel's second line for a kind of entity (an <c>EntityKinds</c> term). A dead one says so.</summary>
    public static string EntityKind(string kind, bool dead)
    {
        var label = kind switch
        {
            EntityKinds.Player => "Adventurer",
            EntityKinds.Monster => "Monster",
            EntityKinds.Npc => "Villager",
            EntityKinds.Item => "Item on the ground",
            _ => string.Empty,
        };
        return dead && label.Length > 0 ? label + " (defeated)" : label;
    }

    /// <summary>The button that cycles the UI size, showing the current one (a percentage).</summary>
    /// <summary>The settings button (sound and, since T-812, the minimap).</summary>
    public const string Options = "Options";

    /// <summary>T-812: the settings switch of the corner minimap.</summary>
    public static string MinimapSetting(bool on) => on ? "Minimap on" : "Minimap off";

    /// <summary>T-1092 batch c (D-1091 choice 7): the Options switch of the effects: full, or reduced (others' lasting looks and the zones' accents off).</summary>
    public static string EffectsSetting(bool reduced) => reduced ? "Effects reduced" : "Effects full";

    /// <summary>T-1064: the Options switch of the floating stick.</summary>
    public static string StickSetting(bool on) => on ? "Stick on" : "Stick off";

    /// <summary>T-1064: the Options switch of the stick's side (right: the HUD mirrored, the skill arc on the left).</summary>
    public static string StickSideSetting(bool right) => right ? "Stick right" : "Stick left";

    /// <summary>T-812: the chat panel's button that opens the full map (beside Party and Guild).</summary>
    public const string Map = "Map";

    /// <summary>T-812: the line under the full map's title.</summary>
    public const string MapTapToWalk = "Tap a place to walk there.";

    /// <summary>Closes the sound settings.</summary>
    public const string Close = "Close";

    /// <summary>The button of a dialogue node without choices that goes on (T-601).</summary>
    public const string DialogueContinue = "Continue";

    /// <summary>The line under a dialogue node that makes the player wait (T-1017): the whole seconds left before its buttons work.</summary>
    public static string DialogueWait(int seconds) => "Please wait... " + seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The button of a dialogue's last node, which ends it.</summary>
    public const string DialogueDone = "Goodbye";

    /// <summary>What an NPC without a name in the bundle is called (a speaker the display bundle does not know).</summary>
    public const string DialogueUnknownSpeaker = "Someone";

    /// <summary>The flash for a refused talk or dialogue choice (a "Dialogue reasons" term); empty for one that needs no word.</summary>
    public static string DialogueRefused(string reason) => reason switch
    {
        DialogueReasons.TargetGone => "They are not here.",
        DialogueReasons.InvalidTarget => "There is nobody to talk to.",
        DialogueReasons.NoDialogue => "They have nothing to say.",
        DialogueReasons.Unreachable => "You cannot get there.",
        DialogueReasons.InvalidChoice => "That is no longer possible.",
        DialogueReasons.Busy => "One moment.",
        DialogueReasons.TooSoon => "One moment.",
        DialogueReasons.MissingItem => "You do not have what that needs.",
        DialogueReasons.InventoryFull => "Your bag is full.",
        DialogueReasons.TooHeavy => "Too heavy to carry.",
        DialogueReasons.CannotAfford => "You cannot pay for that.",   // T-818: a service's fee
        _ => string.Empty,   // dead, cancelled: nothing to say
    };

    /// <summary>A bus volume button, e.g. <c>Music 70%</c>.</summary>
    public static string BusVolume(string name, double volume) => name + " " + Math.Round(volume * 100).ToString(CultureInfo.InvariantCulture) + "%";

    /// <summary>The mute switch.</summary>
    public static string Mute(bool muted) => muted ? "Sound off" : "Sound on";

    public static string UiSize(double scale) => "UI " + Math.Round(scale * 100).ToString(CultureInfo.InvariantCulture) + "%";

    /// <summary>The small connection indicator: a phase in one or two words.</summary>
    public static string Connection(ConnectionPhase phase) => phase switch
    {
        ConnectionPhase.Online => "Online",
        ConnectionPhase.Connecting or ConnectionPhase.AwaitingWelcome => "Connecting",
        ConnectionPhase.Backoff => "Offline",
        ConnectionPhase.LoggingOut => "Leaving",
        _ => string.Empty,
    };

    /// <summary>The HUD's HP line.</summary>
    public static string Hp(int hp, int max) => "HP " + hp.ToString(CultureInfo.InvariantCulture) + " / " + max.ToString(CultureInfo.InvariantCulture);

    /// <summary>The HUD's SP line.</summary>
    public static string Sp(int sp, int max) => "SP " + sp.ToString(CultureInfo.InvariantCulture) + " / " + max.ToString(CultureInfo.InvariantCulture);

    /// <summary>The HUD's EXP line (<paramref name="next"/> 0 means the cap).</summary>
    public static string Exp(int level, long exp, long next) =>
        "Lv " + level.ToString(CultureInfo.InvariantCulture) + "  EXP " + exp.ToString(CultureInfo.InvariantCulture) +
        (next > 0 ? " / " + next.ToString(CultureInfo.InvariantCulture) : string.Empty);

    // ---- quests (T-602) ----------------------------------------------------------------------------------------------------------------------

    /// <summary>The tracker when no quest is active (it opens the quest log like the tracker does).</summary>
    public const string QuestsButton = "Quests";

    /// <summary>The quest log's title.</summary>
    public const string QuestLogTitle = "Quests";

    /// <summary>The heading over the active quests.</summary>
    public const string ActiveQuests = "Active";

    /// <summary>The heading over the completed quests.</summary>
    public const string CompletedQuests = "Completed";

    /// <summary>The log line when no quest is active: where quests come from.</summary>
    public const string NoActiveQuests = "No quests yet. Talk to people with a ! over their heads.";

    /// <summary>The log line when nothing is completed yet.</summary>
    public const string NoCompletedQuests = "None yet.";

    /// <summary>The log's button that puts a quest in the tracker.</summary>
    public const string Track = "Track";

    /// <summary>The log's button that drops a quest (the server forgets its progress).</summary>
    public const string Abandon = "Abandon";

    /// <summary>The confirmation of Abandon: progress is lost and nothing comes back.</summary>
    public const string ConfirmAbandon = "Abandon it (progress is lost)";

    /// <summary>A step line of the log: <c>Step 2/3: text</c>.</summary>
    public static string QuestStep(int index, int count, string text) =>
        "Step " + (index + 1).ToString(CultureInfo.InvariantCulture) + "/" + Math.Max(1, count).ToString(CultureInfo.InvariantCulture) + ": " + text;

    /// <summary>One objective with its counter, e.g. <c>Gel Slime 3/5</c>; <paramref name="target"/> is the display name of what it is about.</summary>
    public static string QuestObjective(string type, string target, int have, int need)
    {
        var count = have.ToString(CultureInfo.InvariantCulture) + "/" + need.ToString(CultureInfo.InvariantCulture);
        var done = have >= need ? " (done)" : string.Empty;
        return type switch
        {
            QuestObjectiveTypes.Kill => "Defeat " + target + " " + count,
            QuestObjectiveTypes.Collect => target + " " + count,
            QuestObjectiveTypes.Talk => "Talk to " + target + done,
            QuestObjectiveTypes.Reach => "Reach the spot (" + target + ")" + done,
            QuestObjectiveTypes.Level => "Base level " + count,
            QuestObjectiveTypes.Job => "Become " + target + done,
            QuestObjectiveTypes.UseItem => "Use " + target + " " + count,
            QuestObjectiveTypes.Equip => "Wear " + target + done,
            QuestObjectiveTypes.Refine => "Try an upgrade " + count,
            QuestObjectiveTypes.DuoCheckIn => "Check in with your duo" + done,
            QuestObjectiveTypes.ClearDungeon => (string.IsNullOrEmpty(target) ? "Clear a dungeon " : "Clear " + target + " ") + count,
            _ => target + " " + count,
        };
    }

    // ---- the daily checklist (T-1016). Every name in it (the track, its points, a chest, a voucher) is the server's, from content. ----

    /// <summary>The checklist's points line: the points' name and today's count.</summary>
    public static string TrackPoints(string pointsName, int points, int max) =>
        pointsName + ": " + points.ToString(CultureInfo.InvariantCulture) + "/" + max.ToString(CultureInfo.InvariantCulture);

    /// <summary>One entry of the checklist: a mark, the task and what it is worth. The mark is text, so it does not depend on colour.</summary>
    public static string TrackEntry(string name, int points, bool done) => (done ? "[x] " : "[  ] ") + name + " (+" + points.ToString(CultureInfo.InvariantCulture) + ")";

    /// <summary>One milestone of the checklist: its name, when it has one, and the points it needs.</summary>
    public static string TrackMilestone(string? name, int points, string pointsName)
    {
        var needs = points.ToString(CultureInfo.InvariantCulture) + " " + pointsName;
        return string.IsNullOrEmpty(name) ? needs : name + " (" + needs + ")";
    }

    /// <summary>A milestone's button when it can be claimed.</summary>
    public const string TrackClaim = "Claim";

    /// <summary>A milestone's button once it was claimed today.</summary>
    public const string TrackClaimed = "Claimed";

    /// <summary>A milestone's button while today's points do not reach it.</summary>
    public const string TrackLocked = "Locked";

    /// <summary>The checklist's voucher line: the voucher's name and how many are held.</summary>
    public static string TrackVouchers(string voucherName, int count) => voucherName + ": " + count.ToString(CultureInfo.InvariantCulture);

    /// <summary>The checklist's line about the missed day a voucher would make up for; without one, that there is none.</summary>
    public static string TrackMissed(int? points, int max, string pointsName) => points is { } had
        ? "Missed day: " + had.ToString(CultureInfo.InvariantCulture) + "/" + max.ToString(CultureInfo.InvariantCulture) + " " + pointsName + ". One voucher pays its open chests."
        : "No missed day to catch up.";

    /// <summary>The voucher button.</summary>
    public static string TrackUseVoucher(string voucherName) => "Use " + voucherName;

    /// <summary>The voucher button after its first press: a voucher is spent for good, so it asks once more.</summary>
    public const string TrackConfirmVoucher = "Tap again to use";

    /// <summary>When the checklist starts over, from the server's times; empty when unknown.</summary>
    public static string TrackResets(double? seconds) => EventLeft(seconds) is { Length: > 0 } left ? "Starts over in " + left + "." : string.Empty;

    /// <summary>The flash for a refused claim or voucher (a "Track reasons" term).</summary>
    public static string TrackRefused(string reason) => reason switch
    {
        TrackReasons.NotEnoughPoints => "Not enough points for that yet.",
        TrackReasons.AlreadyClaimed => "You already claimed that today.",
        TrackReasons.NoVoucher => "You have no voucher left.",
        TrackReasons.NoMissedDay => "There is no missed day to catch up.",
        TrackReasons.Busy => "One moment: the last claim is still being paid.",
        TrackReasons.InventoryFull => "Make room in your bag to claim this.",
        TrackReasons.TooHeavy => "Carry less to claim this.",
        _ => "That cannot be claimed.",
    };

    /// <summary>Why a met step waits (a "Quest reasons" term): the turn-in's items need room.</summary>
    public static string QuestHeld(string reason) => reason switch
    {
        QuestReasons.InventoryFull => "Make room in your bag to turn this in.",
        QuestReasons.TooHeavy => "Carry less to turn this in.",
        QuestReasons.MissingItem => "Some items it needs are gone.",
        _ => "Waiting.",
    };

    /// <summary>The flash for a quest change (a "Quest changes" term) of the quest named <paramref name="quest"/>; empty for <c>progress</c>.</summary>
    public static string QuestChange(string change, string quest) => change switch
    {
        QuestChanges.Accepted => "New quest: " + quest,
        QuestChanges.StepDone => "Quest updated: " + quest,
        QuestChanges.Completed => "Quest complete: " + quest,
        QuestChanges.Abandoned => "Quest abandoned: " + quest,
        _ => string.Empty,
    };

    // ---- the autopilot (T-605) ----

    /// <summary>The log's tick on a quest that is not in the run.</summary>
    public const string AutopilotAdd = "Add to autopilot";

    /// <summary>The log's tick on a quest in the run, with its place (1 for the first).</summary>
    public static string AutopilotTicked(int order) => "Autopilot: #" + order.ToString(CultureInfo.InvariantCulture);

    /// <summary>Moves a ticked quest earlier in the run.</summary>
    public const string AutopilotEarlier = "Earlier";

    /// <summary>Moves a ticked quest later in the run.</summary>
    public const string AutopilotLater = "Later";

    /// <summary>The log's button that starts the run.</summary>
    public const string AutopilotStart = "Start autopilot";

    /// <summary>The log's button that stops a run.</summary>
    public const string AutopilotStop = "Stop autopilot";

    /// <summary>The log's line over Start and Stop: the run's order, as quest names.</summary>
    public static string AutopilotQueue(string names) => "Run order: " + names;

    /// <summary>The log's line while nothing is ticked.</summary>
    public const string AutopilotNothingTicked = "Nothing ticked yet.";

    /// <summary>What the autopilot does (an "Autopilot activities" term), for the indicator.</summary>
    public static string AutopilotDoing(string? doing) => doing switch
    {
        AutopilotActivities.Travelling => "travelling",
        AutopilotActivities.Hunting => "hunting",
        AutopilotActivities.Gathering => "gathering",
        AutopilotActivities.Talking => "talking",
        AutopilotActivities.Waiting => "waiting",
        AutopilotActivities.Fighting => "fighting",
        AutopilotActivities.Returning => "returning",
        AutopilotActivities.Following => "following",   // T-1097
        AutopilotActivities.Healing => "healing",
        AutopilotActivities.Buffing => "buffing",
        AutopilotActivities.Assisting => "assisting",
        _ => "playing",
    };

    /// <summary>The indicator's first line while a run plays: the tap stops it.</summary>
    public static string AutopilotRunning(string? doing) => "Stop autopilot: " + AutopilotDoing(doing);

    /// <summary>The indicator's first line while a run waits: the tap stops it.</summary>
    public const string AutopilotPausedTitle = "Stop autopilot: paused";

    /// <summary>
    /// What the player can do about a pause (an "Autopilot pauses" term); <paramref name="detail"/> is the level, job or item's name it waits for, when known.
    /// </summary>
    public static string AutopilotPause(string? reason, string? detail) => reason switch
    {
        AutopilotPauses.NeedsLevel => detail is null ? "Raise your level to go on." : "Reach level " + detail + " to go on.",
        AutopilotPauses.NeedsJob => detail is null ? "Change your job to go on." : "Become " + detail + " to go on.",
        AutopilotPauses.NeedsEquip => detail is null ? "Put on the gear it needs to go on." : "Wear " + detail + " to go on.",
        AutopilotPauses.NeedsItemUse => detail is null ? "Use the item it needs to go on." : "Use " + detail + " to go on.",
        AutopilotPauses.NoSource => "Nothing gives what it needs. Take over.",
        AutopilotPauses.Unreachable => "No way there. Take over.",
        AutopilotPauses.NoProgress => "Nothing is moving. Take over.",
        AutopilotPauses.NoSafeChoice => "It needs your choice. Take over.",
        _ => "Waiting for you.",
    };

    /// <summary>The flash when a run ends (an "Autopilot stops" term): always says why.</summary>
    public static string AutopilotEnded(string? reason) => reason switch
    {
        AutopilotStops.Finished => "Autopilot finished: every quest is done.",
        AutopilotStops.Stopped => "Autopilot stopped.",
        AutopilotStops.ManualInput => "Autopilot stopped: you took over.",
        AutopilotStops.Died => "Autopilot stopped: you died.",
        AutopilotStops.Logout or AutopilotStops.Disconnected => "Autopilot stopped: the connection ended.",
        AutopilotStops.BagFull => "Autopilot stopped: your bag is full.",
        AutopilotStops.TimeLimit => "Autopilot stopped: no time left today.",
        AutopilotStops.QuestAbandoned => "Autopilot stopped: you dropped its quest.",
        _ => "Autopilot stopped.",
    };

    /// <summary>The flash for a dungeon's door that did not open (T-1020, an "Instance reasons" term); empty for any other reason of a refused move.</summary>
    public static string InstanceRefused(string reason) => reason switch
    {
        InstanceReasons.PartyTooLarge => "Your party is too big for this dungeon.",
        InstanceReasons.InstanceFull => "Your party's dungeon is full.",
        InstanceReasons.LockedOut => "Cleared today. Back after the daily reset.",
        InstanceReasons.InCombat => "Not while you are fighting.",
        InstanceReasons.InstancesBusy => "The dungeons are busy. Try again soon.",
        InstanceReasons.NoBond => "A duo's trial. Team up with a duo first.",
        InstanceReasons.PartnerAway => "Your duo must be online to enter.",
        InstanceReasons.NoMatch => "Fighters only. Join from Guild war.",
        _ => string.Empty,
    };

    /// <summary>The flash for a refused start (an "Autopilot reasons" term); <paramref name="about"/> is the display name of the quest or skill it is about, if any.</summary>
    public static string AutopilotRefused(string reason, string? about = null) => reason switch
    {
        AutopilotReasons.Disabled => "Autopilot is switched off here.",
        AutopilotReasons.Dead => "You cannot use autopilot while dead.",
        AutopilotReasons.TimeLimit => "No autopilot time left today.",
        AutopilotReasons.EmptyQueue => "Tick a quest first.",
        AutopilotReasons.TooManyQuests => "Too many quests ticked.",
        AutopilotReasons.UnknownQuest or AutopilotReasons.NotActive => about is null ? "A ticked quest is not active." : about + " is not active.",
        AutopilotReasons.DuplicateQuest => about is null ? "A quest is ticked twice." : about + " is ticked twice.",
        AutopilotReasons.TooManySkills => "Too many skills on the skill bar.",
        AutopilotReasons.UnknownSkill or AutopilotReasons.NotLearned => about is null ? "A skill on the bar is not learned." : about + " is not learned.",
        AutopilotReasons.PassiveSkill => about is null ? "A passive skill cannot be used." : about + " is passive.",
        AutopilotReasons.LevelTooHigh => about is null ? "A skill is above its learned level." : about + " is above its learned level.",
        AutopilotReasons.Instance => "No autopilot inside a dungeon.",
        _ => "Autopilot could not start.",
    };

    // ---- auto-battle (T-811) ----

    /// <summary>The quest log's button that starts auto-battle where the character stands.</summary>
    public const string AutoBattleStart = "Auto-battle here";

    /// <summary>The button beside it: what the next auto-battle fights; a tap picks the next choice.</summary>
    public static string AutoBattleFilterButton(string filter) => "Fight: " + AutoBattleFilter(filter);

    /// <summary>A fight choice by itself (an "Auto-battle filters" term).</summary>
    public static string AutoBattleFilter(string filter) => filter switch
    {
        AutoBattleFilters.Nearby => "Nearby",
        AutoBattleFilters.Attackers => "Attackers",
        AutoBattleFilters.WithBosses => "+ Bosses",
        _ => filter,
    };

    /// <summary>The longest fight choice, for the layout check.</summary>
    public static string AutoBattleLongestFilter => AutoBattleFilters.All.Ordered.Select(AutoBattleFilter).OrderByDescending(s => s.Length).First();

    /// <summary>The indicator's first line while auto-battle runs: the tap stops it.</summary>
    public static string AutoBattleRunning(string? doing) => "Stop auto-battle: " + AutopilotDoing(doing);

    /// <summary>The indicator's second line while auto-battle runs.</summary>
    public const string AutoBattleArea = "Around where it started";

    /// <summary>The indicator while an auto-battle run waits (none does in this build; the server's word is shown as it comes).</summary>
    public const string AutoBattlePausedTitle = "Stop auto-battle: paused";

    /// <summary>The flash when an auto-battle run ends (an "Autopilot stops" term): always says why.</summary>
    public static string AutoBattleEnded(string? reason) => reason switch
    {
        AutopilotStops.Stopped => "Auto-battle stopped.",
        AutopilotStops.ManualInput => "Auto-battle stopped: you took over.",
        AutopilotStops.Died => "Auto-battle stopped: you died.",
        AutopilotStops.Logout or AutopilotStops.Disconnected => "Auto-battle stopped: the connection ended.",
        AutopilotStops.BagFull => "Auto-battle stopped: your bag is full.",
        AutopilotStops.TimeLimit => "Auto-battle stopped: no autopilot time left today.",
        AutopilotStops.LowHp => "Auto-battle stopped: your HP is low.",
        AutopilotStops.LeftArea => "Auto-battle stopped: you left the area.",
        AutopilotStops.NothingToFight => "Auto-battle stopped: nothing to fight here.",
        _ => "Auto-battle stopped.",
    };

    /// <summary>The flash for a refused auto-battle start (an "Auto-battle reasons" or shared "Autopilot reasons" term); <paramref name="about"/> is the skill's name, if any.</summary>
    public static string AutoBattleRefused(string reason, string? about = null) => reason switch
    {
        AutoBattleReasons.BattleDisabled => "Auto-battle is switched off here.",
        AutoBattleReasons.UnknownFilter => "That fight choice is not known here.",
        AutoBattleReasons.QuestsGiven => "Auto-battle could not start.",
        AutopilotReasons.Dead => "You cannot use auto-battle while dead.",
        AutopilotReasons.Instance => "No auto-battle inside a dungeon.",
        AutopilotReasons.TimeLimit => "No autopilot time left today.",
        AutopilotReasons.TooManySkills or AutopilotReasons.UnknownSkill or AutopilotReasons.NotLearned or AutopilotReasons.PassiveSkill or AutopilotReasons.LevelTooHigh =>
            AutopilotRefused(reason, about),
        _ => "Auto-battle could not start.",
    };

    // ---- support mode (T-1097) ----

    /// <summary>The party panel's button beside another member on this map: opens the support sheet for them.</summary>
    public const string SupportFollow = "Follow";

    /// <summary>The support sheet's title.</summary>
    public const string SupportTitle = "Support";

    /// <summary>The sheet's first line: whom the sheet is about and what the run does now (the server's word), or that it is not running.</summary>
    public static string SupportStatus(string leader, bool running, string? doing) =>
        running ? "Following " + leader + ": " + AutopilotDoing(doing) : "Follow " + leader + ", heal and buff the party.";

    /// <summary>The heading over the skill switches.</summary>
    public const string SupportSkillsHeading = "Skills it may use";

    /// <summary>A skill's switch, with its state in words (never by colour alone).</summary>
    public static string SupportSkill(string name, bool on) => (on ? "On: " : "Off: ") + name;

    /// <summary>What shows with an empty skill bar.</summary>
    public const string SupportNoSkills = "Put heals or buffs on your skill bar to use them here.";

    /// <summary>The heal share's button; null is the server's default.</summary>
    public static string SupportHealBelow(int? percent) =>
        "Heal below: " + (percent is { } p ? p.ToString(CultureInfo.InvariantCulture) + "%" : "default");

    /// <summary>The assist switch.</summary>
    public static string SupportAssist(bool on) => on ? "Assist: on" : "Assist: off";

    /// <summary>What assist does.</summary>
    public const string SupportAssistHint = "With assist on, it fights the leader's target when nobody needs a heal.";

    /// <summary>The sheet's main action while support mode is not running for this member.</summary>
    public static string SupportStart(string leader) => "Follow " + leader;

    /// <summary>The sheet's main action while it runs for this member.</summary>
    public const string SupportStop = "Stop following";

    /// <summary>The indicator's first line while support mode runs: the tap stops it.</summary>
    public static string SupportRunning(string? doing) => "Stop support: " + AutopilotDoing(doing);

    /// <summary>The indicator's second line: whom it follows.</summary>
    public static string SupportLeaderLine(string leader) => "Following " + leader;

    /// <summary>The flash when a support run ends (an "Autopilot stops" term): always says why.</summary>
    public static string SupportEnded(string? reason) => reason switch
    {
        AutopilotStops.Stopped => "Support stopped.",
        AutopilotStops.ManualInput => "Support stopped: you took over.",
        AutopilotStops.Died => "Support stopped: you died.",
        AutopilotStops.Logout or AutopilotStops.Disconnected => "Support stopped: the connection ended.",
        AutopilotStops.TimeLimit => "Support stopped: no support time left today.",
        AutopilotStops.LowHp => "Support stopped: your HP is low.",
        AutopilotStops.LeftArea => "Support stopped: you left the map.",
        AutopilotStops.LeaderLeftMap => "Support stopped: the leader left the map.",
        AutopilotStops.LeftParty => "Support stopped: you are no longer in one party.",
        AutopilotStops.LeaderDied => "Support stopped: the leader died.",
        AutopilotStops.LeaderLost => "Support stopped: no way to the leader.",
        _ => "Support stopped.",
    };

    /// <summary>The flash for a refused support start (a "Support reasons" term, or a shared "Autopilot reasons" one).</summary>
    public static string SupportRefused(string reason, string? about = null) => reason switch
    {
        SupportReasons.SupportDisabled => "Support mode is switched off here.",
        SupportReasons.MixedModes => "Support could not start.",
        SupportReasons.NotInParty => "You can only follow a member of your party.",
        SupportReasons.LeaderIsSelf => "You cannot follow yourself.",
        SupportReasons.LeaderAway => "That member is not on this map.",
        SupportReasons.LeaderDead => "That member is down.",
        SupportReasons.HealBelowOutOfRange => "That heal share is not allowed here.",
        AutopilotReasons.Dead => "You cannot use support while dead.",
        AutopilotReasons.Instance => "No support here: only in a party dungeon.",
        AutopilotReasons.TimeLimit => "No support time left today.",
        AutopilotReasons.TooManySkills or AutopilotReasons.UnknownSkill or AutopilotReasons.NotLearned or AutopilotReasons.PassiveSkill or AutopilotReasons.LevelTooHigh =>
            AutopilotRefused(reason, about),
        _ => "Support could not start.",
    };

    /// <summary>The flash for a refused quest start or abandon (a "Quest reasons" term).</summary>
    public static string QuestRefused(string reason) => reason switch
    {
        QuestReasons.AlreadyActive => "You are already on that quest.",
        QuestReasons.AlreadyCompleted => "You have done that quest.",
        QuestReasons.BaseLevelTooLow => "You need a higher level for that quest.",
        QuestReasons.WrongJob => "That quest is not for your job.",
        QuestReasons.QuestNotCompleted => "Finish the quests before it first.",
        QuestReasons.TooManyActive => "You have too many quests. Finish or abandon one.",
        QuestReasons.NotActive => "That quest is not active.",
        _ => "You cannot take that quest.",
    };

    // ---- the shop (T-603) ----

    /// <summary>The shop panel's heading.</summary>
    public const string ShopTitle = "Shop";

    /// <summary>The tab that lists what the shop sells.</summary>
    public const string ShopBuyTab = "Buy";

    /// <summary>The tab that lists the player's bag with the shop's prices.</summary>
    public const string ShopSellTab = "Sell";

    /// <summary>The button that buys the picked item.</summary>
    public const string ShopBuyButton = "Buy";

    /// <summary>The button that sells the picked item.</summary>
    public const string ShopSellButton = "Sell";

    /// <summary>The shop's hint while nothing is picked on the buy tab.</summary>
    public const string ShopPickToBuy = "Tap something to buy.";

    /// <summary>The shop's hint while nothing is picked on the sell tab.</summary>
    public const string ShopPickToSell = "Tap something in your bag to sell.";

    /// <summary>The sell tab when the bag holds nothing the shop will take.</summary>
    public const string ShopNothingToSell = "You have nothing the shop will buy.";

    /// <summary>The minus button of the quantity picker.</summary>
    public const string QuantityLess = "-";

    /// <summary>The bag's button that opens the wardrobe (T-708).</summary>
    public const string WardrobeButton = "Outfits";

    /// <summary>The wardrobe's heading.</summary>
    public const string WardrobeTitle = "Outfits";

    /// <summary>The wardrobe's button back to the bag.</summary>
    public const string BackToBag = "Bag";

    /// <summary>The choice that shows the gear in a slot.</summary>
    public const string OutfitNone = "My gear";

    /// <summary>What the wardrobe says while nothing is owned.</summary>
    public const string WardrobeEmpty = "No outfits yet. They change only how you look.";

    /// <summary>The line under the choices.</summary>
    public const string WardrobeHint = "Only looks: outfits never change what you can do. Your weapon always shows.";

    /// <summary>The line under the choices while outfits are hidden.</summary>
    public const string WardrobeHidden = "Outfits are hidden. Everyone sees your gear.";

    /// <summary>The wardrobe's switch.</summary>
    public static string HideOutfits(bool hidden) => hidden ? "Show outfits" : "Hide outfits";

    /// <summary>An outfit slot's label (an "Outfit slots" term).</summary>
    public static string OutfitSlot(string slot) => slot switch
    {
        OutfitSlots.Head => "Head",
        OutfitSlots.Face => "Face",
        OutfitSlots.Body => "Body",
        OutfitSlots.Back => "Back",
        OutfitSlots.Feet => "Feet",
        _ => slot,
    };

    /// <summary>The flash when an outfit is gained.</summary>
    public static string OutfitGained(string name) => "New outfit: " + name;

    /// <summary>The flash for a refused choice (an "Outfit reasons" term).</summary>
    public static string OutfitRefused(string reason) => reason switch
    {
        OutfitReasons.NotOwned => "You do not own that outfit.",
        OutfitReasons.SlotNotCovered => "That outfit has nothing for that place.",
        OutfitReasons.WrongGender => "That outfit does not fit this character.",
        _ => "That outfit does not exist.",
    };

    /// <summary>The plus button of the quantity picker.</summary>
    public const string QuantityMore = "+";

    /// <summary>The quantity picker's jump to the most allowed.</summary>
    public const string QuantityMax = "Max";

    /// <summary>The flash when a purchase went through.</summary>
    public static string Bought(string item) => "Bought: " + item;

    /// <summary>The flash when a sale went through.</summary>
    public static string Sold(string item) => "Sold: " + item;

    /// <summary>A shop row: the item with its price per unit, e.g. <c>Healing Draught - Crowns: 40</c> (an item the shop will not buy has no price).</summary>
    public static string ShopRow(string name, string currencyName, long? price) =>
        price is { } unit ? name + "  -  " + Currency(currencyName, unit) : name + "  -  " + ShopNoPrice;

    /// <summary>What a bag row shows as its price when the shop will not take the item.</summary>
    public const string ShopNoPrice = "not bought";

    /// <summary>The picker's count between its minus and plus buttons, e.g. <c>x5</c>.</summary>
    public static string QuantityLabel(int quantity) => "x" + quantity.ToString(CultureInfo.InvariantCulture);

    /// <summary>The picker's line: how many, and the total, e.g. <c>x5   Crowns: 200</c>.</summary>
    public static string ShopQuantity(int quantity, string currencyName, long? total) =>
        QuantityLabel(quantity) + "   " + (total is { } sum ? Currency(currencyName, sum) : "-");

    /// <summary>The line under the list while something is picked: the item, how many and the total, e.g. <c>Antidote x2   Crowns: 60</c>.</summary>
    public static string ShopPick(string name, int quantity, string currencyName, long? total) => name + " " + ShopQuantity(quantity, currencyName, total);

    /// <summary>The shop panel's heading line: its title and the balance, e.g. <c>Shop   Crowns: 150</c>.</summary>
    public static string ShopHeader(string currencyName, long currency) => ShopTitle + "   " + Currency(currencyName, currency);

    /// <summary>The bag's first line: the entry count and the currency (T-602), e.g. <c>12 / 100 items   Crowns: 150</c>.</summary>
    public static string BagHeader(int count, int slots, string currencyName, long currency) => EntryCount(count, slots) + "   " + Currency(currencyName, currency);

    /// <summary>The bag's currency line, e.g. <c>Crowns: 150</c>; <paramref name="name"/> is the bundle's currency name.</summary>
    public static string Currency(string name, long amount) =>
        (name.Length > 0 ? char.ToUpperInvariant(name[0]) + name.Substring(1) : "Money") + ": " + amount.ToString(CultureInfo.InvariantCulture);

    // ---------------- T-1046: the component kit ----------------

    /// <summary>A whole number with thousands separators, as every amount, count and weight is written: <c>1,480</c>.</summary>
    public static string Grouped(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>The refine level on an item cell: <c>+4</c>.</summary>
    public static string RefineMark(int level) => "+" + level.ToString(CultureInfo.InvariantCulture);

    /// <summary>The word on a cell whose item is worn.</summary>
    public const string CellWorn = "Worn";

    // ---------------- T-1046: the skill panel ----------------

    /// <summary>An amount with its currency, e.g. <c>1,480 pesos</c>; <paramref name="currencyName"/> is the bundle's.</summary>
    public static string Amount(long amount, string currencyName) => currencyName.Length > 0 ? Grouped(amount) + " " + currencyName : Grouped(amount);

    /// <summary>The skill panel's line under the job's name, e.g. <c>Job Lv 12 · Base Lv 24</c>.</summary>
    public static string SkillHeadLevels(int jobLevel, int baseLevel) =>
        "Job Lv " + jobLevel.ToString(CultureInfo.InvariantCulture) + " · Base Lv " + baseLevel.ToString(CultureInfo.InvariantCulture);

    /// <summary>The heading over the own job's skills in the tree: the job's name in capitals.</summary>
    public static string SkillSection(string job) => job.ToUpperInvariant();

    /// <summary>The heading over a parent job's skills in the tree, e.g. <c>FROM TRAINEE</c>.</summary>
    public static string SkillSectionFrom(string job) => "FROM " + job.ToUpperInvariant();

    /// <summary>The tag of a skill one point would raise now.</summary>
    public const string SkillCanLearn = "Can learn";

    /// <summary>The tag of a skill at its highest level.</summary>
    public const string SkillMax = "Max";

    /// <summary>The tag of a skill that is pressed to use it.</summary>
    public const string SkillActive = "Active";

    /// <summary>The tag of a skill that cannot be learned yet.</summary>
    public const string SkillLocked = "Locked";

    /// <summary>A skill's level in the detail, e.g. <c>Lv 3 / 5</c>.</summary>
    public static string SkillLevelOf(int level, int max) => "Lv " + level.ToString(CultureInfo.InvariantCulture) + " / " + max.ToString(CultureInfo.InvariantCulture);

    /// <summary>The cost table's column for the learned level, e.g. <c>Now · Lv 3</c>.</summary>
    public static string SkillNow(int level) => "Now · Lv " + level.ToString(CultureInfo.InvariantCulture);

    /// <summary>The cost table's column for the level a point would buy, e.g. <c>Next · Lv 4</c>.</summary>
    public static string SkillNext(int level) => "Next · Lv " + level.ToString(CultureInfo.InvariantCulture);

    /// <summary>The cost table's SP row.</summary>
    public const string SkillSpCost = "SP cost";

    /// <summary>The cost table's row for the currency a use costs, e.g. <c>Pesos per use</c>; <paramref name="currencyName"/> is the bundle's.</summary>
    public static string SkillCurrencyPerUse(string currencyName) =>
        (currencyName.Length > 0 ? char.ToUpperInvariant(currencyName[0]) + currencyName.Substring(1) : "Money") + " per use";

    /// <summary>The cost table's cooldown row.</summary>
    public const string SkillCooldown = "Cooldown";

    /// <summary>The detail's line for whom a skill is used on and from how far.</summary>
    public const string SkillTargetLabel = "Target";

    /// <summary>A time in seconds from milliseconds, e.g. <c>10 s</c>, <c>1.5 s</c>.</summary>
    public static string Seconds(long ms) => (ms / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " s";

    /// <summary>How a number changes at the next level, with its sign, e.g. <c>+2</c>, <c>-1</c>; the arrow beside it is the panel's.</summary>
    public static string SkillDiff(long delta) => (delta > 0 ? "+" : string.Empty) + Grouped(delta);

    /// <summary>The same for a time, e.g. <c>+0.5 s</c>.</summary>
    public static string SkillDiffSeconds(long deltaMs) => (deltaMs > 0 ? "+" : string.Empty) + Seconds(deltaMs);

    /// <summary>Whom a skill is used on, in words, from what the bundle says of it.</summary>
    public static string SkillTargetKind(bool ground, bool onSelf, bool friendly) =>
        ground ? "A spot on the ground" : onSelf ? "Yourself" : friendly ? "One ally" : "One enemy";

    /// <summary>The Target line, e.g. <c>One enemy · 2 cells · instant cast</c>; the range is left out for a skill used on oneself.</summary>
    public static string SkillTargetLine(string kind, int rangeCells, long castMs) =>
        kind + (rangeCells > 0 ? " · " + rangeCells.ToString(CultureInfo.InvariantCulture) + (rangeCells == 1 ? " cell" : " cells") : string.Empty) +
        " · " + (castMs > 0 ? Seconds(castMs) + " cast" : "instant cast");

    /// <summary>A requirement with the level the player has, e.g. <c>Needs Cabinet Ram Lv 3 (you have Lv 1)</c>.</summary>
    public static string NeedsHave(string skill, int level, int have) => Needs(skill, level) + " (you have Lv " + have.ToString(CultureInfo.InvariantCulture) + ")";

    /// <summary>The Learn button, e.g. <c>Learn Lv 4 · uses 1 of 3 points</c>.</summary>
    public static string LearnUses(int level, int points) =>
        "Learn Lv " + level.ToString(CultureInfo.InvariantCulture) + " · uses 1 of " + points.ToString(CultureInfo.InvariantCulture) + (points == 1 ? " point" : " points");

    /// <summary>The Learn button where there is little room, e.g. <c>Learn Lv 4 · 1 point</c>.</summary>
    public static string LearnShort(int level) => "Learn Lv " + level.ToString(CultureInfo.InvariantCulture) + " · 1 point";

    /// <summary>The Learn button with no point to spend, e.g. <c>Learn Lv 3 · needs 1 point</c>.</summary>
    public static string LearnNeedsPoint(int level) => "Learn Lv " + level.ToString(CultureInfo.InvariantCulture) + " · needs 1 point";

    /// <summary>Why Learn is off with no point to spend.</summary>
    public const string NoSkillPoints = "No skill points left.";

    /// <summary>The Learn button of a skill that needs another first: it names what to do instead, e.g. <c>Learn Cabinet Ram first</c>.</summary>
    public static string LearnFirst(string skill) => "Learn " + skill + " first";

    /// <summary>The button that places the selected skill without a drag: tap it, then a slot.</summary>
    public const string PutOnBar = "Put on bar";

    /// <summary>The same button while it waits for the slot: a second tap gives up.</summary>
    public const string PutOnBarCancel = "Cancel placing";

    /// <summary>The line while Put on bar waits for a slot.</summary>
    public const string TapASlot = "Tap a slot of your bar.";

    /// <summary>The line of a passive skill, where the bar's controls would be.</summary>
    public const string PassiveWorks = "Works by itself. A passive skill never goes on the bar.";

    /// <summary>The heading of the bar drawn in the skill panel.</summary>
    public const string YourBar = "Your bar";

    /// <summary>Under that heading.</summary>
    public const string YourBarHint = "drop a skill on a slot";

    /// <summary>The target that takes a skill off the bar, in the skill panel.</summary>
    public const string OffBarTarget = "Off the bar";

    /// <summary>The line over the bar's slots in the detail on a short screen.</summary>
    public const string BarCompactHint = "On your bar: tap a slot, or hold and drag";

    /// <summary>The help for a learned active skill where the bar is drawn in the panel.</summary>
    public const string SkillDragHelp = "Hold the skill and drag it onto a slot below, or tap Put on bar and then a slot. Drag it to Off the bar to remove it.";

    /// <summary>A bar slot's number in the panel.</summary>
    public static string BarSlotNumber(int index) => (index + 1).ToString(CultureInfo.InvariantCulture);

    // ---------------- T-1046: the shop ----------------

    /// <summary>The shop's keeper in the title bar, e.g. <c>Kuya Ben, Store Clerk</c>.</summary>
    public static string ShopKeeper(string name, string? title) => title is { Length: > 0 } ? name + ", " + title : name;

    /// <summary>A filter chip of the Buy tab; "All" carries the count, e.g. <c>All 38</c>.</summary>
    public static string ShopFilterName(Game.Client.Core.Shop.ShopFilter filter, int all) => filter switch
    {
        Game.Client.Core.Shop.ShopFilter.Supplies => "Supplies",
        Game.Client.Core.Shop.ShopFilter.Gear => "Gear",
        Game.Client.Core.Shop.ShopFilter.Other => "Other",
        _ => "All " + Grouped(all),
    };

    /// <summary>The tag on a card whose price the balance does not cover.</summary>
    public const string ShopShort = "Short";

    /// <summary>Under a cell of the Sell tab: what the shop pays for one, e.g. <c>15 each</c>.</summary>
    public static string ShopEach(long price) => Grouped(price) + " each";

    /// <summary>Under a cell the shop does not take.</summary>
    public const string ShopNotBought = "Not bought";

    /// <summary>The line over the Sell tab's grid, e.g. <c>What Kuya Ben pays is under each item</c>.</summary>
    public static string ShopPaysUnder(string keeper) => "What " + (keeper.Length > 0 ? keeper : "the shop") + " pays is under each item";

    /// <summary>The Sell tab with nothing to sell: the heading.</summary>
    public const string ShopNothingTitle = "Nothing to sell";

    /// <summary>And the sentence under it.</summary>
    public static string ShopNothingHelp(string keeper) =>
        "Your bag has nothing " + (keeper.Length > 0 ? keeper : "the shop") + " buys. Worn gear is sold from the bag after you take it off.";

    /// <summary>An item kind in words (an "Item kinds" term).</summary>
    public static string ItemKindName(string kind) => kind switch
    {
        ItemKinds.Consumable => "Supply",
        ItemKinds.Equip => "Gear",
        ItemKinds.Card => "Card",
        ItemKinds.Material => "Material",
        ItemKinds.Quest => "Quest item",
        ItemKinds.Ammo => "Ammo",
        _ => Words(kind),
    };

    /// <summary>A weapon type in words (a "Weapon types" term), e.g. <c>Mace</c>, <c>Sword 2h</c>.</summary>
    public static string WeaponTypeName(string type) => Words(type);

    private static string Words(string term)
    {
        if (term.Length == 0) return term;
        var words = term.Replace('_', ' ');
        return char.ToUpperInvariant(words[0]) + words.Substring(1);
    }

    /// <summary>The line under an item's name: its kind and, for gear, the weapon type or the slot it takes, e.g. <c>Weapon · Mace</c>, <c>Gear · Body</c>, <c>Material</c>.</summary>
    public static string ItemKindLine(string kind, string? weaponType, string? slot)
    {
        if (kind != ItemKinds.Equip) return ItemKindName(kind);
        if (weaponType is { Length: > 0 }) return SlotName(EquipSlots.Weapon) + " · " + WeaponTypeName(weaponType);
        return slot is { Length: > 0 } ? ItemKindName(kind) + " · " + SlotName(slot) : ItemKindName(kind);
    }

    /// <summary>The same line on the Sell tab, with what is carried, e.g. <c>Material · you carry 14</c>.</summary>
    public static string ItemCarried(string kindLine, int carried) => kindLine + " · you carry " + Grouped(carried);

    /// <summary>Who may wear an item, e.g. <c>Accounts Payable · from base Lv 10</c>; empty when anyone may at any level. <paramref name="jobs"/> are display names.</summary>
    public static string ItemLimits(IReadOnlyList<string> jobs, int minLevel)
    {
        var who = string.Join(", ", jobs);
        var level = minLevel > 1 ? "from base Lv " + minLevel.ToString(CultureInfo.InvariantCulture) : string.Empty;
        return who.Length > 0 && level.Length > 0 ? who + " · " + level : who + level;
    }

    /// <summary>An item's name with its refine level, e.g. <c>+2 Letter Opener</c>.</summary>
    public static string RefinedName(string name, int refine) => refine > 0 ? RefineMark(refine) + " " + name : name;

    /// <summary>The heading of the comparison, e.g. <c>COMPARED WITH WHAT YOU WEAR: +2 Letter Opener</c>; with <paramref name="slot"/> for a kind with two slots, which one.</summary>
    public static string ComparedWith(string? worn, string? slot) =>
        "COMPARED WITH WHAT YOU WEAR: " + (worn ?? "nothing") + (slot is { Length: > 0 } ? " (" + SlotName(slot) + ")" : string.Empty);

    /// <summary>The comparison's line for card slots.</summary>
    public const string CompareCardSlots = "Card slots";

    /// <summary>The comparison's line for the refine level.</summary>
    public const string CompareRefine = "Refine";

    /// <summary>A modifier's amount as written, e.g. <c>+1</c>, <c>+5%</c>, <c>-2</c>; an override is the plain number.</summary>
    public static string ModifierValue(string op, long amount) =>
        op == "override" ? Grouped(amount) : (amount >= 0 ? "+" : string.Empty) + Grouped(amount) + (op == "percent" ? "%" : string.Empty);

    /// <summary>The comparison's words, e.g. <c>24 more</c>, <c>5% less</c>, <c>same</c>; for a lower refine level <c>yours is +2</c>.</summary>
    public static string CompareWords(Game.Client.Core.Ui.Kit.CompareKind kind, long difference, bool percent, bool refine, int wornRefine)
    {
        if (kind == Game.Client.Core.Ui.Kit.CompareKind.Same) return "same";
        if (refine && kind == Game.Client.Core.Ui.Kit.CompareKind.Worse) return "yours is " + RefineMark(wornRefine);
        var amount = Grouped(Math.Abs(difference)) + (percent ? "%" : string.Empty);
        return amount + (kind == Game.Client.Core.Ui.Kit.CompareKind.Better ? " more" : " less");
    }

    /// <summary>The label of the stepper.</summary>
    public const string HowMany = "How many";

    /// <summary>The Buy sheet's total, e.g. <c>Total 750 pesos</c>; a dash when it does not fit a number.</summary>
    public static string ShopTotal(string currencyName, long? total) => "Total " + (total is { } sum ? Amount(sum, currencyName) : "-");

    /// <summary>The Sell sheet's total, e.g. <c>You get 75 pesos</c>.</summary>
    public static string ShopYouGet(string currencyName, long? total) => "You get " + (total is { } sum ? Amount(sum, currencyName) : "-");

    /// <summary>The Buy sheet's line under the total, e.g. <c>You have 1,240 pesos · 490 left after</c>; the second part is left out when the balance does not cover it.</summary>
    public static string ShopYouHave(string currencyName, long balance, long? after) =>
        "You have " + Amount(balance, currencyName) + (after is { } left && left >= 0 ? " · " + Grouped(left) + " left after" : string.Empty);

    /// <summary>The Sell sheet's line under the total, e.g. <c>15 pesos each · 1,315 pesos after</c>.</summary>
    public static string ShopSellLine(string currencyName, long each, long? after) =>
        Amount(each, currencyName) + " each" + (after is { } sum ? " · " + Amount(sum, currencyName) + " after" : string.Empty);

    /// <summary>The Buy button, e.g. <c>Buy 1 · 750 pesos</c>.</summary>
    public static string ShopBuyAction(int quantity, string currencyName, long? total) =>
        ShopBuyButton + " " + Grouped(quantity) + (total is { } sum ? " · " + Amount(sum, currencyName) : string.Empty);

    /// <summary>The Sell button, e.g. <c>Sell 5 · 75 pesos</c>.</summary>
    public static string ShopSellAction(int quantity, string currencyName, long? total) =>
        ShopSellButton + " " + Grouped(quantity) + (total is { } sum ? " · " + Amount(sum, currencyName) : string.Empty);

    /// <summary>Why Buy is off when the balance does not cover it, e.g. <c>You have 440: 310 short.</c></summary>
    public static string ShopCannotAfford(long balance, long shortBy) => "You have " + Grouped(balance) + ": " + Grouped(shortBy) + " short.";

    /// <summary>Why Buy is off with a full bag, e.g. <c>Bag full: 100 / 100. Sell or store something first.</c></summary>
    public static string ShopBagFull(int count, int slots) => "Bag full: " + OutOf(count, slots) + ". Sell or store something first.";

    /// <summary>The hint that the bag may not carry the purchase. A hint only: the server decides, so Buy stays on.</summary>
    public const string ShopTooHeavy = "Too heavy to carry. The store decides when you press Buy.";

    /// <summary>The shop's Back button where the sheet lies over the list.</summary>
    public const string BackToList = "Back";

    /// <summary>The words of the kit gallery (the layout check's view of every kit control, <c>run-e2e.ps1 -Run ui</c>): the longest each part is asked to show. Never seen by a player.</summary>
    public static class KitSample
    {
        /// <summary>The gallery's title.</summary>
        public const string Title = "Component kit";
        /// <summary>A skill's name at the longest the content allows (14 characters, ADR-005), for the pictures of the skill panel.</summary>
        public const string SkillName = "Wwwwww Wwwwwww";
        /// <summary>An item's name at the longest a shop card is drawn for (22 characters), for the pictures of the shop.</summary>
        public const string ItemName = "Wwwwwwwwwww Wwwwwwwwww";
        /// <summary>The header button.</summary>
        public const string Header = "Sort";
        /// <summary>The tabs; a count belongs in the words.</summary>
        public static readonly string[] Tabs = { "Carried 128", "Storage 1,480", "Guild" };
        /// <summary>The section headings.</summary>
        public const string Buttons = "BUTTONS · one primary per view";
        /// <summary>Rows.</summary>
        public const string Rows = "LIST ROWS";
        /// <summary>Cells.</summary>
        public const string Cells = "ITEM CELLS";
        /// <summary>Small parts.</summary>
        public const string Parts = "STEPPER, MONEY, PIPS, TAGS, STAMPS";
        /// <summary>Bars.</summary>
        public const string Bars = "BARS";
        /// <summary>Messages.</summary>
        public const string Messages = "MESSAGE LINES";
        /// <summary>Surfaces.</summary>
        public const string Surfaces = "WELL, CHIPS, WARNING";
        /// <summary>The detail sheet.</summary>
        public const string Detail = "DETAIL SHEET";
        /// <summary>Icons.</summary>
        public const string Icons = "ICONS AND GLYPHS";
        /// <summary>Button words.</summary>
        public const string Primary = "Buy 1 for 1,480";
        /// <summary>A secondary button.</summary>
        public const string Secondary = "Secondary";
        /// <summary>A danger button: a glyph and words.</summary>
        public const string Danger = "Yes, drop it";
        /// <summary>A button that is off.</summary>
        public const string Off = "Learn";
        /// <summary>Why it is off.</summary>
        public const string OffReason = "Off: you need 3 more skill points and job level 40 before this can be learned.";
        /// <summary>The small button.</summary>
        public const string Small = "Small";
        /// <summary>Tags.</summary>
        public const string TagCanLearn = "Can learn";
        /// <summary>A locked row's tag.</summary>
        public const string TagLocked = "Locked";
        /// <summary>At its maximum.</summary>
        public const string TagMax = "Max";
        /// <summary>Not enough.</summary>
        public const string TagShort = "Short";
        /// <summary>An outlined tag.</summary>
        public const string TagPlain = "Two-handed";
        /// <summary>A dark tag.</summary>
        public const string TagDark = "Lv 10";
        /// <summary>Captions under cells that cannot be used.</summary>
        public const string NotBought = "Not bought";
        /// <summary>Sold out.</summary>
        public const string SoldOut = "Sold out";
        /// <summary>Stamps.</summary>
        public const string StampBoss = "Boss";
        /// <summary>A phase stamp.</summary>
        public const string StampPhase = "Phase 2";
        /// <summary>Bar labels and values, in words.</summary>
        public static readonly string[] BarLabels = { "HP", "SP", "EXP", "Weight", "Heavy", "KPI", "Cast", "Boss" };
        /// <summary>The values beside the bars.</summary>
        public static readonly string[] BarValues = { "99,999 / 99,999", "74 / 96", "62%", "1,870 / 4,046", "3,702 / 4,046", "55 / 100", "1.2 s", "64%" };
        /// <summary>A toast.</summary>
        public const string Toast = "Saved to your wardrobe: a new outfit with a very long name to wrap";
        /// <summary>A refusal.</summary>
        public const string Refusal = "You cannot afford that.";
        /// <summary>The well's text.</summary>
        public const string WellText = "A content well holds a list, a grid or a paragraph such as this one, which wraps and is never cut.";
        /// <summary>A chip.</summary>
        public const string ChipText = "Chip";
        /// <summary>A dashed chip.</summary>
        public const string ChipOff = "Off chip";
        /// <summary>A warning line.</summary>
        public const string Warning = "Too heavy: over 90% of what you can carry, so skills are off until you drop or store something.";
        /// <summary>The detail sheet's line under the name.</summary>
        public const string DetailKind = "Weapon · two-handed · level 40";
        /// <summary>Its description.</summary>
        public const string DetailText = "A description comes from the display bundle and may run to several lines. The middle of the sheet scrolls; the actions under it never scroll away.";
        /// <summary>Fact names.</summary>
        public static readonly string[] FactKeys = { "Attack", "Weight", "Sells for" };
        /// <summary>Fact values.</summary>
        public static readonly string[] FactValues = { "1,480", "120", "12,345,678" };
        /// <summary>Comparison words.</summary>
        public const string MoreThanWorn = "more than worn";
        /// <summary>Less.</summary>
        public const string LessThanWorn = "less than worn";
        /// <summary>The same.</summary>
        public const string SameAsWorn = "same as worn";
        /// <summary>The confirmation's consequence.</summary>
        public const string Consequence = "It lands on the ground where anyone may pick it up.";
        /// <summary>The safe choice.</summary>
        public const string Keep = "Keep it";
        /// <summary>The tooltip's line under the name.</summary>
        public const string TooltipKind = "Debuff · 6 s left";
        /// <summary>The tooltip's text.</summary>
        public const string TooltipText = "25% more damage taken. Each stack burns every second, and the longest text a status has wraps inside the sheet.";

        /// <summary>The confirmation's sentence.</summary>
        public static string Drop(string name) => "Drop " + RefineMark(4) + " " + name + "?";
    }
    // ---- the HUD (T-1046) ----------------------------------------------------------------------------------------------------------------------

    /// <summary>The Menu button and the Menu sheet's title.</summary>
    public const string Menu = "Menu";

    /// <summary>The Attack button.</summary>
    public const string Attack = "Attack";

    /// <summary>The message line when Attack finds no living monster on the screen.</summary>
    public const string AttackNothing = "Nothing to attack here.";

    /// <summary>Above a skill slot whose target is out of the skill's range.</summary>
    public const string SlotTooFar = "Too far";

    /// <summary>Above a skill slot that waits for its target.</summary>
    public const string SlotTapTarget = "Tap a target";

    /// <summary>The boss frame's tag.</summary>
    public const string BossTag = "BOSS";

    /// <summary>Beside a cast bar.</summary>
    public const string Casting = "Casting";

    /// <summary>A fallen party member, in the party block.</summary>
    public const string PartyFallen = "Fallen";

    /// <summary>A party member who is away, in the party block.</summary>
    public const string PartyAway = "Away";

    /// <summary>The HP bar's label.</summary>
    public const string HpLabel = "HP";

    /// <summary>The SP bar's label.</summary>
    public const string SpLabel = "SP";

    /// <summary>The EXP bar's label.</summary>
    public const string ExpLabel = "EXP";

    /// <summary>The status sheet's title.</summary>
    public const string StatusSheetTitle = "Statuses";

    /// <summary>The status sheet with nothing to list.</summary>
    public const string StatusNone = "Nothing affects you now.";

    /// <summary>The question before logging out.</summary>
    public const string LogoutAsk = "Log out?";

    /// <summary>What logging out means.</summary>
    public const string LogoutConsequence = "Your character leaves the world. You can come back at any time.";

    /// <summary>The safe answer to the logout question.</summary>
    public const string LogoutStay = "Stay";

    /// <summary>The answer that logs out.</summary>
    public const string LogoutYes = "Yes, log out";

    /// <summary>The level badge on the ID card: <c>Lv 24</c>.</summary>
    public static string Level(int level) => "Lv " + level.ToString(CultureInfo.InvariantCulture);

    /// <summary>The ID card's first line: the character's name and its job, e.g. <c>Maricel · Accounts Payable</c>.</summary>
    public static string NameAndJob(string name, string job) => job.Length == 0 ? name : name.Length == 0 ? job : name + " · " + job;

    /// <summary>A value out of its most beside a bar, with thousands separators: <c>128,450 / 128,450</c>.</summary>
    public static string OutOf(long value, long max) => Grouped(value) + " / " + Grouped(max);

    /// <summary>A share as a whole percentage: <c>64%</c>. Never 0% while something is left.</summary>
    public static string Percent(double fraction)
    {
        var whole = (int)Math.Round(Math.Max(0, Math.Min(1, fraction)) * 100);
        if (whole == 0 && fraction > 0) whole = 1;
        return whole.ToString(CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>A counter: <c>12/30</c>.</summary>
    public static string Count(long have, long need) => have.ToString(CultureInfo.InvariantCulture) + "/" + need.ToString(CultureInfo.InvariantCulture);

    /// <summary>A boss's phase stamp: <c>Phase 2</c>.</summary>
    public static string BossPhase(int phase) => "Phase " + phase.ToString(CultureInfo.InvariantCulture);

    /// <summary>The time under a status icon: <c>42s</c>, <c>4m</c>, <c>2h</c>, and <c>on</c> for a status with no timer.</summary>
    public static string StatusTimer(int seconds) =>
        seconds > StatusNoTimerSeconds ? "on"
        : seconds >= 3_600 ? ((seconds + 3_599) / 3_600).ToString(CultureInfo.InvariantCulture) + "h"
        : seconds >= 60 ? ((seconds + 59) / 60).ToString(CultureInfo.InvariantCulture) + "m"
        : Math.Max(0, seconds).ToString(CultureInfo.InvariantCulture) + "s";

    /// <summary>A status's stacks: <c>×3</c>.</summary>
    public static string StatusStacks(int stacks) => "×" + stacks.ToString(CultureInfo.InvariantCulture);

    /// <summary>A status's kind in words.</summary>
    public static string StatusKind(bool debuff) => debuff ? "Debuff" : "Buff";

    /// <summary>The status sheet's line under a name: the kind, the stacks and the time left, e.g. <c>Debuff · ×3 · 6s left</c>.</summary>
    public static string StatusLine(bool debuff, int stacks, int seconds) =>
        StatusKind(debuff) + (stacks > 1 ? " · " + StatusStacks(stacks) : string.Empty) + (seconds > StatusNoTimerSeconds ? " · while it lasts" : " · " + StatusTimer(seconds) + " left");

    /// <summary>The letter after a currency cost on a skill slot: the first letter of the currency's name from the bundle, small (<c>p</c> for pesos).</summary>
    public static string CurrencyLetter(string? currencyName) => string.IsNullOrEmpty(currencyName) ? string.Empty : currencyName.Substring(0, 1).ToLowerInvariant();

    /// <summary>
    /// The cost badge under a skill slot: <c>26</c>; with a currency cost <c>16 · 22p</c>; while the SP is short <c>SP 26</c>. Empty when the skill costs nothing.
    /// </summary>
    public static string SlotCost(int spCost, long currencyCost, bool shortOfSp, string currencyLetter)
    {
        if (spCost <= 0 && currencyCost <= 0) return string.Empty;
        var sp = spCost.ToString(CultureInfo.InvariantCulture);
        if (shortOfSp) return SpLabel + " " + sp;
        return currencyCost > 0 ? sp + " · " + currencyCost.ToString(CultureInfo.InvariantCulture) + currencyLetter : sp;
    }

    /// <summary>The party block's one line: how many of the party stand, e.g. <c>Party 4/5</c>.</summary>
    public static string PartyStanding(int standing, int members) => Party + " " + Count(standing, members);

    /// <summary>The daily track's points on its chip: <c>55 / 100 KPI</c>.</summary>
    public static string TrackPoints(int points, int max, string pointsName) => OutOf(points, max) + (pointsName.Length > 0 ? " " + pointsName : string.Empty);

    /// <summary>How many of a track's milestones are claimed: <c>2 of 4</c>.</summary>
    public static string TrackClaimedOf(int claimed, int milestones) => claimed.ToString(CultureInfo.InvariantCulture) + " of " + milestones.ToString(CultureInfo.InvariantCulture);

    /// <summary>The daily track's tag on the shared chip: its name and points, e.g. <c>DTR 55</c>.</summary>
    public static string TrackTag(string name, int points) => name + " " + points.ToString(CultureInfo.InvariantCulture);

    /// <summary>The risk chip's first line: the mode's name and that it is on.</summary>
    public static string RiskChip(string mode) => mode + " " + RiskOn;

    /// <summary>The risk chip's second line: the pouch and how full it is, e.g. <c>Unbanked OT loot 4/20</c>.</summary>
    public static string RiskChipPouch(string? pouch, int used, int slots) => (string.IsNullOrEmpty(pouch) ? "Pouch" : pouch) + " " + Count(used, slots);

    /// <summary>The channel on the corner map: <c>Ch 2</c>.</summary>
    public static string ChannelShort(int number) => "Ch " + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>The live events' chip: the first event's name, and how many more are on.</summary>
    public static string EventChip(string name, int more) => more > 0 ? name + " +" + more.ToString(CultureInfo.InvariantCulture) : name;

    /// <summary>The Menu sheet's footer: the connection in words, the world and the channel, e.g. <c>Online · Sinag Central · Channel 2</c>.</summary>
    public static string ConnectionLine(string state, string? world, int channel) =>
        state + (string.IsNullOrEmpty(world) ? string.Empty : " · " + world) + (channel > 0 ? " · " + ChannelName(channel) : string.Empty);

    /// <summary>A Menu tile's word.</summary>
    public static string MenuTileWord(Game.Client.Core.Ui.MenuTile tile) => tile switch
    {
        Game.Client.Core.Ui.MenuTile.Bag => Bag,
        Game.Client.Core.Ui.MenuTile.Skills => Skills,
        Game.Client.Core.Ui.MenuTile.Quests => QuestsButton,
        Game.Client.Core.Ui.MenuTile.Party => Party,
        Game.Client.Core.Ui.MenuTile.Duo => Duo,
        Game.Client.Core.Ui.MenuTile.Guild => Guild,
        Game.Client.Core.Ui.MenuTile.Map => Map,
        Game.Client.Core.Ui.MenuTile.Options => Options,
        Game.Client.Core.Ui.MenuTile.Stats => Stats,
        Game.Client.Core.Ui.MenuTile.Outfits => "Outfits",
        Game.Client.Core.Ui.MenuTile.Queue => Queue,
        Game.Client.Core.Ui.MenuTile.Overtime => RiskButton,
        Game.Client.Core.Ui.MenuTile.War => War,
        _ => Chat,
    };

    /// <summary>Sample words for the HUD's layout check and pictures (T-1046): made-up player names and neutral words, used where the bundle and the server have nothing to show. Never content.</summary>
    public static class HudSample
    {
        /// <summary>Party members.</summary>
        public static readonly string[] Players = { "Tala", "Amihan", "Kiko", "Dayang" };
        /// <summary>The own character.</summary>
        public const string Own = "Maricel";
        /// <summary>A quest's name.</summary>
        public const string Quest = "A quest with a long name";
        /// <summary>Its first objective.</summary>
        public const string Objective = "Defeat the monsters";
        /// <summary>A track's name.</summary>
        public const string Track = "Daily";
        /// <summary>Its points' name.</summary>
        public const string TrackPoints = "pts";
        /// <summary>A risk mode.</summary>
        public const string Mode = "Risk mode";
        /// <summary>Its pouch.</summary>
        public const string Pouch = "Pouch";
        /// <summary>A live event.</summary>
        public const string Event = "Live event";
        /// <summary>A map.</summary>
        public const string MapName = "A map";
        /// <summary>A world.</summary>
        public const string World = "World";
        /// <summary>A toast.</summary>
        public const string Toast = "Something good happened.";
        /// <summary>A refusal.</summary>
        public const string Refusal = "You cannot reach that.";
        /// <summary>A boss name of the longest length the content allows (24 characters).</summary>
        public const string LongBoss = "Wwwwwwwwwwww Wwwwwwwwwww";
        /// <summary>Chat lines.</summary>
        public static readonly string[] Chat = { "heal in 3, stay close", "pulling it to the door" };
    }

    // ---- the bag and the storage (T-1046) --------------------------------------------------------------------------------------------------------

    /// <summary>The doll's heading, e.g. <c>WORN · 8 of 10 slots</c>.</summary>
    public static string BagWornHeading(int worn, int slots) => "WORN · " + Grouped(worn) + " of " + Grouped(slots) + " slots";

    /// <summary>A kind tab's word without its count.</summary>
    public static string BagTabWord(Game.Client.Core.Items.BagTab tab) => tab switch
    {
        Game.Client.Core.Items.BagTab.Gear => "Gear",
        Game.Client.Core.Items.BagTab.Supplies => "Supplies",
        Game.Client.Core.Items.BagTab.Materials => "Materials",
        Game.Client.Core.Items.BagTab.Cards => "Cards",
        _ => "All",
    };

    /// <summary>A kind tab with its count, e.g. <c>Gear 5</c>.</summary>
    public static string BagTabName(Game.Client.Core.Items.BagTab tab, int count) => BagTabWord(tab) + " " + Grouped(count);

    /// <summary>The bag's footer count, e.g. <c>Bag 19 / 100</c>; with the word Full when no entry is free.</summary>
    public static string BagCount(int count, int slots, bool full) => Bag + " " + OutOf(count, slots) + (full ? " · Full" : string.Empty);

    /// <summary>The empty bag's title.</summary>
    public const string BagEmptyTitle = "Your bag is empty";

    /// <summary>The empty bag's help sentence.</summary>
    public const string BagEmptyHelp = "What you pick up, buy or take out of storage lands here.";

    /// <summary>A kind tab with nothing under it.</summary>
    public const string BagNothingOfKind = "Nothing of this kind";

    /// <summary>The help under it.</summary>
    public const string BagNothingOfKindHelp = "The All tab shows everything you carry.";

    /// <summary>The weight state in words, as the bag has always said it; empty while the weight limits nothing.</summary>
    public static string LoadWords(string load) => load switch
    {
        WeightStates.Burdened => "Heavy: no regeneration",
        WeightStates.Overweight => "Too heavy to fight",
        _ => string.Empty,
    };

    /// <summary>The footer's weight label.</summary>
    public const string WeightLabel = "Weight";

    /// <summary>The line under an item's name with what one unit weighs, e.g. <c>Weapon · Mace · weight 100</c>; unchanged when the bundle gives no weight.</summary>
    public static string ItemWeight(string kindLine, int weight) => weight > 0 ? kindLine + " · weight " + Grouped(weight) : kindLine;

    /// <summary>The same line for a worn piece, e.g. <c>Weapon · Dagger · worn</c>.</summary>
    public static string ItemWornLine(string kindLine) => kindLine + " · worn";

    /// <summary>The refine line, e.g. <c>Refine +4 of 7</c>; without a highest level, <c>Refine +4</c>.</summary>
    public static string RefineOf(int refine, int max) => "Refine " + RefineMark(refine) + (max > 0 ? " of " + Grouped(max) : string.Empty);

    /// <summary>The card slots' heading, e.g. <c>CARD SLOTS · 1</c>.</summary>
    public static string CardSlotsHeading(int slots) => "CARD SLOTS · " + Grouped(slots);

    /// <summary>An empty card slot and what fits it, e.g. <c>Empty. A card for the Weapon slot goes here.</summary>
    public static string CardSlotEmpty(string? slot) => slot is { Length: > 0 } ? "Empty. A card for the " + SlotName(slot) + " slot goes here." : "Empty.";

    /// <summary>One card slot's line, e.g. <c>1. Slime Card</c>.</summary>
    public static string CardSlotLine(int index, string text) => (index + 1).ToString(CultureInfo.InvariantCulture) + ". " + text;

    /// <summary>The cannot-trade tag.</summary>
    public const string CannotBeTraded = "Cannot be traded";

    /// <summary>The sentence beside it.</summary>
    public const string CannotBeTradedHelp = "Not offered in a trade, a stall or the guild storage.";

    /// <summary>The refine button of the bag.</summary>
    public const string Upgrade = "Upgrade";

    /// <summary>Under the buttons while no refine service is open: where Upgrade works. No place or skill is named: those are content.</summary>
    public const string UpgradeHint = "Upgrade works while a refine service is open: at a refiner's desk, or through a skill that opens one.";

    /// <summary>The heading over the stat lines of a card or of a piece that is not compared.</summary>
    public const string ItemGives = "WHAT IT GIVES";

    /// <summary>The heading over the stat lines of a worn piece.</summary>
    public const string WornNow = "WORN NOW";

    /// <summary>The drop confirmation's sentence, e.g. <c>Drop +4 Rubber Stamp Hammer?</c>, <c>Drop Warm Pandesal x12?</c>.</summary>
    public static string DropAsk(string name, int quantity) => "Drop " + ItemCount(name, quantity) + "?";

    /// <summary>What a drop costs.</summary>
    public const string DropConsequence = "It leaves your bag and lies on the ground.";

    /// <summary>The safe answer.</summary>
    public const string DropKeep = "Keep it";

    /// <summary>The named action.</summary>
    public const string DropConfirm = "Yes, drop it";

    /// <summary>The title bar's switch to the Worn page, e.g. <c>Worn 8/10</c>.</summary>
    public static string BagPageWorn(int worn, int slots) => "Worn " + worn.ToString(CultureInfo.InvariantCulture) + "/" + slots.ToString(CultureInfo.InvariantCulture);

    /// <summary>The title bar's switch back to the Items page.</summary>
    public const string BagPageItems = "Items";

    /// <summary>Under the character on the doll, e.g. <c>Lv 24 · Accounts Payable</c>.</summary>
    public static string DollIdentity(int level, string job) => "Lv " + level.ToString(CultureInfo.InvariantCulture) + (job.Length > 0 ? " · " + job : string.Empty);

    /// <summary>The storage grid's caption: the personal one's sentence, or the guild's, e.g. <c>Storage · shared by your characters 14 / 100</c>.</summary>
    public static string StorageCaption(bool guild, bool brief, int entries, int size) =>
        (brief ? GuildStorage : guild ? "Guild storage · shared by your guild" : "Storage · shared by your characters") + " " + OutOf(entries, size);

    /// <summary>The move sheet's line under the name, e.g. <c>in your bag: 14</c>.</summary>
    public static string StorageWhere(bool inBag, int quantity) => (inBag ? "in your bag: " : "in storage: ") + Grouped(quantity);

    /// <summary>The button that puts in, e.g. <c>Move 14 to storage</c>; unlit it names no number. <paramref name="brief"/>: <c>To storage</c>.</summary>
    public static string StorageMoveIn(int? quantity, bool brief) => brief ? "To storage" : quantity is { } n ? "Move " + Grouped(n) + " to storage" : "Move to storage";

    /// <summary>The button that takes out, e.g. <c>Move 3 to bag</c>.</summary>
    public static string StorageMoveOut(int? quantity, bool brief) => brief ? "To bag" : quantity is { } n ? "Move " + Grouped(n) + " to bag" : "Move to bag";

    /// <summary>The move sheet's hint while nothing is picked.</summary>
    public const string StorageMoveHint = "Tap an item on either side; the arrow that applies lights up.";

    /// <summary>The same with one grid at a time.</summary>
    public const string StorageMoveHintOneSide = "Tap an item, then move it. The switch in the title bar shows the other side.";

    /// <summary>The empty storage's title.</summary>
    public const string StorageEmptyTitle = "Nothing stored yet";

    /// <summary>The empty storage's help.</summary>
    public static string StorageEmptyHelp(bool guild) =>
        "Tap an item in your bag, then Move to storage. " + (guild ? "Every member whose rank allows it shares it." : "Every character on your account shares it.");

    /// <summary>The bag's side with nothing that may go in.</summary>
    public const string StorageBagEmpty = "Nothing in your bag can go in.";

    /// <summary>The coins row, e.g. <c>In storage 1,000,000,000 pesos</c>; brief: <c>1,000,000,000 stored</c>.</summary>
    public static string StorageCoinsStored(long amount, string currencyName, bool brief) => brief ? Grouped(amount) + " stored" : "In storage " + Amount(amount, currencyName);

    /// <summary>The coins row, e.g. <c>In bag 1,240 pesos</c>; brief: <c>1,240 in bag</c>.</summary>
    public static string StorageCoinsCarried(long amount, string currencyName, bool brief) => brief ? Grouped(amount) + " in bag" : "In bag " + Amount(amount, currencyName);

    /// <summary>The coins row's buttons.</summary>
    public static string StoragePutIn(bool brief) => brief ? GuildStoragePut : "Put in";

    /// <summary>The coins row's buttons.</summary>
    public static string StorageTakeOut(bool brief) => brief ? GuildStorageTake : "Take out";

    /// <summary>Why a storage button is off for this guild rank (a "Guild permissions" term).</summary>
    public static string StorageRankNeeded(string permission) => permission switch
    {
        Game.Shared.Vocabulary.GuildPermissions.StorageDeposit => "Your guild rank may not put things in.",
        Game.Shared.Vocabulary.GuildPermissions.StorageItems => "Your guild rank may not take items out.",
        Game.Shared.Vocabulary.GuildPermissions.StorageCurrency => "Your guild rank may not take money out.",
        _ => "Your guild rank may not read the log.",
    };

    /// <summary>The title bar's switch to the other grid, e.g. <c>Bag 19/100</c>, <c>Storage 14/100</c>.</summary>
    public static string StorageSideSwitch(bool toBag, int count, int size) =>
        (toBag ? Bag : GuildStorage) + " " + count.ToString(CultureInfo.InvariantCulture) + "/" + size.ToString(CultureInfo.InvariantCulture);

    /// <summary>The log with no line yet.</summary>
    public const string StorageLogEmpty = "No moves yet.";

    /// <summary>The header button that leaves the log.</summary>
    public const string StorageBackToItems = "Items";
}
