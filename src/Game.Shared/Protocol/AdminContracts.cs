using System.Collections.Generic;

namespace Game.Shared.Protocol
{
    /// <summary>
    /// The admin API's paths (ARCHITECTURE §12, docs/ADMIN_API.md), on the admin listener only, never on the game's. Every answer is JSON in snake_case; a refusal is
    /// <c>{"error":"&lt;Admin errors term&gt;","request_id":"..."}</c>.
    /// </summary>
    public static class AdminPaths
    {
        /// <summary>The prefix of them all.</summary>
        public const string Root = "/admin/v1";

        /// <summary><c>GET</c>: the server's state (<see cref="AdminStatusAnswer"/>).</summary>
        public const string Status = Root + "/status";

        /// <summary><c>GET</c> <c>?name=&amp;id=&amp;after=&amp;limit=</c>: accounts, by username prefix or id, a page at a time. <c>GET</c> <c>/{id}</c>: one account with its characters.</summary>
        public const string Accounts = Root + "/accounts";

        /// <summary><c>GET</c> <c>?name=&amp;id=&amp;account=&amp;after=&amp;limit=</c>: characters, by name prefix, id or account. <c>GET</c> <c>/{id}</c>: one character's saved state.</summary>
        public const string Characters = Root + "/characters";

        /// <summary><c>GET</c> <c>?target=&amp;staff=&amp;action=&amp;from=&amp;to=&amp;before=&amp;limit=</c>: the audit log, newest first.</summary>
        public const string Audit = Root + "/audit";

        /// <summary><c>GET</c>: every command and its lowest role. <c>POST</c> <c>/{action}</c> with the command's body: runs it (<see cref="AdminCommandAnswer"/>).</summary>
        public const string Commands = Root + "/commands";

        /// <summary><c>GET</c> <c>?status=&amp;account=&amp;before=&amp;limit=</c> (T-806): the support queue, newest first.</summary>
        public const string Requests = Root + "/requests";

        /// <summary>After <c>/accounts/{id}</c> (T-806): <c>GET</c> its bans, mutes and support requests.</summary>
        public const string ModerationSuffix = "/moderation";

        /// <summary>
        /// After <c>/accounts/{id}</c> (T-1053): <c>GET</c> <c>?before=&amp;limit=</c> its premium currency (paid, earned, balance) and a page of its premium ledger, newest first. Account-wide:
        /// it needs an every-world scope, as the premium commands do.
        /// </summary>
        public const string PremiumSuffix = "/premium";

        /// <summary>After <c>/characters/{id}</c> (T-806): <c>GET</c> the item, currency and place changes staff made to it (its audit rows).</summary>
        public const string StaffChangesSuffix = "/staff-changes";

        /// <summary><c>GET</c> <c>?status=&amp;account=&amp;before=&amp;limit=</c> (T-901): players' reports of chat lines, newest first, with what was said.</summary>
        public const string ChatReports = Root + "/chat-reports";

        /// <summary><c>GET</c> (T-821): the worlds of the staff member's scope from the shared world list: status term, players and limit (<see cref="AdminWorldsAnswer"/>).</summary>
        public const string Worlds = Root + "/worlds";

        /// <summary>
        /// <c>GET</c> <c>?after=&amp;limit=</c> (T-1050): the vending stalls open in this world now, from memory, by stall number (<see cref="AdminStallPage"/>). <c>GET</c> <c>/{character id}</c>: one
        /// stall with its listings and the proceeds it holds (<see cref="AdminStallDetail"/>).
        /// </summary>
        public const string Stalls = Root + "/stalls";
    }

    /// <summary>The headers of an admin request.</summary>
    public static class AdminHeaders
    {
        /// <summary><c>Authorization: Bearer &lt;service credential&gt;</c>: proves the caller is the panel. Never log it.</summary>
        public const string CredentialScheme = "Bearer ";

        /// <summary>The staff member's stable id (the identity provider's subject): 1 to 128 of <c>A-Z a-z 0-9 . _ - @ : |</c>.</summary>
        public const string StaffId = "X-Staff-Id";

