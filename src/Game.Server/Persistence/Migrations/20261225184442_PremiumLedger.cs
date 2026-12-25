using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Game.Server.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PremiumLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "premium_balances",
                columns: table => new
                {
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    paid = table.Column<long>(type: "bigint", nullable: false),
                    earned = table.Column<long>(type: "bigint", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_premium_balances", x => x.account_id);
                    table.CheckConstraint("ck_premium_balances_amounts", "paid >= 0 AND earned >= 0");
                });

            migrationBuilder.CreateTable(
                name: "premium_ledger",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    world_id = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ref_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    paid_part = table.Column<long>(type: "bigint", nullable: false),
                    earned_part = table.Column<long>(type: "bigint", nullable: false),
                    unrecovered = table.Column<long>(type: "bigint", nullable: false),
                    balance_after = table.Column<long>(type: "bigint", nullable: false),
                    entry_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    staff_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    audit_id = table.Column<long>(type: "bigint", nullable: true),
                    at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_premium_ledger", x => x.id);
                    table.CheckConstraint("ck_premium_ledger_amounts", "amount > 0 AND paid_part >= 0 AND earned_part >= 0 AND unrecovered >= 0 AND paid_part + earned_part + unrecovered = amount AND balance_after >= 0 AND (kind = 'revoke' OR unrecovered = 0)");
                    table.CheckConstraint("ck_premium_ledger_kind", "kind IN ('grant', 'spend', 'revoke')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_premium_ledger_account",
                table: "premium_ledger",
                columns: new[] { "account_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ux_premium_ledger_purchase",
                table: "premium_ledger",
                columns: new[] { "account_id", "ref_id" },
                unique: true,
                filter: "reason = 'purchase'");

            migrationBuilder.CreateIndex(
                name: "ux_premium_ledger_ref",
                table: "premium_ledger",
                columns: new[] { "reason", "ref_id" },
                unique: true,
                filter: "reason <> 'purchase'");

            // Append-only (T-1053, ADR-008 R13), as admin_audit is: no UPDATE, DELETE or TRUNCATE of a ledger row, whoever asks. A correction is a new row.
            migrationBuilder.Sql(@"
CREATE FUNCTION premium_ledger_append_only() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'premium_ledger is append-only: % refused', TG_OP USING ERRCODE = 'insufficient_privilege';
END
$$;
CREATE TRIGGER premium_ledger_no_change BEFORE UPDATE OR DELETE ON premium_ledger FOR EACH ROW EXECUTE FUNCTION premium_ledger_append_only();
CREATE TRIGGER premium_ledger_no_truncate BEFORE TRUNCATE ON premium_ledger FOR EACH STATEMENT EXECUTE FUNCTION premium_ledger_append_only();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER premium_ledger_no_truncate ON premium_ledger; DROP TRIGGER premium_ledger_no_change ON premium_ledger; DROP FUNCTION premium_ledger_append_only();");

            migrationBuilder.DropTable(
                name: "premium_balances");

            migrationBuilder.DropTable(
                name: "premium_ledger");
        }
    }
}
