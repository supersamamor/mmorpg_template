namespace Game.Server.Persistence;

/// <summary>Table <c>accounts</c>: who may sign in. No personal data beyond the username (docs/STORE_COMPLIANCE.md lists everything that is stored).</summary>
public sealed class AccountRow
{
    /// <summary>Permanent id.</summary>
    public Guid Id { get; set; }

    /// <summary>The username in its normalised form (<c>AccountRules.NormalizeUsername</c>): the only form stored. Unique.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>Argon2id hash with its parameters and salt, in PHC string format.</summary>
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>When it was created (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When its password was last set by its owner (UTC); a rehash does not count.</summary>
    public DateTime PasswordChangedAt { get; set; }

    /// <summary>From when it may be erased (UTC; T-703), or null. While it is set nobody can sign in to the account; its owner can still take the request back.</summary>
    public DateTime? EraseAfter { get; set; }
}

/// <summary>
/// Table <c>account_deletions</c> (T-703): that an account was asked to be deleted, and when it was erased. It holds no personal data: the id of an account that is gone leads nowhere. It
/// refers to no table, because it outlives what it is about; a copy of it says which accounts to erase again after a backup was restored (docs/STORE_COMPLIANCE.md §6). A request that is taken back leaves no row.
/// </summary>
public sealed class AccountDeletionRow
{
    /// <summary>The account's id.</summary>
    public Guid AccountId { get; set; }

    /// <summary>When its owner asked (UTC).</summary>
    public DateTime RequestedAt { get; set; }

    /// <summary>When its data was erased (UTC), or null while it waits.</summary>
    public DateTime? ErasedAt { get; set; }
}

/// <summary>Table <c>account_sessions</c>: one live sign-in. Logout and a password change delete the row; an expired one goes at the account's next sign-in.</summary>
public sealed class SessionRow
{
    /// <summary>SHA-256 of the session token (32 bytes). The token itself is never stored.</summary>
    public byte[] TokenHash { get; set; } = [];

    /// <summary>The account signed in.</summary>
    public Guid AccountId { get; set; }

    /// <summary>When it signed in (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When the session stops working (UTC).</summary>
    public DateTime ExpiresAt { get; set; }
}

/// <summary>
/// Table <c>characters</c>: who exists. What a character owns or has done is in <see cref="CharacterStateRow"/> and <see cref="ItemRow"/>, its looks (T-705) are on this row: all hang off <see cref="Id"/>.
/// </summary>
public sealed class CharacterRow
{
    /// <summary>Permanent id, separate from the runtime <c>EntityId</c> it gets each time it enters the world.</summary>
    public Guid Id { get; set; }

    /// <summary>The account it belongs to.</summary>
    public Guid AccountId { get; set; }

    /// <summary>The world it belongs to (ADR-004, T-819), set at creation and never changed; every character from before T-819 is in <c>main</c>.</summary>
    public string WorldId { get; set; } = Game.Shared.Vocabulary.WorldIds.Main;

    /// <summary>Its slot, from 0. Unique per account and world among characters that are not deleted.</summary>
    public int Slot { get; set; }

    /// <summary>Its name, as typed and normalised (<c>CharacterNameRules.Normalize</c>).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>What names are compared by (<c>CharacterNameRules.Key</c>). Unique per world over every row, deleted ones included: a deleted character keeps its name.</summary>
    public string NameKey { get; set; } = string.Empty;

    /// <summary>Its job id, for the character list: what it was at its last save.</summary>
    public string JobId { get; set; } = string.Empty;

    /// <summary>
    /// Its looks (T-705, ARCHITECTURE §7.5.1): ids from <c>appearance.yaml</c>, chosen at creation and never changed. Each is null for a character that existed before T-705 (and for
    /// one created without): content's defaults apply at load, and nothing is written back. An id the content has lost stays here; it is replaced only when shown.
    /// </summary>
    public string? Gender { get; set; }

    /// <summary>Skin tone id, or null (see <see cref="Gender"/>).</summary>
    public string? SkinToneId { get; set; }

    /// <summary>Face id, or null.</summary>
    public string? FaceId { get; set; }

    /// <summary>Hairstyle id, or null.</summary>
    public string? HairstyleId { get; set; }

    /// <summary>Hair colour id, or null.</summary>
    public string? HairColorId { get; set; }