        /// <summary>The staff member's display name, 1 to 64 printable characters (UTF-8, percent-encoded).</summary>
        public const string StaffName = "X-Staff-Name";

        /// <summary>The staff member's role: a "Staff roles" term.</summary>
        public const string StaffRole = "X-Staff-Role";

        /// <summary>
        /// The staff member's world scope (T-821, ADR-004 point 9): <see cref="EveryWorld"/>, or 1 to <see cref="MaxScopeWorlds"/> world ids (<c>WorldIds</c>) separated by <c>,</c>, each once.
        /// Left out, every world (callers from before T-821); malformed, <c>invalid_staff</c>.
        /// </summary>
        public const string StaffWorlds = "X-Staff-Worlds";

        /// <summary>The value of <see cref="StaffWorlds"/> for a role on every world.</summary>
        public const string EveryWorld = "*";

        /// <summary>The most world ids in <see cref="StaffWorlds"/>.</summary>
        public const int MaxScopeWorlds = 32;

        /// <summary>The request's id, 1 to 64 of <c>A-Z a-z 0-9 . _ -</c>; the server makes one when it is missing, and every answer carries it back.</summary>
        public const string RequestId = "X-Request-Id";
    }

    /// <summary>The body every command has: why (required, 1 to <see cref="MaxReasonLength"/> characters). Each command adds its own fields.</summary>
    public static class AdminCommandFields
    {
        /// <summary>The longest reason.</summary>
        public const int MaxReasonLength = 500;

        /// <summary>The field.</summary>
        public const string Reason = "reason";

        /// <summary>The account a command is for (a GUID).</summary>
        public const string AccountId = "account_id";

        /// <summary>The character a command is for (a GUID; T-806).</summary>
        public const string CharacterId = "character_id";

        /// <summary>An item id (<c>item.*</c>; T-806).</summary>
        public const string ItemId = "item_id";

        /// <summary>How many units (1 or more; T-806).</summary>
        public const string Quantity = "quantity";

        /// <summary>An inventory entry's permanent instance id (T-806).</summary>
        public const string EntryId = "entry_id";

        /// <summary>A currency amount: more than 0 adds, less than 0 takes (T-806).</summary>
        public const string Amount = "amount";

        /// <summary>How long a ban or mute lasts, in minutes (1 to <see cref="MaxMinutes"/>); a ban without it never ends (T-806).</summary>
        public const string Minutes = "minutes";

        /// <summary>The longest timed ban or mute: ten years.</summary>
        public const int MaxMinutes = 10 * 366 * 24 * 60;

        /// <summary>An announcement's text (1 to <see cref="AnnouncementKinds.MaxTextLength"/> characters; T-806).</summary>
        public const string Text = "text";

        /// <summary>How many seconds those playing have before maintenance ends their games (0 to <see cref="MaxMaintenanceWarningSeconds"/>; T-806).</summary>
        public const string WarningSeconds = "warning_seconds";

        /// <summary>The longest maintenance warning: an hour.</summary>
        public const int MaxMaintenanceWarningSeconds = 3_600;

        /// <summary>A support request's kind (a "Support request kinds" term; T-806).</summary>
        public const string Kind = "kind";

        /// <summary>A support request's number (T-806).</summary>
        public const string RequestId = "request_id";

        /// <summary>A chat report's number (T-901).</summary>
        public const string ReportId = "report_id";

        /// <summary>A player limit: 0 to <see cref="MaxPlayerLimit"/> (T-821; 0 closes the world to new logins, the list shows it full).</summary>
        public const string Limit = "limit";

        /// <summary>The largest player limit staff may set.</summary>
        public const int MaxPlayerLimit = 100_000;

        /// <summary>A channel's number, from 1 (T-1050, <c>move_character_channel</c>).</summary>
        public const string Channel = "channel";

        /// <summary>The largest channel number a command may name (the server refuses one that is not open anyway).</summary>
        public const int MaxChannel = 1_000;
    }

