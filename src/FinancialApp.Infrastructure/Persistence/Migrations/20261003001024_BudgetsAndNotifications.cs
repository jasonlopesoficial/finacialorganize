using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BudgetsAndNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "notifications");

            migrationBuilder.CreateTable(
                name: "budgets",
                schema: "planning",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_budgets", x => x.id);
                    table.UniqueConstraint("ak_budgets_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_budgets_month", "extract(day from month) = 1");
                    table.ForeignKey(
                        name: "fk_budgets_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                schema: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: true),
                    type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    severity = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    body = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    link = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    dedup_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notifications", x => x.id);
                    table.CheckConstraint("ck_notifications_severity", "severity IN ('Info','Low','Medium','High')");
                    table.ForeignKey(
                        name: "fk_notifications_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_notifications_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "budget_items",
                schema: "planning",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    budget_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    planned_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_budget_items", x => x.id);
                    table.UniqueConstraint("ak_budget_item_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_budget_items_planned", "planned_amount > 0");
                    table.ForeignKey(
                        name: "fk_budget_items_budgets_workspace_id_budget_id",
                        columns: x => new { x.workspace_id, x.budget_id },
                        principalSchema: "planning",
                        principalTable: "budgets",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_budget_items_category_workspace_id_category_id",
                        columns: x => new { x.workspace_id, x.category_id },
                        principalSchema: "ledger",
                        principalTable: "categories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "budget_alerts",
                schema: "planning",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    budget_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    threshold = table.Column<short>(type: "smallint", nullable: false),
                    notified = table.Column<bool>(type: "boolean", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    actual_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_budget_alerts", x => x.id);
                    table.CheckConstraint("ck_budget_alerts_threshold", "threshold IN (70,80,90,100)");
                    table.ForeignKey(
                        name: "fk_budget_alerts_budget_item_workspace_id_budget_item_id",
                        columns: x => new { x.workspace_id, x.budget_item_id },
                        principalSchema: "planning",
                        principalTable: "budget_items",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_budget_alerts_budget_item_id_threshold",
                schema: "planning",
                table: "budget_alerts",
                columns: new[] { "budget_item_id", "threshold" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_budget_alerts_workspace_id",
                schema: "planning",
                table: "budget_alerts",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_budget_alerts_workspace_id_budget_item_id",
                schema: "planning",
                table: "budget_alerts",
                columns: new[] { "workspace_id", "budget_item_id" });

            migrationBuilder.CreateIndex(
                name: "ix_budget_items_budget_id_category_id",
                schema: "planning",
                table: "budget_items",
                columns: new[] { "budget_id", "category_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_budget_items_workspace_id",
                schema: "planning",
                table: "budget_items",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_budget_items_workspace_id_budget_id",
                schema: "planning",
                table: "budget_items",
                columns: new[] { "workspace_id", "budget_id" });

            migrationBuilder.CreateIndex(
                name: "ix_budget_items_workspace_id_category_id",
                schema: "planning",
                table: "budget_items",
                columns: new[] { "workspace_id", "category_id" });

            migrationBuilder.CreateIndex(
                name: "ix_budgets_workspace_id",
                schema: "planning",
                table: "budgets",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_budgets_workspace_id_month",
                schema: "planning",
                table: "budgets",
                columns: new[] { "workspace_id", "month" },
                unique: true,
                filter: "NOT is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_notifications_user_id_dedup_key",
                schema: "notifications",
                table: "notifications",
                columns: new[] { "user_id", "dedup_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_notifications_user_id_read_at_created_at",
                schema: "notifications",
                table: "notifications",
                columns: new[] { "user_id", "read_at", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_workspace_id",
                schema: "notifications",
                table: "notifications",
                column: "workspace_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "budget_alerts",
                schema: "planning");

            migrationBuilder.DropTable(
                name: "notifications",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "budget_items",
                schema: "planning");

            migrationBuilder.DropTable(
                name: "budgets",
                schema: "planning");
        }
    }
}