    /// <summary>When it was created (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When it was deleted (UTC), or null. Deletion is soft: support can undo it.</summary>
    public DateTime? DeletedAt { get; set; }
}

/// <summary>Table <c>server_runs</c> (T-702): one row per server start. Its id is the high part of every item id the run hands out, so none is ever used twice.</summary>
public sealed class ServerRunRow
{
    /// <summary>From the table's identity sequence, which never gives a number twice (not even after a rollback).</summary>
    public long Id { get; set; }

    /// <summary>When it started (the database's clock, as every time here).</summary>
    public DateTime StartedAt { get; set; }

    /// <summary>When it last said it was alive: a run silent for longer than the lease, or ended, holds nothing.</summary>
    public DateTime SeenAt { get; set; }

    /// <summary>When it stopped cleanly, or null.</summary>
    public DateTime? EndedAt { get; set; }
}

/// <summary>
/// Table <c>worlds</c> (ADR-004, T-819): one row per world, written by its own gateway at start, every <c>--world-heartbeat-ms</c> and at a clean stop. What the server select lists. The times
/// are the database's clock, so every world compares them the same way.
/// </summary>
public sealed class WorldRow
{
    /// <summary>The world id (<c>--world-id</c>): a slug.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>The name players see.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The address players connect to (<c>--public-address</c>), or null: the address they signed in on.</summary>
    public string? PublicAddress { get; set; }

    /// <summary>Players, as the player limit counts them: characters held (played or in their grace period) and logins joining.</summary>
    public int Players { get; set; }

    /// <summary>The player limit in effect.</summary>
    public int PlayerLimit { get; set; }

    /// <summary>False while the world is in maintenance: no new logins.</summary>
    public bool OpenForLogins { get; set; }

    /// <summary>False while the world takes no new characters.</summary>
    public bool OpenForCharacters { get; set; }

    /// <summary>The process that writes the row now: a random id it picked at start, so a process that lost its row never writes over its successor's.</summary>
    public Guid Instance { get; set; }

    /// <summary>When that process started.</summary>
    public DateTime StartedAt { get; set; }

    /// <summary>When the row was last written.</summary>
    public DateTime SeenAt { get; set; }

    /// <summary>When the process stopped cleanly, or null while it runs (or after a crash).</summary>
    public DateTime? StoppedAt { get; set; }
}

/// <summary>
/// Table <c>account_presence</c> (T-819): the world the account last began a game on. A login writes it before its character enters; every other world, at its heartbeat, ends the games of
/// accounts whose row names another world, so an account plays one character at a time across worlds (ADR-004 point 5).
/// </summary>
public sealed class AccountPresenceRow
{
    /// <summary>The account.</summary>
    public Guid AccountId { get; set; }

    /// <summary>The world its newest game is on.</summary>
    public string WorldId { get; set; } = string.Empty;

    /// <summary>When that game began (the database's clock).</summary>
    public DateTime Since { get; set; }
}

/// <summary>
/// Table <c>character_states</c> (T-702): everything saved about one character but its items. <see cref="Version"/> 0: never saved, the rest means nothing. Content is never here: ids
/// and numbers only.
/// </summary>
public sealed class CharacterStateRow
{
    /// <summary>The character.</summary>
    public Guid CharacterId { get; set; }

    /// <summary>Counts who took the character; only the newest may save it.</summary>
    public long Claim { get; set; }

    /// <summary>The run that holds it, or null.</summary>
    public long? HeldBy { get; set; }

    /// <summary>The number of the last save: a save with a lower one changes nothing.</summary>
    public long Version { get; set; }

    /// <summary>When the last save's copy was made (UTC).</summary>
    public DateTime? SavedAt { get; set; }

    /// <summary>Map id.</summary>
    public string MapId { get; set; } = string.Empty;

    /// <summary>Cell.</summary>
    public int CellX { get; set; }

    /// <summary>Cell.</summary>
    public int CellY { get; set; }

    /// <summary>Facing.</summary>
    public string Facing { get; set; } = string.Empty;

    /// <summary>HP; 0 is dead.</summary>
    public int Hp { get; set; }

    /// <summary>SP.</summary>
    public int Sp { get; set; }

    /// <summary>Save point, or null.</summary>
    public string? SaveMapId { get; set; }

    /// <summary>Save point.</summary>
    public int? SaveCellX { get; set; }

    /// <summary>Save point.</summary>
    public int? SaveCellY { get; set; }