    /// <summary>The body of <c>POST /admin/v1/commands/kick</c>.</summary>
    /// <param name="AccountId">Whose game ends.</param>
    /// <param name="Reason">Why (kept in the audit log; no personal data in it).</param>
    public sealed record KickRequest(string AccountId, string Reason);

    /// <summary>What came of a command: an "Admin outcomes" term, the audit row it wrote (none when refused), an "Admin errors" term when refused, and the command's own result.</summary>
    /// <param name="Outcome">The outcome.</param>
    /// <param name="RequestId">The request's id.</param>
    /// <param name="AuditId">The audit row, or null.</param>
    /// <param name="Error">Why it was refused, or null.</param>
    /// <param name="Result">The command's result fields, or null.</param>
    public sealed record AdminCommandAnswer(string Outcome, string RequestId, long? AuditId, string? Error, IReadOnlyDictionary<string, object?>? Result);

    /// <summary>The server's state.</summary>
    /// <param name="ContentHash">The loaded content's display-bundle hash (<c>ClientBundleExporter.Hash</c>).</param>
    /// <param name="StartedAt">When this server run started (UTC, ISO 8601).</param>
    /// <param name="PlayersOnline">Characters in the world (played, or in their grace period).</param>
    /// <param name="Sessions">Connections open.</param>
    /// <param name="Instances">Every map instance.</param>
    /// <param name="Saves">The saving figures, or null without a database.</param>
    /// <param name="Errors">Error and warning counts.</param>
    /// <param name="Maintenance">Maintenance mode on this server (T-806).</param>
    /// <param name="World">The world this server is and its live settings (T-821).</param>
    /// <param name="Channels">Every open channel of every channeled map (T-1050), by map and number.</param>
    public sealed record AdminStatusAnswer(string ContentHash, string StartedAt, int PlayersOnline, int Sessions, IReadOnlyList<AdminInstanceStatus> Instances,
        AdminSaveStatus? Saves, AdminErrorCounts Errors, AdminMaintenanceStatus? Maintenance = null, AdminWorldStatus? World = null, IReadOnlyList<AdminChannelStatus>? Channels = null);

    /// <summary>One open channel of a channeled map (T-1050): its load against the map's limit, and its tick times in microseconds.</summary>
    /// <param name="MapId">The map.</param>
    /// <param name="Channel">The channel's number, from 1.</param>
    /// <param name="Players">Characters inside or on their way in (a stall whose owner is away counts).</param>
    /// <param name="Limit">Characters a channel holds before arrivals go to another (<c>MapDef.channels.players</c>).</param>
    /// <param name="MaxChannels">The most channels of the map open at once.</param>
    /// <param name="TickP50Micros">The median tick time.</param>
    /// <param name="TickP99Micros">The 99th percentile tick time.</param>
    public sealed record AdminChannelStatus(string MapId, int Channel, int Players, int Limit, int MaxChannels, long TickP50Micros, long TickP99Micros);

    /// <summary>One open vending stall (T-1050), as the world holds it now. The sign is a "Stall signs" term: there is no player-written text.</summary>
    /// <param name="CharacterId">The owner's permanent id.</param>
    /// <param name="Name">The owner's character name.</param>
    /// <param name="MapId">The map it stands on.</param>
    /// <param name="Channel">The channel it stands on, or 0 on a map without channels.</param>
    /// <param name="Stall">The stall's number: new each time a stall opens, on this server run.</param>
    /// <param name="Sign">Its "Stall signs" term.</param>
    /// <param name="Items">How many listings it has.</param>
    /// <param name="OwnerOnline">False while it stands with nobody playing its owner.</param>
    public sealed record AdminStallRow(System.Guid CharacterId, string? Name, string MapId, int Channel, long Stall, string Sign, int Items, bool OwnerOnline);

    /// <summary>A page of <see cref="AdminPaths.Stalls"/>: pass <see cref="Next"/> as <c>after</c>.</summary>
    public sealed record AdminStallPage(IReadOnlyList<AdminStallRow> Items, string? Next);

