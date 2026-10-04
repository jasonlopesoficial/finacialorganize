using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Goals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "goals",
                schema: "planning",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    target_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    target_date = table.Column<DateOnly>(type: "date", nullable: true),
                    initial_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    planned_monthly_contribution = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    linked_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    achieved_on = table.Column<DateOnly>(type: "date", nullable: true),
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
                    table.PrimaryKey("pk_goals", x => x.id);
                    table.UniqueConstraint("ak_goals_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_goals_initial", "initial_amount >= 0");
                    table.CheckConstraint("ck_goals_planned", "planned_monthly_contribution IS NULL OR planned_monthly_contribution > 0");
                    table.CheckConstraint("ck_goals_status", "status IN ('Active','Paused','Achieved','Canceled')");
                    table.CheckConstraint("ck_goals_target", "target_amount > 0");
                    table.CheckConstraint("ck_goals_type", "type IN ('EmergencyFund','Travel','Vehicle','Home','Education','Wedding','Retirement','Other')");
                    table.ForeignKey(
                        name: "fk_goals_accounts_workspace_id_linked_account_id",
                        columns: x => new { x.workspace_id, x.linked_account_id },
                        principalSchema: "ledger",
                        principalTable: "accounts",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_goals_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "goal_contributions",
                schema: "planning",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    goal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    notes = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_goal_contributions", x => x.id);
                    table.CheckConstraint("ck_goal_contributions_amount", "amount > 0");
                    table.CheckConstraint("ck_goal_contributions_kind", "kind IN ('Deposit','Withdrawal')");
                    table.ForeignKey(
                        name: "fk_goal_contributions_goals_workspace_id_goal_id",
                        columns: x => new { x.workspace_id, x.goal_id },
                        principalSchema: "planning",
                        principalTable: "goals",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_goal_contributions_workspace_id",
                schema: "planning",
                table: "goal_contributions",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_goal_contributions_workspace_id_goal_id",
                schema: "planning",
                table: "goal_contributions",
                columns: new[] { "workspace_id", "goal_id" });

            migrationBuilder.CreateIndex(
                name: "ix_goals_workspace_id_linked_account_id",
                schema: "planning",
                table: "goals",
                columns: new[] { "workspace_id", "linked_account_id" });

            migrationBuilder.CreateIndex(
                name: "ix_goals_workspace_id_status",
                schema: "planning",
                table: "goals",
                columns: new[] { "workspace_id", "status" },
                filter: "NOT is_deleted");

            migrationBuilder.CreateIndex(
                name: "ux_goals_active_emergency_fund",
                schema: "planning",
                table: "goals",
                column: "workspace_id",
                unique: true,
                filter: "type = 'EmergencyFund' AND status = 'Active' AND NOT is_deleted");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "goal_contributions",
                schema: "planning");

            migrationBuilder.DropTable(
                name: "goals",
                schema: "planning");
        }
    }
}