    /// <summary>Base level.</summary>
    public int BaseLevel { get; set; }

    /// <summary>Base EXP.</summary>
    public long BaseExp { get; set; }

    /// <summary>Job id.</summary>
    public string JobId { get; set; } = string.Empty;

    /// <summary>Job level.</summary>
    public int JobLevel { get; set; }

    /// <summary>Job EXP.</summary>
    public long JobExp { get; set; }

    /// <summary>Unspent stat points.</summary>
    public int StatPoints { get; set; }

    /// <summary>Unspent skill points.</summary>
    public int SkillPoints { get; set; }

    /// <summary>Currency.</summary>
    public long Currency { get; set; }

    /// <summary>The last quest turn-in number given out.</summary>
    public long TurnInSequence { get; set; }

    /// <summary>Autopilot time used.</summary>
    public long AutopilotUsedMs { get; set; }

    /// <summary>When the autopilot's day began, or null.</summary>
    public DateTime? AutopilotDayStartedAt { get; set; }

    /// <summary>jsonb: stat → value.</summary>
    public string Stats { get; set; } = "{}";

    /// <summary>jsonb: skill → level.</summary>
    public string Skills { get; set; } = "{}";

    /// <summary>jsonb: active and completed quests, unlocked jobs, paid turn-ins, owed rewards.</summary>
    public string Quests { get; set; } = "{}";

    /// <summary>jsonb: skill and item cooldowns, milliseconds left at <see cref="SavedAt"/>.</summary>
    public string Cooldowns { get; set; } = "{}";

    /// <summary>jsonb: outfit slot → the outfit chosen for it (T-708). Which outfits it owns is in <see cref="OutfitRow"/>.</summary>
    public string OutfitSlots { get; set; } = "{}";

    /// <summary>Every outfit is hidden (T-708).</summary>
    public bool OutfitsHidden { get; set; }

    /// <summary>jsonb: what the content had no place for, items excepted (<see cref="ItemRow.Aside"/>).</summary>
    public string SetAside { get; set; } = "[]";
}

/// <summary>Table <c>character_outfits</c> (T-708): one outfit a character owns. The primary key is what keeps it from owning one twice. The id is kept whatever the content says.</summary>
public sealed class OutfitRow
{
    /// <summary>Whose it is.</summary>
    public Guid CharacterId { get; set; }

    /// <summary>The outfit.</summary>
    public string OutfitId { get; set; } = string.Empty;
}

/// <summary>Table <c>character_items</c> (T-702): one inventory entry. The primary key is what keeps one item from being two characters'.</summary>
public sealed class ItemRow
{
    /// <summary>The permanent id: the run that made it and a counter (<c>CharacterSaves.NextItemId</c>).</summary>
    public long Id { get; set; }

    /// <summary>Whose it is.</summary>
    public Guid CharacterId { get; set; }

    /// <summary>The item.</summary>
    public string ItemId { get; set; } = string.Empty;

    /// <summary>How many.</summary>
    public int Quantity { get; set; }

    /// <summary>The slot it is worn in, or null.</summary>
    public string? Slot { get; set; }

    /// <summary>Socketed cards, in socket order.</summary>
    public string[] Cards { get; set; } = [];

    /// <summary>Refine level.</summary>
    public int Refine { get; set; }

    /// <summary>The crafter's stamp (T-1022): the character whose skill-opened refine last succeeded on it, or null. No foreign key: an id whose character is gone names nobody.</summary>
    public Guid? Crafter { get; set; }

    /// <summary>Why it is kept out of the bag (the content does not have it), or null.</summary>
    public string? Aside { get; set; }
}

/// <summary>
/// Table <c>admin_staff</c> (T-804): the staff members the audit log names, as the panel last said (ARCHITECTURE §12.2). Staff, not players: no row here is about a player. Updated
/// at each of their writes; never deleted while an audit row names it.
/// </summary>
public sealed class AdminStaffRow
{
    /// <summary>The identity provider's subject.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>The display name the panel last sent.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>The role the panel last sent (each audit row keeps the role of its moment).</summary>
    public string Role { get; set; } = string.Empty;

    /// <summary>Their first write (UTC).</summary>
    public DateTime FirstSeenAt { get; set; }

