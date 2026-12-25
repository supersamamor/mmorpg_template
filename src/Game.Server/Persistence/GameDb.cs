using Game.Shared.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Game.Server.Persistence;

/// <summary>
/// The player-state database (PostgreSQL; content is never in it). Create contexts with <see cref="GameDatabase.Open"/>, use one per operation, and never on a
/// tick thread. Table and column names are written out, so they do not change when a C# name does.
/// </summary>
public sealed class GameDb(DbContextOptions<GameDb> options) : DbContext(options)
{
    /// <summary>The unique index on an account's normalised username.</summary>
    public const string UsernameIndex = "ux_accounts_username";

    /// <summary>The unique index that decides who gets a character name on a world (T-819: the name key and the world).</summary>
    public const string CharacterNameIndex = "ux_characters_world_name_key";

    /// <summary>The unique index that keeps two live characters out of one slot of an account on a world.</summary>
    public const string CharacterSlotIndex = "ux_characters_account_world_slot";

    /// <summary>The longest world id a column holds (ADR-004).</summary>
    public const int WorldIdLength = Game.Shared.Vocabulary.WorldIds.MaxLength;

    /// <summary>The primary key that keeps an item from being two characters'.</summary>
    public const string ItemKey = "pk_character_items";

    /// <summary>The unique index that keeps two items out of one equipment slot.</summary>
    public const string ItemSlotIndex = "ux_character_items_slot";

    /// <summary>Accounts.</summary>
    public DbSet<AccountRow> Accounts => Set<AccountRow>();

    /// <summary>Deletion requests and what came of them (T-703).</summary>
    public DbSet<AccountDeletionRow> AccountDeletions => Set<AccountDeletionRow>();

    /// <summary>Live sign-ins.</summary>
    public DbSet<SessionRow> Sessions => Set<SessionRow>();

    /// <summary>The longest appearance id a column holds (T-705); ids are checked against the content before they are stored.</summary>
    public const int AppearanceIdLength = 128;

    /// <summary>Characters, deleted ones included.</summary>
    public DbSet<CharacterRow> Characters => Set<CharacterRow>();

    /// <summary>Server runs (T-702).</summary>
    public DbSet<ServerRunRow> Runs => Set<ServerRunRow>();

    /// <summary>Saved characters (T-702).</summary>
    public DbSet<CharacterStateRow> CharacterStates => Set<CharacterStateRow>();

    /// <summary>Their items (T-702).</summary>
    public DbSet<ItemRow> Items => Set<ItemRow>();

    /// <summary>The outfits they own (T-708).</summary>
    public DbSet<OutfitRow> Outfits => Set<OutfitRow>();

    /// <summary>The staff the audit log names (T-804).</summary>
    public DbSet<AdminStaffRow> Staff => Set<AdminStaffRow>();

    /// <summary>The audit log (T-804): append-only.</summary>
    public DbSet<AdminAuditRow> Audit => Set<AdminAuditRow>();

    /// <summary>Bans and mutes (T-806).</summary>
    public DbSet<AccountSanctionRow> Sanctions => Set<AccountSanctionRow>();

    /// <summary>The support queue (T-806).</summary>
    public DbSet<SupportRequestRow> SupportRequests => Set<SupportRequestRow>();

    /// <summary>Items staff made (T-806): <c>source = admin</c>.</summary>
    public DbSet<AdminItemRow> AdminItems => Set<AdminItemRow>();

    /// <summary>Who blocks whom in chat (T-901).</summary>
    public DbSet<ChatBlockRow> ChatBlocks => Set<ChatBlockRow>();

    /// <summary>Players' reports of chat lines (T-901).</summary>
    public DbSet<ChatReportRow> ChatReports => Set<ChatReportRow>();

    /// <summary>Guilds (T-904).</summary>
    public DbSet<GuildRow> Guilds => Set<GuildRow>();

    /// <summary>Guilds' ranks (T-904).</summary>
    public DbSet<GuildRankRow> GuildRanks => Set<GuildRankRow>();

    /// <summary>Guilds' members (T-904).</summary>
    public DbSet<GuildMemberRow> GuildMembers => Set<GuildMemberRow>();

    /// <summary>Guild storage entries (T-905).</summary>
    public DbSet<GuildStorageItemRow> GuildStorageItems => Set<GuildStorageItemRow>();

    /// <summary>Guild storage moves under way (T-905).</summary>
    public DbSet<GuildStorageHoldRow> GuildStorageHolds => Set<GuildStorageHoldRow>();

    /// <summary>Guild storage log (T-905).</summary>
    public DbSet<GuildStorageLogRow> GuildStorageLog => Set<GuildStorageLogRow>();

    /// <summary>Duo profile cards (T-1019).</summary>
    public DbSet<DuoProfileRow> DuoProfiles => Set<DuoProfileRow>();

    /// <summary>Duo bonds (T-1019).</summary>
    public DbSet<DuoBondRow> DuoBonds => Set<DuoBondRow>();

