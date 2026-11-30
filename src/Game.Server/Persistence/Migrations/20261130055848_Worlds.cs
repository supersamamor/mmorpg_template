using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Game.Server.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Worlds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // T-819 (ADR-004): characters, guilds and personal storage get the world they belong to. The column's default puts every existing row in world "main", the world of a process
            // started without --world-id, so a single-world deployment keeps every character, name, guild and storage. Names and guild names become unique per world; slots count per
            // account per world; a storage's head row is one per account per world (ADR-002 row 601). New: the world list and each account's presence across worlds.
            migrationBuilder.DropIndex(
                name: "ux_guilds_name_key",
                table: "guilds");

            migrationBuilder.DropIndex(
                name: "ux_characters_account_slot",
                table: "characters");

            migrationBuilder.DropIndex(
                name: "ux_characters_name_key",
                table: "characters");

            migrationBuilder.DropIndex(
                name: "ix_account_storage_account",
                table: "account_storage");

            migrationBuilder.DropIndex(
                name: "ux_account_storage_head",
                table: "account_storage");

            migrationBuilder.AddColumn<string>(
                name: "world_id",
                table: "guilds",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "main");

            migrationBuilder.AddColumn<string>(
                name: "world_id",
                table: "characters",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "main");

            migrationBuilder.AddColumn<string>(
                name: "world_id",
                table: "account_storage",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "main");

            migrationBuilder.CreateTable(
                name: "account_presence",
                columns: table => new
                {
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    world_id = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    since = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_account_presence", x => x.account_id);
                    table.ForeignKey(
                        name: "FK_account_presence_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "worlds",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    name = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    public_address = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    players = table.Column<int>(type: "integer", nullable: false),
                    player_limit = table.Column<int>(type: "integer", nullable: false),
                    open_for_logins = table.Column<bool>(type: "boolean", nullable: false),
                    open_for_characters = table.Column<bool>(type: "boolean", nullable: false),
                    instance = table.Column<Guid>(type: "uuid", nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    seen_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    stopped_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_worlds", x => x.id);
                    table.CheckConstraint("ck_worlds_counts", "players >= 0 AND player_limit >= 0");
                });

            migrationBuilder.CreateIndex(
                name: "ux_guilds_world_name_key",
                table: "guilds",
                columns: new[] { "world_id", "name_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_characters_account_world_slot",
                table: "characters",
                columns: new[] { "account_id", "world_id", "slot" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_characters_world_name_key",
                table: "characters",
                columns: new[] { "world_id", "name_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_account_storage_account",
                table: "account_storage",
                columns: new[] { "account_id", "world_id" });

            migrationBuilder.CreateIndex(
                name: "ux_account_storage_head",
                table: "account_storage",
                columns: new[] { "account_id", "world_id" },
                unique: true,
                filter: "item_id IS NULL AND hold_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_account_presence_world",
                table: "account_presence",
                column: "world_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "account_presence");

            migrationBuilder.DropTable(
                name: "worlds");

            migrationBuilder.DropIndex(
                name: "ux_guilds_world_name_key",
                table: "guilds");

            migrationBuilder.DropIndex(
                name: "ux_characters_account_world_slot",
                table: "characters");

            migrationBuilder.DropIndex(
                name: "ux_characters_world_name_key",
                table: "characters");

            migrationBuilder.DropIndex(
                name: "ix_account_storage_account",
                table: "account_storage");

            migrationBuilder.DropIndex(
                name: "ux_account_storage_head",
                table: "account_storage");

            migrationBuilder.DropColumn(
                name: "world_id",
                table: "guilds");

            migrationBuilder.DropColumn(
                name: "world_id",
                table: "characters");

            migrationBuilder.DropColumn(
                name: "world_id",
                table: "account_storage");

            migrationBuilder.CreateIndex(
                name: "ux_guilds_name_key",
                table: "guilds",
                column: "name_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_characters_account_slot",
                table: "characters",
                columns: new[] { "account_id", "slot" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_characters_name_key",
                table: "characters",
                column: "name_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_account_storage_account",
                table: "account_storage",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ux_account_storage_head",
                table: "account_storage",
                column: "account_id",
                unique: true,
                filter: "item_id IS NULL AND hold_id IS NULL");
        }
    }
}