    /// <summary>One listing of a stall (T-1050): the owner's inventory entry, the units for sale and the price of one.</summary>
    public sealed record AdminStallItem(long EntryId, string ItemId, int Quantity, long Price, int Refine, IReadOnlyList<string> Cards);

    /// <summary>One open stall with its listings and the currency it holds for its owner (T-1050), read on its tick.</summary>
    public sealed record AdminStallDetail(AdminStallRow Stall, IReadOnlyList<AdminStallItem> Listings, long Proceeds);

    /// <summary>Where a character playing in this world is now (T-1050), from memory: its map, its channel (0 on a map without channels), and its stall.</summary>
    /// <param name="MapId">The map.</param>
    /// <param name="Channel">The channel, or 0.</param>
    /// <param name="StallOpen">Its vending stall is open.</param>
    /// <param name="Away">It stands as its stall with nobody playing it.</param>
    public sealed record AdminCharacterPlace(string MapId, int Channel, bool StallOpen, bool Away);

    /// <summary>The world a server is and its live settings (T-821).</summary>
    /// <param name="Id">The world id.</param>
    /// <param name="Name">The name players see.</param>
    /// <param name="Players">Players as the player limit counts them (characters held, in a grace period too, and logins joining).</param>
    /// <param name="PlayerLimit">The player limit in effect.</param>
    /// <param name="OpenForLogins">False while new logins are refused (staff closed it, maintenance, or a lost row).</param>
    /// <param name="LoginsClosed">True while staff have closed it to logins (<c>close_logins</c>), maintenance apart.</param>
    /// <param name="OpenForCharacters">False while it takes no new characters.</param>
    /// <param name="RowLost">True once another process took this world's row (T-824): this one takes no new login until it is stopped.</param>
    public sealed record AdminWorldStatus(string Id, string Name, int Players, int PlayerLimit, bool OpenForLogins, bool LoginsClosed, bool OpenForCharacters, bool RowLost = false);

    /// <summary>The answer of <c>GET /admin/v1/worlds</c> (T-821): the world answering, and the worlds of the scope from the shared list, by id.</summary>
    public sealed record AdminWorldsAnswer(string Current, IReadOnlyList<AdminWorldRow> Worlds);

    /// <summary>One world's row as the list has it (written by that world every heartbeat).</summary>
    /// <param name="Id">The world id.</param>
    /// <param name="Name">The name players see.</param>
    /// <param name="Status">A "World statuses" term.</param>
    /// <param name="Players">Players at its last heartbeat.</param>
    /// <param name="PlayerLimit">Its player limit at its last heartbeat.</param>
    /// <param name="OpenForLogins">Open for new logins at its last heartbeat.</param>
    /// <param name="OpenForCharacters">Open for new characters at its last heartbeat.</param>
    public sealed record AdminWorldRow(string Id, string Name, string Status, int Players, int PlayerLimit, bool OpenForLogins, bool OpenForCharacters);

    /// <summary>Maintenance mode (T-806): on or not, since when, and when the games of those playing end (null once they have, or with no warning left).</summary>
    public sealed record AdminMaintenanceStatus(bool On, string? Since, string? GamesEndAt);

    /// <summary>One map instance's figures; times in microseconds.</summary>
    /// <remarks><c>Channel</c> (T-1050): the channel's number for an instance of a channeled map, else null.</remarks>
    public sealed record AdminInstanceStatus(string MapId, long Tick, long TickP50Micros, long TickP99Micros, long TickMaxMicros, long TickLifetimeMaxMicros,
        long SystemErrors, long HandlerErrors, long IntentsDropped, int? Channel = null);

    /// <summary>Saving since the start.</summary>
    public sealed record AdminSaveStatus(long Saves, long Transactions, long Failures, long Lost, int Held, int Waiting, int AtRisk);

    /// <summary>Errors and warnings logged since the start, and the gateway's <c>server_error</c> byes.</summary>
    public sealed record AdminErrorCounts(long LoggedErrors, long LoggedWarnings, long ServerErrorByes);
}