    /// <summary>Their latest write (UTC).</summary>
    public DateTime LastSeenAt { get; set; }
}

/// <summary>
/// Table <c>admin_audit</c> (T-804, ARCHITECTURE §12.3): one row per admin change, append-only. Triggers refuse every <c>UPDATE</c>, <c>DELETE</c> and <c>TRUNCATE</c>, whoever asks.
/// It refers to no player table: a target is an id that may outlive what it names (an erased account's id leads nowhere). Before and after hold ids and numbers only.
/// </summary>
public sealed class AdminAuditRow
{
    /// <summary>From an identity sequence: the order rows were written in.</summary>
    public long Id { get; set; }

    /// <summary>The world whose admin API ran the command (T-821); rows from before it are <c>main</c>.</summary>
    public string WorldId { get; set; } = Game.Shared.Vocabulary.WorldIds.Main;

    /// <summary>When (UTC).</summary>
    public DateTime At { get; set; }

    /// <summary>The request that made it.</summary>
    public string RequestId { get; set; } = string.Empty;

    /// <summary>Who (<see cref="AdminStaffRow"/>).</summary>
    public string StaffId { get; set; } = string.Empty;

    /// <summary>The role they had then.</summary>
    public string StaffRole { get; set; } = string.Empty;

    /// <summary>An "Admin actions" term.</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>An "Admin target kinds" term.</summary>
    public string TargetKind { get; set; } = string.Empty;

    /// <summary>The target's id.</summary>
    public string TargetId { get; set; } = string.Empty;

    /// <summary>What it was (a JSON object).</summary>
    public string Before { get; set; } = "{}";

    /// <summary>What it became (a JSON object).</summary>
    public string After { get; set; } = "{}";

    /// <summary>Why, in the staff member's words.</summary>
    public string Reason { get; set; } = string.Empty;
}

/// <summary>
/// Table <c>account_sanctions</c> (T-806): one ban or mute of an account (<c>kind</c>, a "Sanction kinds" term). It is in force from <see cref="CreatedAt"/> until <see cref="Until"/> (never ends when
/// null; a mute always ends) unless it was lifted. Why is in the audit rows it names, not here: this row holds ids and times only. Erased with the account (docs/STORE_COMPLIANCE.md).
/// </summary>
public sealed class AccountSanctionRow
{
    /// <summary>From an identity sequence.</summary>
    public long Id { get; set; }

    /// <summary>Whose.</summary>
    public Guid AccountId { get; set; }

    /// <summary><c>ban</c> or <c>mute</c>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>When it began (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When it ends (UTC), or null for a ban that never does.</summary>
    public DateTime? Until { get; set; }

    /// <summary>The audit row that made it.</summary>
    public long AuditId { get; set; }

    /// <summary>When staff lifted it (UTC), or null.</summary>
    public DateTime? LiftedAt { get; set; }

    /// <summary>The audit row that lifted it, or null.</summary>
    public long? LiftedAuditId { get; set; }
}

/// <summary>
/// Table <c>support_requests</c> (T-806, ARCHITECTURE §12.4 "Store compliance"): a deletion or data-export request that came in through support, and where it stands. Ids, terms and times only;
/// what the player wrote stays in the support tool, the staff member's reason in the audit rows. Erased with the account.
/// </summary>
public sealed class SupportRequestRow
{
    /// <summary>From an identity sequence: the request's number.</summary>
    public long Id { get; set; }

    /// <summary>Whose.</summary>
    public Guid AccountId { get; set; }

    /// <summary>A "Support request kinds" term.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>A "Support request statuses" term.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>When it was put in the queue (UTC).</summary>
    public DateTime OpenedAt { get; set; }

    /// <summary>The audit row that put it there.</summary>
    public long OpenedAuditId { get; set; }

    /// <summary>When it was completed or cancelled (UTC), or null.</summary>
    public DateTime? ClosedAt { get; set; }

    /// <summary>The audit row that closed it, or null.</summary>
    public long? ClosedAuditId { get; set; }
}

/// <summary>
/// Table <c>admin_items</c> (T-806, ARCHITECTURE §12.3): where <c>source = admin</c> lives. An inventory entry whose permanent id is here was made by staff (<c>give_item</c>), so a dupe audit can
/// tell it from one the game made. It names no character (the item may change hands; the audit row says who got it): the item id, how many were made, and the audit row. Rows go when the item is
/// erased with its owner's account.
/// </summary>
public sealed class AdminItemRow
{
    /// <summary>The entry's permanent id (<c>character_items.id</c>).</summary>
    public long ItemInstanceId { get; set; }

