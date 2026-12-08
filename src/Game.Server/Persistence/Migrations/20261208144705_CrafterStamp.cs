using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Game.Server.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CrafterStamp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "crafter",
                table: "guild_storage_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "crafter",
                table: "guild_storage_holds",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "crafter",
                table: "character_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "crafter",
                table: "account_storage",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_guild_storage_items_crafter",
                table: "guild_storage_items",
                column: "crafter",
                filter: "crafter IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_character_items_crafter",
                table: "character_items",
                column: "crafter",
                filter: "crafter IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_guild_storage_items_crafter",
                table: "guild_storage_items");

            migrationBuilder.DropIndex(
                name: "ix_character_items_crafter",
                table: "character_items");

            migrationBuilder.DropColumn(
                name: "crafter",
                table: "guild_storage_items");

            migrationBuilder.DropColumn(
                name: "crafter",
                table: "guild_storage_holds");

            migrationBuilder.DropColumn(
                name: "crafter",
                table: "character_items");

            migrationBuilder.DropColumn(
                name: "crafter",
                table: "account_storage");
        }
    }
}