    /// <summary>Personal storage: entries, currency and moves under way (T-818).</summary>
    public DbSet<AccountStorageRow> AccountStorage => Set<AccountStorageRow>();

    /// <summary>Premium currency balances, one per account (T-1053).</summary>
    public DbSet<PremiumBalanceRow> PremiumBalances => Set<PremiumBalanceRow>();

    /// <summary>The premium currency's ledger (T-1053): append-only.</summary>
    public DbSet<PremiumLedgerRow> PremiumLedger => Set<PremiumLedgerRow>();

    /// <summary>The unique index that makes a store order, ad callback, pass reward, staff request or refund change the balance once (T-1053, ADR-008 R13).</summary>
    public const string PremiumRefIndex = "ux_premium_ledger_ref";

    /// <summary>The unique index that makes a client's purchase request spend once per account (T-1053).</summary>
    public const string PremiumPurchaseIndex = "ux_premium_ledger_purchase";

    /// <summary>The trigger function that refuses changing or deleting premium ledger rows (T-1053).</summary>
    public const string PremiumLedgerGuard = "premium_ledger_append_only";

    /// <summary>The world list (T-819).</summary>
    public DbSet<WorldRow> Worlds => Set<WorldRow>();

    /// <summary>The world each account's newest game is on (T-819).</summary>
    public DbSet<AccountPresenceRow> AccountPresence => Set<AccountPresenceRow>();

    /// <summary>The unique index that makes an account's storage head row one per world (T-818; T-819 adds the world).</summary>
    public const string AccountStorageHeadIndex = "ux_account_storage_head";

    /// <summary>The unique index on guild names' keys per world (T-904; T-819 adds the world).</summary>
    public const string GuildNameIndex = "ux_guilds_world_name_key";

    /// <summary>The unique index that keeps a character in one guild (T-904).</summary>
    public const string GuildMemberIndex = "ux_guild_members_character";