    /// <summary>The item.</summary>
    public string ItemId { get; set; } = string.Empty;

    /// <summary>How many units staff put in this entry.</summary>
    public int Quantity { get; set; }

    /// <summary>When (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>The audit row of the <c>give_item</c> that made it.</summary>
    public long AuditId { get; set; }
}

/// <summary>
/// Table <c>chat_blocks</c> (T-901): an account blocks a character; that character's chat lines no longer reach the account, and its whispers to it are refused as "not online". Per account (the
/// person, whichever character it plays) and per character (whom it saw). Ids and a time only. Erased with either account (docs/STORE_COMPLIANCE.md).
/// </summary>
public sealed class ChatBlockRow
{
    /// <summary>Who blocks.</summary>
    public Guid AccountId { get; set; }

    /// <summary>Whom (a permanent character id).</summary>
    public Guid BlockedCharacterId { get; set; }

    /// <summary>When (UTC).</summary>
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Table <c>chat_reports</c> (T-901): a player reported a chat line it received. What was said is the server's copy (the client never sends it), with who said it and who reported it (account
/// and character ids), when each happened, and whether staff closed it (and with which audit row). The only place a line a player wrote is kept. Erased with either account, and a closed report
/// <c>--chat-closed-report-days</c> after it was closed (docs/STORE_COMPLIANCE.md).
/// </summary>
public sealed class ChatReportRow
{
    /// <summary>From an identity sequence.</summary>
    public long Id { get; set; }

    /// <summary>When it was reported (UTC).</summary>
    public DateTime ReportedAt { get; set; }

    /// <summary>The reporter's account.</summary>
    public Guid ReporterAccountId { get; set; }

    /// <summary>The character it played.</summary>
    public Guid ReporterCharacterId { get; set; }

    /// <summary>Who said it: the account.</summary>
    public Guid SenderAccountId { get; set; }

    /// <summary>Who said it: the character.</summary>
    public Guid SenderCharacterId { get; set; }

    /// <summary>The line's channel (a "Chat channels" term).</summary>
    public string Channel { get; set; } = string.Empty;

    /// <summary>What was said, as the server sent it.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>When it was said (UTC).</summary>
    public DateTime SaidAt { get; set; }

    /// <summary><c>open</c> or <c>closed</c> (a "Chat report statuses" term).</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>When staff closed it (UTC), or null.</summary>
    public DateTime? ClosedAt { get; set; }

    /// <summary>The audit row that closed it, or null.</summary>
    public long? ClosedAuditId { get; set; }
}

/// <summary>
/// Table <c>guilds</c> (T-904): a guild's name (unique by its key, letter case not counting), emblem (an asset key), notice and a version that every change raises, so other server processes
/// see a change at their next look. <see cref="FoundedAt"/> is null while the founding is under way: the name is held, nobody can join, and only the founder's next save (with the cost
/// taken) founds it. Deleted when its last member goes (docs/STORE_COMPLIANCE.md).
/// </summary>
public sealed class GuildRow
{
    /// <summary>The guild's number.</summary>
    public long Id { get; set; }

    /// <summary>Its founder's world (ADR-004, T-819); every guild from before T-819 is in <c>main</c>.</summary>
    public string WorldId { get; set; } = Game.Shared.Vocabulary.WorldIds.Main;

    /// <summary>Its name, as the founder wrote it (normalised).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The name's key (lower case): unique per world.</summary>
    public string NameKey { get; set; } = string.Empty;

    /// <summary>The emblem's asset key (<c>guild.emblems</c>).</summary>
    public string Emblem { get; set; } = string.Empty;

    /// <summary>The notice (empty when none), cleaned like a chat line.</summary>
    public string Notice { get; set; } = string.Empty;

    /// <summary>Raised by every change of the guild, its ranks or its members.</summary>
    public long Version { get; set; }

    /// <summary>When the founding was asked for (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When the founding landed with the cost (UTC); null while under way.</summary>
    public DateTime? FoundedAt { get; set; }

    /// <summary>The currency in the guild's storage (T-905); withdrawals under way are out of it already.</summary>
    public long StorageCurrency { get; set; }
}

/// <summary>Table <c>guild_ranks</c> (T-904): one rank of a guild by place (0 the leader's), its name and its "Guild permissions" terms.</summary>
public sealed class GuildRankRow
{
    /// <summary>The guild.</summary>
    public long GuildId { get; set; }

