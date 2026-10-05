using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DebtPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "debt_plans",
                schema: "debts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    strategy = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    monthly_budget = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    start_month = table.Column<DateOnly>(type: "date", nullable: false),
                    debt_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    custom_order = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    lump_sum_month = table.Column<DateOnly>(type: "date", nullable: true),
                    lump_sum_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    summary = table.Column<string>(type: "jsonb", nullable: false),
                    engine_version = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    calculated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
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
                    table.PrimaryKey("pk_debt_plans", x => x.id);
                    table.UniqueConstraint("ak_debt_plans_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_debt_plans_budget", "monthly_budget > 0");
                    table.CheckConstraint("ck_debt_plans_lump_sum", "lump_sum_amount IS NULL OR lump_sum_amount > 0");
                    table.CheckConstraint("ck_debt_plans_strategy", "strategy IN ('Avalanche','Snowball','CashFlowRelease','Custom')");
                    table.ForeignKey(
                        name: "fk_debt_plans_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ux_debt_plans_active",
                schema: "debts",
                table: "debt_plans",
                column: "workspace_id",
                unique: true,
                filter: "is_active AND NOT is_deleted");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "debt_plans",
                schema: "debts");
        }
    }
}
