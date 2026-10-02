using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Accounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "ledger");

            migrationBuilder.CreateTable(
                name: "accounts",
                schema: "ledger",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    initial_balance_date = table.Column<DateOnly>(type: "date", nullable: false),
                    include_in_total = table.Column<bool>(type: "boolean", nullable: false),
                    color = table.Column<string>(type: "character(7)", fixedLength: true, maxLength: 7, nullable: false),
                    icon = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    initial_balance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    initial_balance_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_accounts", x => x.id);
                    table.UniqueConstraint("ak_accounts_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_accounts_color", "color ~ '^#[0-9A-F]{6}$'");
                    table.CheckConstraint("ck_accounts_currency", "initial_balance_currency = 'BRL'");
                    table.CheckConstraint("ck_accounts_name_length", "char_length(name) >= 1");
                    table.CheckConstraint("ck_accounts_status", "status IN ('Active','Archived')");
                    table.CheckConstraint("ck_accounts_type", "type IN ('Checking','Savings','Wallet','Digital','Investment','Cash','Other')");
                    table.ForeignKey(
                        name: "fk_accounts_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_accounts_workspace_id",
                schema: "ledger",
                table: "accounts",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_accounts_workspace_id_status_sort_order",
                schema: "ledger",
                table: "accounts",
                columns: new[] { "workspace_id", "status", "sort_order" });

            // BR-ACC-002: nome único por workspace sem diferenciar maiúsculas, ignorando contas excluídas.
            // Índice de expressão (fora do modelo do EF), mantido manualmente aqui.
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ux_accounts_workspace_name ON ledger.accounts (workspace_id, lower(name)) WHERE NOT is_deleted;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ledger.ux_accounts_workspace_name;");

            migrationBuilder.DropTable(
                name: "accounts",
                schema: "ledger");
        }
    }
}
