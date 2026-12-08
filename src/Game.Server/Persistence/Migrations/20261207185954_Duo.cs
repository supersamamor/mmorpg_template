using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Game.Server.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Duo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "duo_bonds",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    world_id = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    character_a = table.Column<Guid>(type: "uuid", nullable: false),
                    character_b = table.Column<Guid>(type: "uuid", nullable: false),
                    affinity = table.Column<long>(type: "bigint", nullable: false),
                    day = table.Column<long>(type: "bigint", nullable: false),
                    day_points = table.Column<int>(type: "integer", nullable: false),
                    check_in_day = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_duo_bonds", x => x.id);
                    table.CheckConstraint("ck_duo_bonds_sides", "character_a <> character_b AND affinity >= 0 AND day_points >= 0");
                    table.ForeignKey(
                        name: "FK_duo_bonds_characters_character_a",
                        column: x => x.character_a,
                        principalTable: "characters",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_duo_bonds_characters_character_b",
                        column: x => x.character_b,
                        principalTable: "characters",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "duo_profiles",
                columns: table => new
                {
                    character_id = table.Column<Guid>(type: "uuid", nullable: false),
                    playstyle = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    shift = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    voice = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    tags = table.Column<string[]>(type: "text[]", nullable: false),
                    looking = table.Column<bool>(type: "boolean", nullable: false),
                    unbonded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_duo_profiles", x => x.character_id);
                    table.ForeignKey(
                        name: "FK_duo_profiles_characters_character_id",
                        column: x => x.character_id,
                        principalTable: "characters",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ux_duo_bonds_character_a",
                table: "duo_bonds",
                column: "character_a",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_duo_bonds_character_b",
                table: "duo_bonds",
                column: "character_b",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "duo_bonds");

            migrationBuilder.DropTable(
                name: "duo_profiles");
        }
    }
}
