using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Game.Server.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AdminAuditWorld : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // T-821 (ADR-004 point 9): each audit row records the world whose admin API ran the command. Rows from before are world "main", the only world there was. Adding a column with a
            // constant default is DDL that rewrites no row, so the append-only triggers (admin_audit_no_change, admin_audit_no_truncate) stay as they are and still refuse UPDATE, DELETE
            // and TRUNCATE; nothing here touches them.
            migrationBuilder.AddColumn<string>(
                name: "world_id",
                table: "admin_audit",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "main");

            migrationBuilder.CreateIndex(
                name: "ix_admin_audit_world",
                table: "admin_audit",
                columns: new[] { "world_id", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_admin_audit_world",
                table: "admin_audit");

            migrationBuilder.DropColumn(
                name: "world_id",
                table: "admin_audit");
        }
    }
}