    /// <summary>The trigger function that refuses changing or deleting audit rows.</summary>
    public const string AuditGuard = "admin_audit_append_only";

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<AccountRow>(e =>
        {
            e.ToTable("accounts");
            e.HasKey(a => a.Id);
            e.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(a => a.Username).HasColumnName("username").HasMaxLength(AccountRules.MaxUsernameLength);
            e.Property(a => a.PasswordHash).HasColumnName("password_hash").HasMaxLength(256);
            e.Property(a => a.CreatedAt).HasColumnName("created_at");
            e.Property(a => a.PasswordChangedAt).HasColumnName("password_changed_at");
            e.Property(a => a.EraseAfter).HasColumnName("erase_after");
            e.HasIndex(a => a.Username).IsUnique().HasDatabaseName(UsernameIndex);
            e.HasIndex(a => a.EraseAfter).HasFilter("erase_after IS NOT NULL").HasDatabaseName("ix_accounts_erase_after");
        });
        model.Entity<AccountDeletionRow>(e =>
        {
            e.ToTable("account_deletions");
            e.HasKey(d => d.AccountId);
            e.Property(d => d.AccountId).HasColumnName("account_id").ValueGeneratedNever();
            e.Property(d => d.RequestedAt).HasColumnName("requested_at");
            e.Property(d => d.ErasedAt).HasColumnName("erased_at");
        });
        model.Entity<SessionRow>(e =>
        {
            e.ToTable("account_sessions");
            e.HasKey(s => s.TokenHash);
            e.Property(s => s.TokenHash).HasColumnName("token_hash").HasMaxLength(32);
            e.Property(s => s.AccountId).HasColumnName("account_id");
            e.Property(s => s.CreatedAt).HasColumnName("created_at");
            e.Property(s => s.ExpiresAt).HasColumnName("expires_at");
            e.HasIndex(s => s.AccountId).HasDatabaseName("ix_account_sessions_account_id");
            e.HasOne<AccountRow>().WithMany().HasForeignKey(s => s.AccountId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<CharacterRow>(e =>
        {
            e.ToTable("characters", t => t.HasCheckConstraint("ck_characters_slot", "slot >= 0"));
            e.HasKey(c => c.Id);
            e.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(c => c.AccountId).HasColumnName("account_id");
            e.Property(c => c.WorldId).HasColumnName("world_id").HasMaxLength(WorldIdLength).HasDefaultValue(Game.Shared.Vocabulary.WorldIds.Main);   // rows from before T-819 are in main
            e.Property(c => c.Slot).HasColumnName("slot");
            e.Property(c => c.Name).HasColumnName("name").HasMaxLength(CharacterNameRules.LongestAllowed);
            e.Property(c => c.NameKey).HasColumnName("name_key").HasMaxLength(CharacterNameRules.LongestAllowed);
            e.Property(c => c.JobId).HasColumnName("job_id").HasMaxLength(128);
            e.Property(c => c.Gender).HasColumnName("gender").HasMaxLength(AppearanceIdLength);
            e.Property(c => c.SkinToneId).HasColumnName("skin_tone_id").HasMaxLength(AppearanceIdLength);
            e.Property(c => c.FaceId).HasColumnName("face_id").HasMaxLength(AppearanceIdLength);
            e.Property(c => c.HairstyleId).HasColumnName("hairstyle_id").HasMaxLength(AppearanceIdLength);
            e.Property(c => c.HairColorId).HasColumnName("hair_color_id").HasMaxLength(AppearanceIdLength);
            e.Property(c => c.CreatedAt).HasColumnName("created_at");
            e.Property(c => c.DeletedAt).HasColumnName("deleted_at");
            e.HasIndex(c => new { c.WorldId, c.NameKey }).IsUnique().HasDatabaseName(CharacterNameIndex);
            e.HasIndex(c => new { c.AccountId, c.WorldId, c.Slot }).IsUnique().HasFilter("deleted_at IS NULL").HasDatabaseName(CharacterSlotIndex);
            // Restrict: an account with characters is removed deliberately (T-703), never by a cascade.
            e.HasOne<AccountRow>().WithMany().HasForeignKey(c => c.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ServerRunRow>(e =>
        {
            e.ToTable("server_runs");
            e.HasKey(r => r.Id);
            e.Property(r => r.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(r => r.StartedAt).HasColumnName("started_at");
            e.Property(r => r.SeenAt).HasColumnName("seen_at");
            e.Property(r => r.EndedAt).HasColumnName("ended_at");
        });
        model.Entity<WorldRow>(e =>
        {
            e.ToTable("worlds", t => t.HasCheckConstraint("ck_worlds_counts", "players >= 0 AND player_limit >= 0"));
            e.HasKey(w => w.Id);
            e.Property(w => w.Id).HasColumnName("id").HasMaxLength(WorldIdLength).ValueGeneratedNever();
            e.Property(w => w.Name).HasColumnName("name").HasMaxLength(Game.Shared.Vocabulary.WorldIds.MaxNameLength);
            e.Property(w => w.PublicAddress).HasColumnName("public_address").HasMaxLength(256);
            e.Property(w => w.Players).HasColumnName("players");
            e.Property(w => w.PlayerLimit).HasColumnName("player_limit");
            e.Property(w => w.OpenForLogins).HasColumnName("open_for_logins");
            e.Property(w => w.OpenForCharacters).HasColumnName("open_for_characters");
            e.Property(w => w.Instance).HasColumnName("instance");
            e.Property(w => w.StartedAt).HasColumnName("started_at");
            e.Property(w => w.SeenAt).HasColumnName("seen_at");
            e.Property(w => w.StoppedAt).HasColumnName("stopped_at");
        });
        model.Entity<AccountPresenceRow>(e =>
        {
            e.ToTable("account_presence");
            e.HasKey(p => p.AccountId);
            e.Property(p => p.AccountId).HasColumnName("account_id").ValueGeneratedNever();
            e.Property(p => p.WorldId).HasColumnName("world_id").HasMaxLength(WorldIdLength);
            e.Property(p => p.Since).HasColumnName("since");
            e.HasIndex(p => p.WorldId).HasDatabaseName("ix_account_presence_world");
            e.HasOne<AccountRow>().WithMany().HasForeignKey(p => p.AccountId).OnDelete(DeleteBehavior.Cascade);   // erasing the account (T-703) takes it along
        });
        model.Entity<CharacterStateRow>(e =>
        {
            e.ToTable("character_states", t =>
            {
                t.HasCheckConstraint("ck_character_states_currency", "currency >= 0");
                t.HasCheckConstraint("ck_character_states_counts", "claim >= 1 AND version >= 0 AND turn_in_sequence >= 0");
            });
            e.HasKey(s => s.CharacterId);
            e.Property(s => s.CharacterId).HasColumnName("character_id").ValueGeneratedNever();
            e.Property(s => s.Claim).HasColumnName("claim");
            e.Property(s => s.HeldBy).HasColumnName("held_by");
            e.Property(s => s.Version).HasColumnName("version");
            e.Property(s => s.SavedAt).HasColumnName("saved_at");
            e.Property(s => s.MapId).HasColumnName("map_id").HasMaxLength(128);
            e.Property(s => s.CellX).HasColumnName("cell_x");
            e.Property(s => s.CellY).HasColumnName("cell_y");
            e.Property(s => s.Facing).HasColumnName("facing").HasMaxLength(8);
            e.Property(s => s.Hp).HasColumnName("hp");
            e.Property(s => s.Sp).HasColumnName("sp");
            e.Property(s => s.SaveMapId).HasColumnName("save_map_id").HasMaxLength(128);
            e.Property(s => s.SaveCellX).HasColumnName("save_cell_x");
            e.Property(s => s.SaveCellY).HasColumnName("save_cell_y");
            e.Property(s => s.BaseLevel).HasColumnName("base_level");
            e.Property(s => s.BaseExp).HasColumnName("base_exp");
            e.Property(s => s.JobId).HasColumnName("job_id").HasMaxLength(128);
            e.Property(s => s.JobLevel).HasColumnName("job_level");
            e.Property(s => s.JobExp).HasColumnName("job_exp");
            e.Property(s => s.StatPoints).HasColumnName("stat_points");
            e.Property(s => s.SkillPoints).HasColumnName("skill_points");
            e.Property(s => s.Currency).HasColumnName("currency");
            e.Property(s => s.TurnInSequence).HasColumnName("turn_in_sequence");
            e.Property(s => s.AutopilotUsedMs).HasColumnName("autopilot_used_ms");
            e.Property(s => s.AutopilotDayStartedAt).HasColumnName("autopilot_day_started_at");
            e.Property(s => s.Stats).HasColumnName("stats").HasColumnType("jsonb");
            e.Property(s => s.Skills).HasColumnName("skills").HasColumnType("jsonb");
            e.Property(s => s.Quests).HasColumnName("quests").HasColumnType("jsonb");
            e.Property(s => s.Cooldowns).HasColumnName("cooldowns").HasColumnType("jsonb");
            e.Property(s => s.SetAside).HasColumnName("set_aside").HasColumnType("jsonb");
            e.Property(s => s.OutfitSlots).HasColumnName("outfit_slots").HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb");   // rows from before T-708 get the default
            e.Property(s => s.OutfitsHidden).HasColumnName("outfits_hidden").HasDefaultValue(false);
            e.HasOne<CharacterRow>().WithOne().HasForeignKey<CharacterStateRow>(s => s.CharacterId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ServerRunRow>().WithMany().HasForeignKey(s => s.HeldBy).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(s => s.HeldBy).HasDatabaseName("ix_character_states_held_by").HasFilter("held_by IS NOT NULL");
        });
        model.Entity<OutfitRow>(e =>
        {
            e.ToTable("character_outfits");
            e.HasKey(o => new { o.CharacterId, o.OutfitId });
            e.Property(o => o.CharacterId).HasColumnName("character_id");
            e.Property(o => o.OutfitId).HasColumnName("outfit_id").HasMaxLength(128);
            e.HasOne<CharacterStateRow>().WithMany().HasForeignKey(o => o.CharacterId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ItemRow>(e =>
        {
            e.ToTable("character_items", t => t.HasCheckConstraint("ck_character_items_quantity", "quantity >= 1 AND refine >= 0"));
            e.HasKey(i => i.Id).HasName(ItemKey);
            e.Property(i => i.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(i => i.CharacterId).HasColumnName("character_id");
            e.Property(i => i.ItemId).HasColumnName("item_id").HasMaxLength(128);
            e.Property(i => i.Quantity).HasColumnName("quantity");
            e.Property(i => i.Slot).HasColumnName("slot").HasMaxLength(32);
            e.Property(i => i.Cards).HasColumnName("cards");
            e.Property(i => i.Refine).HasColumnName("refine");
            e.Property(i => i.Crafter).HasColumnName("crafter");   // T-1022: no foreign key on purpose, an erased character's id names nobody
            e.Property(i => i.Aside).HasColumnName("aside").HasMaxLength(64);
            e.HasIndex(i => i.CharacterId).HasDatabaseName("ix_character_items_character_id");
            e.HasIndex(i => i.Crafter).HasFilter("crafter IS NOT NULL").HasDatabaseName("ix_character_items_crafter");   // erasing an account blanks its stamps
            e.HasIndex(i => new { i.CharacterId, i.Slot }).IsUnique().HasFilter("slot IS NOT NULL").HasDatabaseName(ItemSlotIndex);
            e.HasOne<CharacterStateRow>().WithMany().HasForeignKey(i => i.CharacterId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<AdminStaffRow>(e =>
        {
            e.ToTable("admin_staff");
            e.HasKey(s => s.Id);
            e.Property(s => s.Id).HasColumnName("id").HasMaxLength(128).ValueGeneratedNever();
            e.Property(s => s.DisplayName).HasColumnName("display_name").HasMaxLength(64);
            e.Property(s => s.Role).HasColumnName("role").HasMaxLength(16);
            e.Property(s => s.FirstSeenAt).HasColumnName("first_seen_at");
            e.Property(s => s.LastSeenAt).HasColumnName("last_seen_at");
        });
        model.Entity<AdminAuditRow>(e =>
        {
            e.ToTable("admin_audit", t => t.HasCheckConstraint("ck_admin_audit_reason", "length(btrim(reason)) > 0"));
            e.HasKey(a => a.Id);
            e.Property(a => a.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(a => a.At).HasColumnName("at");
            e.Property(a => a.RequestId).HasColumnName("request_id").HasMaxLength(64);
            e.Property(a => a.StaffId).HasColumnName("staff_id").HasMaxLength(128);
            e.Property(a => a.StaffRole).HasColumnName("staff_role").HasMaxLength(16);
            e.Property(a => a.Action).HasColumnName("action").HasMaxLength(64);
            e.Property(a => a.TargetKind).HasColumnName("target_kind").HasMaxLength(32);
            e.Property(a => a.TargetId).HasColumnName("target_id").HasMaxLength(64);
            e.Property(a => a.Before).HasColumnName("before").HasColumnType("jsonb");
            e.Property(a => a.After).HasColumnName("after").HasColumnType("jsonb");
            e.Property(a => a.Reason).HasColumnName("reason").HasMaxLength(Game.Shared.Protocol.AdminCommandFields.MaxReasonLength);
            e.Property(a => a.WorldId).HasColumnName("world_id").HasMaxLength(WorldIdLength).HasDefaultValue(Game.Shared.Vocabulary.WorldIds.Main);   // T-821: rows from before it are main's
            e.HasIndex(a => new { a.WorldId, a.Id }).HasDatabaseName("ix_admin_audit_world");
            e.HasIndex(a => new { a.TargetId, a.Id }).HasDatabaseName("ix_admin_audit_target");
            e.HasIndex(a => new { a.StaffId, a.Id }).HasDatabaseName("ix_admin_audit_staff");
            e.HasIndex(a => a.At).HasDatabaseName("ix_admin_audit_at");
            e.HasOne<AdminStaffRow>().WithMany().HasForeignKey(a => a.StaffId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<AccountSanctionRow>(e =>
        {
            e.ToTable("account_sanctions", t => t.HasCheckConstraint("ck_account_sanctions_kind", "kind IN ('ban', 'mute') AND (kind = 'ban' OR until IS NOT NULL)"));
            e.HasKey(s => s.Id);
            e.Property(s => s.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(s => s.AccountId).HasColumnName("account_id");
            e.Property(s => s.Kind).HasColumnName("kind").HasMaxLength(16);
            e.Property(s => s.CreatedAt).HasColumnName("created_at");
            e.Property(s => s.Until).HasColumnName("until");
            e.Property(s => s.AuditId).HasColumnName("audit_id");
            e.Property(s => s.LiftedAt).HasColumnName("lifted_at");
            e.Property(s => s.LiftedAuditId).HasColumnName("lifted_audit_id");
            e.HasIndex(s => new { s.AccountId, s.Kind }).HasDatabaseName("ix_account_sanctions_account");
            e.HasOne<AccountRow>().WithMany().HasForeignKey(s => s.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<SupportRequestRow>(e =>
        {
            e.ToTable("support_requests", t => t.HasCheckConstraint("ck_support_requests_terms",
                "kind IN ('deletion', 'export') AND status IN ('open', 'done', 'cancelled')"));
            e.HasKey(r => r.Id);
            e.Property(r => r.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(r => r.AccountId).HasColumnName("account_id");
            e.Property(r => r.Kind).HasColumnName("kind").HasMaxLength(16);
            e.Property(r => r.Status).HasColumnName("status").HasMaxLength(16);
            e.Property(r => r.OpenedAt).HasColumnName("opened_at");
            e.Property(r => r.OpenedAuditId).HasColumnName("opened_audit_id");
            e.Property(r => r.ClosedAt).HasColumnName("closed_at");
            e.Property(r => r.ClosedAuditId).HasColumnName("closed_audit_id");
            e.HasIndex(r => new { r.Status, r.Id }).HasDatabaseName("ix_support_requests_status");
            e.HasIndex(r => r.AccountId).HasDatabaseName("ix_support_requests_account");
            e.HasOne<AccountRow>().WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<AdminItemRow>(e =>
        {
            e.ToTable("admin_items");
            e.HasKey(i => i.ItemInstanceId);
            e.Property(i => i.ItemInstanceId).HasColumnName("item_instance_id").ValueGeneratedNever();
            e.Property(i => i.ItemId).HasColumnName("item_id").HasMaxLength(128);
            e.Property(i => i.Quantity).HasColumnName("quantity");
            e.Property(i => i.CreatedAt).HasColumnName("created_at");
            e.Property(i => i.AuditId).HasColumnName("audit_id");
        });
        model.Entity<ChatBlockRow>(e =>
        {
            e.ToTable("chat_blocks");
            e.HasKey(b => new { b.AccountId, b.BlockedCharacterId });
            e.Property(b => b.AccountId).HasColumnName("account_id");
            e.Property(b => b.BlockedCharacterId).HasColumnName("blocked_character_id");
            e.Property(b => b.CreatedAt).HasColumnName("created_at");
            e.HasIndex(b => b.BlockedCharacterId).HasDatabaseName("ix_chat_blocks_blocked");
            e.HasOne<AccountRow>().WithMany().HasForeignKey(b => b.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CharacterRow>().WithMany().HasForeignKey(b => b.BlockedCharacterId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ChatReportRow>(e =>
        {
            e.ToTable("chat_reports", t => t.HasCheckConstraint("ck_chat_reports_status", "status IN ('open', 'closed') AND (status = 'open') = (closed_at IS NULL)"));
            e.HasKey(r => r.Id);
            e.Property(r => r.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(r => r.ReportedAt).HasColumnName("reported_at");
            e.Property(r => r.ReporterAccountId).HasColumnName("reporter_account_id");
            e.Property(r => r.ReporterCharacterId).HasColumnName("reporter_character_id");
            e.Property(r => r.SenderAccountId).HasColumnName("sender_account_id");
            e.Property(r => r.SenderCharacterId).HasColumnName("sender_character_id");
            e.Property(r => r.Channel).HasColumnName("channel").HasMaxLength(32);
            e.Property(r => r.Text).HasColumnName("text");   // no fixed width: the longest line is server configuration
            e.Property(r => r.SaidAt).HasColumnName("said_at");
            e.Property(r => r.Status).HasColumnName("status").HasMaxLength(16);
            e.Property(r => r.ClosedAt).HasColumnName("closed_at");
            e.Property(r => r.ClosedAuditId).HasColumnName("closed_audit_id");
            e.HasIndex(r => new { r.Status, r.Id }).HasDatabaseName("ix_chat_reports_status");
            e.HasIndex(r => r.ReporterAccountId).HasDatabaseName("ix_chat_reports_reporter");
            e.HasIndex(r => r.SenderAccountId).HasDatabaseName("ix_chat_reports_sender");
            e.HasOne<AccountRow>().WithMany().HasForeignKey(r => r.ReporterAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AccountRow>().WithMany().HasForeignKey(r => r.SenderAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CharacterRow>().WithMany().HasForeignKey(r => r.ReporterCharacterId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CharacterRow>().WithMany().HasForeignKey(r => r.SenderCharacterId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<GuildRow>(e =>
        {
            e.ToTable("guilds");
            e.HasKey(g => g.Id);
            e.Property(g => g.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(g => g.WorldId).HasColumnName("world_id").HasMaxLength(WorldIdLength).HasDefaultValue(Game.Shared.Vocabulary.WorldIds.Main);   // guilds from before T-819 are in main
            e.Property(g => g.Name).HasColumnName("name").HasMaxLength(CharacterNameRules.LongestAllowed);
            e.Property(g => g.NameKey).HasColumnName("name_key").HasMaxLength(CharacterNameRules.LongestAllowed);
            e.Property(g => g.Emblem).HasColumnName("emblem").HasMaxLength(128);
            e.Property(g => g.Notice).HasColumnName("notice");   // no fixed width: the longest notice is server configuration
            e.Property(g => g.Version).HasColumnName("version");
            e.Property(g => g.CreatedAt).HasColumnName("created_at");
            e.Property(g => g.FoundedAt).HasColumnName("founded_at");
            e.Property(g => g.StorageCurrency).HasColumnName("storage_currency").HasDefaultValue(0L);
            e.HasIndex(g => new { g.WorldId, g.NameKey }).IsUnique().HasDatabaseName(GuildNameIndex);
        });
        model.Entity<GuildRankRow>(e =>
        {
            e.ToTable("guild_ranks", t => t.HasCheckConstraint("ck_guild_ranks_position", "position >= 0"));
            e.HasKey(r => new { r.GuildId, r.Position });
            e.Property(r => r.GuildId).HasColumnName("guild_id");
            e.Property(r => r.Position).HasColumnName("position");
            e.Property(r => r.Name).HasColumnName("name").HasMaxLength(CharacterNameRules.LongestAllowed);
            e.Property(r => r.Permissions).HasColumnName("permissions");
            e.HasOne<GuildRow>().WithMany().HasForeignKey(r => r.GuildId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<GuildMemberRow>(e =>
        {
            e.ToTable("guild_members", t => t.HasCheckConstraint("ck_guild_members_rank", "rank >= 0"));
            e.HasKey(m => m.Id);
            e.Property(m => m.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(m => m.CharacterId).HasColumnName("character_id");
            e.Property(m => m.GuildId).HasColumnName("guild_id");
            e.Property(m => m.Rank).HasColumnName("rank");
            e.Property(m => m.JoinedAt).HasColumnName("joined_at");
            e.HasIndex(m => m.CharacterId).IsUnique().HasDatabaseName(GuildMemberIndex);
            e.HasIndex(m => m.GuildId).HasDatabaseName("ix_guild_members_guild");
            e.HasOne<GuildRow>().WithMany().HasForeignKey(m => m.GuildId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CharacterRow>().WithMany().HasForeignKey(m => m.CharacterId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<DuoProfileRow>(e =>
        {
            e.ToTable("duo_profiles");
            e.HasKey(p => p.CharacterId);
            e.Property(p => p.CharacterId).HasColumnName("character_id").ValueGeneratedNever();
            e.Property(p => p.Playstyle).HasColumnName("playstyle").HasMaxLength(Game.Shared.Duo.DuoRules.MaxIdLength);
            e.Property(p => p.Shift).HasColumnName("shift").HasMaxLength(Game.Shared.Duo.DuoRules.MaxIdLength);
            e.Property(p => p.Voice).HasColumnName("voice").HasMaxLength(Game.Shared.Duo.DuoRules.MaxIdLength);
            e.Property(p => p.Tags).HasColumnName("tags");
            e.Property(p => p.Looking).HasColumnName("looking");
            e.Property(p => p.UnbondedAt).HasColumnName("unbonded_at");
            e.Property(p => p.UpdatedAt).HasColumnName("updated_at");
            e.HasOne<CharacterRow>().WithMany().HasForeignKey(p => p.CharacterId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<DuoBondRow>(e =>
        {
            e.ToTable("duo_bonds", t => t.HasCheckConstraint("ck_duo_bonds_sides", "character_a <> character_b AND affinity >= 0 AND day_points >= 0"));
            e.HasKey(b => b.Id);
            e.Property(b => b.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(b => b.WorldId).HasColumnName("world_id").HasMaxLength(WorldIdLength);
            e.Property(b => b.CharacterA).HasColumnName("character_a");
            e.Property(b => b.CharacterB).HasColumnName("character_b");
            e.Property(b => b.Affinity).HasColumnName("affinity");
            e.Property(b => b.Day).HasColumnName("day");
            e.Property(b => b.DayPoints).HasColumnName("day_points");
            e.Property(b => b.CheckInDay).HasColumnName("check_in_day");
            e.Property(b => b.CreatedAt).HasColumnName("created_at");
            e.HasIndex(b => b.CharacterA).IsUnique().HasDatabaseName("ux_duo_bonds_character_a");
            e.HasIndex(b => b.CharacterB).IsUnique().HasDatabaseName("ux_duo_bonds_character_b");
            e.HasOne<CharacterRow>().WithMany().HasForeignKey(b => b.CharacterA).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CharacterRow>().WithMany().HasForeignKey(b => b.CharacterB).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<GuildStorageItemRow>(e =>
        {
            e.ToTable("guild_storage_items", t => t.HasCheckConstraint("ck_guild_storage_items_quantity", "quantity > 0"));
            e.HasKey(i => i.Id);
            e.Property(i => i.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(i => i.GuildId).HasColumnName("guild_id");
            e.Property(i => i.ItemId).HasColumnName("item_id").HasMaxLength(128);
            e.Property(i => i.Quantity).HasColumnName("quantity");
            e.Property(i => i.Cards).HasColumnName("cards");
            e.Property(i => i.Refine).HasColumnName("refine");
            e.Property(i => i.Crafter).HasColumnName("crafter");
            e.HasIndex(i => i.GuildId).HasDatabaseName("ix_guild_storage_items_guild");
            e.HasIndex(i => i.Crafter).HasFilter("crafter IS NOT NULL").HasDatabaseName("ix_guild_storage_items_crafter");
            e.HasOne<GuildRow>().WithMany().HasForeignKey(i => i.GuildId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<GuildStorageHoldRow>(e =>
        {
            e.ToTable("guild_storage_holds", t => t.HasCheckConstraint("ck_guild_storage_holds_amounts", "quantity >= 0 AND currency >= 0"));
            e.HasKey(h => h.Id);
            e.Property(h => h.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(h => h.GuildId).HasColumnName("guild_id");
            e.Property(h => h.CharacterId).HasColumnName("character_id");
            e.Property(h => h.Move).HasColumnName("move").HasMaxLength(16);
            e.Property(h => h.EntryId).HasColumnName("entry_id");
            e.Property(h => h.ItemId).HasColumnName("item_id").HasMaxLength(128);
            e.Property(h => h.Quantity).HasColumnName("quantity");
            e.Property(h => h.Cards).HasColumnName("cards");
            e.Property(h => h.Refine).HasColumnName("refine");
            e.Property(h => h.Crafter).HasColumnName("crafter");
            e.Property(h => h.Currency).HasColumnName("currency");
            e.Property(h => h.CreatedAt).HasColumnName("created_at");
            e.HasIndex(h => h.GuildId).HasDatabaseName("ix_guild_storage_holds_guild");
            e.HasIndex(h => h.CharacterId).HasDatabaseName("ix_guild_storage_holds_character");
            e.HasOne<GuildRow>().WithMany().HasForeignKey(h => h.GuildId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<GuildStorageLogRow>(e =>
        {
            e.ToTable("guild_storage_log");
            e.HasKey(l => l.Id);
            e.Property(l => l.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(l => l.GuildId).HasColumnName("guild_id");
            e.Property(l => l.CharacterId).HasColumnName("character_id");
            e.Property(l => l.Move).HasColumnName("move").HasMaxLength(16);
            e.Property(l => l.ItemId).HasColumnName("item_id").HasMaxLength(128);
            e.Property(l => l.EntryId).HasColumnName("entry_id");
            e.Property(l => l.Quantity).HasColumnName("quantity");
            e.Property(l => l.Currency).HasColumnName("currency");
            e.Property(l => l.At).HasColumnName("at");
            e.HasIndex(l => new { l.GuildId, l.At }).HasDatabaseName("ix_guild_storage_log_guild_at");
            e.HasIndex(l => l.CharacterId).HasDatabaseName("ix_guild_storage_log_character");
            e.HasOne<GuildRow>().WithMany().HasForeignKey(l => l.GuildId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<PremiumBalanceRow>(e =>
        {
            e.ToTable("premium_balances", t => t.HasCheckConstraint("ck_premium_balances_amounts", "paid >= 0 AND earned >= 0"));
            e.HasKey(b => b.AccountId);
            e.Property(b => b.AccountId).HasColumnName("account_id").ValueGeneratedNever();
            e.Property(b => b.Paid).HasColumnName("paid");
            e.Property(b => b.Earned).HasColumnName("earned");
            e.Property(b => b.UpdatedAt).HasColumnName("updated_at");
        });
        model.Entity<PremiumLedgerRow>(e =>
        {
            e.ToTable("premium_ledger", t =>
            {
                t.HasCheckConstraint("ck_premium_ledger_kind", "kind IN ('grant', 'spend', 'revoke')");
                t.HasCheckConstraint("ck_premium_ledger_amounts",
                    "amount > 0 AND paid_part >= 0 AND earned_part >= 0 AND unrecovered >= 0 AND paid_part + earned_part + unrecovered = amount AND balance_after >= 0 AND (kind = 'revoke' OR unrecovered = 0)");
            });
            e.HasKey(l => l.Id);
            e.Property(l => l.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(l => l.AccountId).HasColumnName("account_id");
            e.Property(l => l.WorldId).HasColumnName("world_id").HasMaxLength(WorldIdLength);
            e.Property(l => l.Kind).HasColumnName("kind").HasMaxLength(16);
            e.Property(l => l.Reason).HasColumnName("reason").HasMaxLength(32);
            e.Property(l => l.RefId).HasColumnName("ref_id").HasMaxLength(Premium.PremiumChange.MaxRefIdLength);
            e.Property(l => l.Amount).HasColumnName("amount");
            e.Property(l => l.PaidPart).HasColumnName("paid_part");
            e.Property(l => l.EarnedPart).HasColumnName("earned_part");
            e.Property(l => l.Unrecovered).HasColumnName("unrecovered");
            e.Property(l => l.BalanceAfter).HasColumnName("balance_after");
            e.Property(l => l.EntryId).HasColumnName("entry_id").HasMaxLength(128);
            e.Property(l => l.StaffId).HasColumnName("staff_id").HasMaxLength(128);
            e.Property(l => l.AuditId).HasColumnName("audit_id");
            e.Property(l => l.At).HasColumnName("at");
            e.HasIndex(l => new { l.AccountId, l.Id }).HasDatabaseName("ix_premium_ledger_account");
            e.HasIndex(l => new { l.Reason, l.RefId }).IsUnique().HasFilter("reason <> 'purchase'").HasDatabaseName(PremiumRefIndex);
            e.HasIndex(l => new { l.AccountId, l.RefId }).IsUnique().HasFilter("reason = 'purchase'").HasDatabaseName(PremiumPurchaseIndex);
        });
        model.Entity<AccountStorageRow>(e =>
        {
            e.ToTable("account_storage", t => t.HasCheckConstraint("ck_account_storage_amounts", "quantity >= 0 AND currency >= 0"));
            e.HasKey(s => s.Id);
            e.Property(s => s.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(s => s.AccountId).HasColumnName("account_id");
            e.Property(s => s.WorldId).HasColumnName("world_id").HasMaxLength(WorldIdLength).HasDefaultValue(Game.Shared.Vocabulary.WorldIds.Main);   // rows from before T-819 are in main
            e.Property(s => s.EntryId).HasColumnName("entry_id");
            e.Property(s => s.ItemId).HasColumnName("item_id").HasMaxLength(128);
            e.Property(s => s.Quantity).HasColumnName("quantity");
            e.Property(s => s.Cards).HasColumnName("cards");
            e.Property(s => s.Refine).HasColumnName("refine");
            e.Property(s => s.Crafter).HasColumnName("crafter");
            e.Property(s => s.Currency).HasColumnName("currency");
            e.Property(s => s.HoldId).HasColumnName("hold_id");
            e.Property(s => s.HoldCharacterId).HasColumnName("hold_character_id");
            e.Property(s => s.HoldMove).HasColumnName("hold_move").HasMaxLength(16);
            e.Property(s => s.CreatedAt).HasColumnName("created_at");
            e.HasIndex(s => new { s.AccountId, s.WorldId }, "ix_account_storage_account");
            e.HasIndex(s => new { s.AccountId, s.WorldId }, AccountStorageHeadIndex).IsUnique().HasFilter("item_id IS NULL AND hold_id IS NULL");
            e.HasIndex(s => s.EntryId, "ux_account_storage_entry").IsUnique().HasFilter("entry_id IS NOT NULL");
            e.HasIndex(s => s.HoldId, "ix_account_storage_hold").HasFilter("hold_id IS NOT NULL");
            e.HasIndex(s => s.HoldCharacterId, "ix_account_storage_hold_character").HasFilter("hold_character_id IS NOT NULL");
            e.HasOne<AccountRow>().WithMany().HasForeignKey(s => s.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

/// <summary>For <c>dotnet ef migrations add</c> only: it needs the model, not a database, so there is no address or password here.</summary>
public sealed class GameDbDesignTimeFactory : IDesignTimeDbContextFactory<GameDb>
{
    /// <inheritdoc />
    public GameDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<GameDb>().UseNpgsql().Options);
}