    /// <summary>The place: 0 the leader, 1 the highest below it.</summary>
    public int Position { get; set; }

    /// <summary>The rank's name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Its permissions.</summary>
    public string[] Permissions { get; set; } = [];
}

/// <summary>
/// Table <c>guild_members</c> (T-904): a character in a guild (one guild per character: its id is unique), at a rank place, since a time. <see cref="Id"/> is the member's number in the
/// protocol (players never see character ids) and orders members by when they joined. Goes when the character leaves, is kicked, deleted or erased.
/// </summary>
public sealed class GuildMemberRow
{
    /// <summary>The member's number.</summary>
    public long Id { get; set; }

    /// <summary>The character (permanent id): unique.</summary>
    public Guid CharacterId { get; set; }

    /// <summary>The guild.</summary>
    public long GuildId { get; set; }

    /// <summary>The rank place.</summary>
    public int Rank { get; set; }

    /// <summary>When it joined (UTC).</summary>
    public DateTime JoinedAt { get; set; }
}

/// <summary>
/// Table <c>guild_storage_items</c> (T-905): one entry in a guild's storage, under its permanent item id (the id it had in a bag, or a new one for part of a stack), with its cards and
/// refine level. An entry being withdrawn is not here but in <c>guild_storage_holds</c> until the withdrawer's save lands (or never does, and it comes back).
/// </summary>
public sealed class GuildStorageItemRow
{
    /// <summary>The permanent item id.</summary>
    public long Id { get; set; }

    /// <summary>The guild.</summary>
    public long GuildId { get; set; }

    /// <summary>The item (content id).</summary>
    public string ItemId { get; set; } = string.Empty;

    /// <summary>Units; at least 1.</summary>
    public int Quantity { get; set; }

    /// <summary>Card items in its sockets.</summary>
    public string[] Cards { get; set; } = [];

    /// <summary>Refine level.</summary>
    public int Refine { get; set; }

    /// <summary>The crafter's stamp (T-1022): the character whose skill-opened refine last succeeded on it, or null. No foreign key: an id whose character is gone names nobody.</summary>
    public Guid? Crafter { get; set; }
}

/// <summary>
/// Table <c>guild_storage_holds</c> (T-905): a move under way between a character and its guild's storage, made (permission and room checked) before the tick moves the bag's side, and
/// settled in the transaction of the character's save that has that side (<see cref="PostgresGuildStorageStore.LandAsync"/>). A deposit's hold keeps a place (and its currency under
/// <c>max_currency</c>); a withdrawal's hold holds the entry (or currency) taken out. A hold whose save never lands is undone: by the server when it knows, else when the character is next
/// claimed (no older stay of it can save then).
/// </summary>
public sealed class GuildStorageHoldRow
{
    /// <summary>The hold's token.</summary>
    public Guid Id { get; set; }

    /// <summary>The guild.</summary>
    public long GuildId { get; set; }

    /// <summary>The character moving.</summary>
    public Guid CharacterId { get; set; }

    /// <summary>A "Guild storage moves" term.</summary>
    public string Move { get; set; } = string.Empty;

    /// <summary>The entry: for a withdrawal, the one taken out; for a deposit of an item, null (the hold keeps a place when <see cref="ItemId"/> is set).</summary>
    public long? EntryId { get; set; }

    /// <summary>The item; for a deposit of an item an empty string (a place kept); null when only currency moves.</summary>
    public string? ItemId { get; set; }

    /// <summary>Units of the entry.</summary>
    public int Quantity { get; set; }

    /// <summary>Cards of the entry.</summary>
    public string[] Cards { get; set; } = [];

    /// <summary>Refine level of the entry.</summary>
    public int Refine { get; set; }

    /// <summary>The crafter's stamp (T-1022): the character whose skill-opened refine last succeeded on the entry, or null. No foreign key: an id whose character is gone names nobody.</summary>
    public Guid? Crafter { get; set; }

    /// <summary>Currency moving.</summary>
    public long Currency { get; set; }

    /// <summary>When it was made (UTC).</summary>
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Table <c>guild_storage_log</c> (T-905): one move that landed: who (character id; null once that account is erased), which move, the item, entry id and units, or currency, and when.
/// Nothing else about the person. Kept <c>guild.storage.log_days</c>; goes with its guild.
/// </summary>
public sealed class GuildStorageLogRow
{
    /// <summary>The line's number.</summary>
    public long Id { get; set; }

