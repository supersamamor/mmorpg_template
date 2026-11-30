using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Game.Server.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccountStorage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "account_storage",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entry_id = table.Column<long>(type: "bigint", nullable: true),
                    item_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    cards = table.Column<string[]>(type: "text[]", nullable: false),
                    refine = table.Column<int>(type: "integer", nullable: false),
                    currency = table.Column<long>(type: "bigint", nullable: false),
                    hold_id = table.Column<Guid>(type: "uuid", nullable: true),
                    hold_character_id = table.Column<Guid>(type: "uuid", nullable: true),
                    hold_move = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_account_storage", x => x.id);
                    table.CheckConstraint("ck_account_storage_amounts", "quantity >= 0 AND currency >= 0");
                    table.ForeignKey(
                        name: "FK_account_storage_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_account_storage_account",
                table: "account_storage",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_account_storage_hold",
                table: "account_storage",
                column: "hold_id",
                filter: "hold_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_account_storage_hold_character",
                table: "account_storage",
                column: "hold_character_id",
                filter: "hold_character_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_account_storage_entry",
                table: "account_storage",
                column: "entry_id",
                unique: true,
                filter: "entry_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_account_storage_head",
                table: "account_storage",
                column: "account_id",
                unique: true,
                filter: "item_id IS NULL AND hold_id IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "account_storage");
        }
    }
}
