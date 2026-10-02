using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Categories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "categories",
                schema: "ledger",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    expense_class = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    system_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    is_system = table.Column<bool>(type: "boolean", nullable: false),
                    icon = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    color = table.Column<string>(type: "character(7)", fixedLength: true, maxLength: 7, nullable: false),
                    archived = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_categories", x => x.id);
                    table.UniqueConstraint("ak_categories_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_categories_color", "color ~ '^#[0-9A-F]{6}$'");
                    table.CheckConstraint("ck_categories_expense_class", "(kind = 'Expense') = (expense_class IS NOT NULL)");
                    table.CheckConstraint("ck_categories_expense_class_values", "expense_class IS NULL OR expense_class IN ('Essential','Discretionary','DebtService','SavingsInvestment','Other')");
                    table.CheckConstraint("ck_categories_kind", "kind IN ('Income','Expense')");
                    table.CheckConstraint("ck_categories_not_own_parent", "parent_id IS NULL OR parent_id <> id");
                    table.ForeignKey(
                        name: "fk_categories_categories_workspace_id_parent_id",
                        columns: x => new { x.workspace_id, x.parent_id },
                        principalSchema: "ledger",
                        principalTable: "categories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_categories_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_categories_workspace_id",
                schema: "ledger",
                table: "categories",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_categories_workspace_id_kind_archived",
                schema: "ledger",
                table: "categories",
                columns: new[] { "workspace_id", "kind", "archived" });

            migrationBuilder.CreateIndex(
                name: "ix_categories_workspace_id_parent_id",
                schema: "ledger",
                table: "categories",
                columns: new[] { "workspace_id", "parent_id" });

            migrationBuilder.CreateIndex(
                name: "ix_categories_workspace_id_system_key",
                schema: "ledger",
                table: "categories",
                columns: new[] { "workspace_id", "system_key" },
                unique: true,
                filter: "system_key IS NOT NULL");

            // BR-CAT-005: nome único por (workspace, mãe, tipo) sem diferenciar maiúsculas, entre não arquivadas.
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ux_categories_workspace_parent_kind_name ON ledger.categories " +
                "(workspace_id, coalesce(parent_id, '00000000-0000-0000-0000-000000000000'::uuid), kind, lower(name)) WHERE NOT archived;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ledger.ux_categories_workspace_parent_kind_name;");

            migrationBuilder.DropTable(
                name: "categories",
                schema: "ledger");
        }
    }
}