    /// <summary>The guild.</summary>
    public long GuildId { get; set; }

    /// <summary>The character that moved; null after its account was erased.</summary>
    public Guid? CharacterId { get; set; }

    /// <summary>A "Guild storage moves" term.</summary>
    public string Move { get; set; } = string.Empty;

    /// <summary>The item, or null for currency.</summary>
    public string? ItemId { get; set; }

    /// <summary>The entry's permanent id (in the storage for a deposit, in the bag for a withdrawal), or null.</summary>
    public long? EntryId { get; set; }

    /// <summary>Units.</summary>
    public int Quantity { get; set; }

    /// <summary>Currency.</summary>
    public long Currency { get; set; }

    /// <summary>When it landed (UTC).</summary>
    public DateTime At { get; set; }
}

/// <summary>
/// Table <c>account_storage</c> (T-818): an account's personal storage, every row of it in this one table. A row is one of:
/// <list type="bullet">
/// <item><b>the head</b> (<see cref="ItemId"/> and <see cref="HoldId"/> null, one per account, made at the first hold): the storage's currency, and the row every hold locks first;</item>
/// <item><b>an entry</b> (<see cref="ItemId"/> set, no hold): an item in the storage, with its permanent <see cref="EntryId"/>, cards and refine level;</item>
/// <item><b>a move under way</b> (<see cref="HoldId"/> set): a withdrawal's entry or currency taken out at the hold, or a deposit's kept place (<see cref="ItemId"/> empty) or currency to come.</item>
/// </list>
/// A hold whose save never lands is undone: by the server when it knows, else at the next claim of a character of the account (no older stay of its mover can save then).
/// </summary>
public sealed class AccountStorageRow
{
    /// <summary>The row's own number.</summary>
    public long Id { get; set; }

    /// <summary>The account.</summary>
    public Guid AccountId { get; set; }

    /// <summary>The world (ADR-004 point 4, T-819): an account has one storage per world. Every row from before T-819 is in <c>main</c>.</summary>
    public string WorldId { get; set; } = Game.Shared.Vocabulary.WorldIds.Main;

    /// <summary>The entry's permanent id (unique over bags and storages); null for the head, currency and a deposit's place.</summary>
    public long? EntryId { get; set; }

    /// <summary>The item; an empty string for a deposit's kept place; null for the head and currency under way.</summary>
    public string? ItemId { get; set; }

    /// <summary>Units of the entry.</summary>
    public int Quantity { get; set; }

    /// <summary>Cards of the entry.</summary>
    public string[] Cards { get; set; } = [];

    /// <summary>Refine level of the entry.</summary>
    public int Refine { get; set; }

    /// <summary>The crafter's stamp (T-1022): the character whose skill-opened refine last succeeded on the entry, or null. No foreign key: an id whose character is gone names nobody.</summary>
    public Guid? Crafter { get; set; }

    /// <summary>The head's currency, or currency under way.</summary>
    public long Currency { get; set; }

    /// <summary>The hold's token while a move is under way; null otherwise.</summary>
    public Guid? HoldId { get; set; }

    /// <summary>The character moving (while a move is under way).</summary>
    public Guid? HoldCharacterId { get; set; }

    /// <summary>A "Guild storage moves" term (while a move is under way).</summary>
    public string? HoldMove { get; set; }

    /// <summary>When the row was made (UTC).</summary>
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Table <c>duo_profiles</c> (T-1019): a character's profile card (option ids of <c>balance.yaml</c> <c>duo</c> only: nothing a player typed), whether it is looking
/// for a duo, and when a bond of it was last broken (for the wait before the next). A row exists once the character stored a card or broke a bond. Goes when the
/// character is deleted or its account erased.
/// </summary>
public sealed class DuoProfileRow
{
    /// <summary>The character (permanent id).</summary>
    public Guid CharacterId { get; set; }

    /// <summary>A <c>playstyle.*</c> option, or null (not said).</summary>
    public string? Playstyle { get; set; }

    /// <summary>A <c>shift.*</c> option, or null.</summary>
    public string? Shift { get; set; }

    /// <summary>A <c>voice.*</c> option, or null.</summary>
    public string? Voice { get; set; }

    /// <summary>The <c>dept.*</c> tags.</summary>
    public string[] Tags { get; set; } = [];

    /// <summary>True when it is looking for a duo.</summary>
    public bool Looking { get; set; }

    /// <summary>When a bond of it was last broken (UTC), or null.</summary>
    public DateTime? UnbondedAt { get; set; }

    /// <summary>When the card was last stored (UTC); null while the row only holds <see cref="UnbondedAt"/>.</summary>
    public DateTime? UpdatedAt { get; set; }
}

/// <summary>
/// Table <c>duo_bonds</c> (T-1019): two characters of one world and their affinity: the total, the game day the day's points are of, those points, and the game day of
/// the last check-in (-1 before the first). A character is in at most one row, as either side (checked in the transaction that adds a row, on the two locked
/// character rows). Nothing else is shared between the two: no items, no storage. Goes when either breaks it, is deleted or its account is erased.
/// </summary>
public sealed class DuoBondRow
{
    /// <summary>From an identity sequence.</summary>
    public long Id { get; set; }

    /// <summary>The world both characters are of (ADR-004).</summary>
    public string WorldId { get; set; } = Game.Shared.Vocabulary.WorldIds.Main;

    /// <summary>The one who asked (permanent id).</summary>
    public Guid CharacterA { get; set; }

    /// <summary>The one who accepted (permanent id).</summary>
    public Guid CharacterB { get; set; }

    /// <summary>The affinity.</summary>
    public long Affinity { get; set; }

    /// <summary>The game day <see cref="DayPoints"/> are of.</summary>
    public long Day { get; set; }

    /// <summary>The points counted on <see cref="Day"/>, before any bonus.</summary>
    public int DayPoints { get; set; }

    /// <summary>The game day of the last check-in, or -1.</summary>
    public long CheckInDay { get; set; }

    /// <summary>When it was made (UTC).</summary>
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Table <c>premium_balances</c> (T-1053, ADR-008 R9): one row per account that ever held premium currency, account-wide (every world). The ledger is the record; this row is its sum, kept
/// to lock (every change takes it <c>FOR UPDATE</c> first) and to check: both parts are never below zero (a database check). No foreign key to <c>accounts</c>: like the ledger it names an id.
/// </summary>
public sealed class PremiumBalanceRow
{
    /// <summary>The account.</summary>
    public Guid AccountId { get; set; }

    /// <summary>Paid currency held (store orders).</summary>
    public long Paid { get; set; }

    /// <summary>Earned currency held (ads, the pass, staff).</summary>
    public long Earned { get; set; }

    /// <summary>When it last changed (UTC).</summary>
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// Table <c>premium_ledger</c> (T-1053, ADR-008 R13): one row per grant, spend and revoke of premium currency, append-only: triggers refuse every <c>UPDATE</c>, <c>DELETE</c> and
/// <c>TRUNCATE</c>, whoever asks. The reason and id are unique (per account for a purchase), so an order never pays twice. It refers to no player table: an erased account's rows stay,
/// naming only its id (what is kept, and how long, is T-1060's: ADR-008 R18).
/// </summary>
public sealed class PremiumLedgerRow
{
    /// <summary>From an identity sequence: the order rows were written in.</summary>
    public long Id { get; set; }

    /// <summary>The account.</summary>
    public Guid AccountId { get; set; }

    /// <summary>The world a spend was delivered in; null for account-wide grants and revokes.</summary>
    public string? WorldId { get; set; }

    /// <summary>A "Premium ledger kinds" term.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>A "Premium ledger reasons" term.</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>The order, callback, request or season id.</summary>
    public string RefId { get; set; } = string.Empty;

    /// <summary>What was asked for.</summary>
    public long Amount { get; set; }

    /// <summary>The paid part moved.</summary>
    public long PaidPart { get; set; }

    /// <summary>The earned part moved.</summary>
    public long EarnedPart { get; set; }

    /// <summary>What a revoke could not take (already spent).</summary>
    public long Unrecovered { get; set; }

    /// <summary>The whole balance after the row.</summary>
    public long BalanceAfter { get; set; }

    /// <summary>The premium catalogue entry a spend bought.</summary>
    public string? EntryId { get; set; }

    /// <summary>The staff member of a staff grant or revoke.</summary>
    public string? StaffId { get; set; }

    /// <summary>The audit row written with a staff change.</summary>
    public long? AuditId { get; set; }

    /// <summary>When (UTC).</summary>
    public DateTime At { get; set; }
}
