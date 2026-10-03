using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OnboardingAndDiagnosis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "wealth");

            migrationBuilder.CreateTable(
                name: "financial_snapshots",
                schema: "wealth",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    snapshot_date = table.Column<DateOnly>(type: "date", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    cash_balance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    monthly_income = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    monthly_expenses = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    debt_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    metrics = table.Column<string>(type: "jsonb", nullable: false),
                    engine_version = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_financial_snapshots", x => x.id);
                    table.CheckConstraint("ck_financial_snapshots_kind", "kind IN ('Onboarding','Manual')");
                    table.ForeignKey(
                        name: "fk_financial_snapshots_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "onboarding_profiles",
                schema: "tenancy",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    current_step = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    declared_monthly_income = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    income_type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    usual_income_day = table.Column<short>(type: "smallint", nullable: true),
                    income_recurring_transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    dependents_count = table.Column<short>(type: "smallint", nullable: true),
                    declared_essential_expenses = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    declared_card_monthly_bill = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    declared_emergency_fund = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    version = table.Column<short>(type: "smallint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    completed_steps = table.Column<List<string>>(type: "text[]", nullable: false),
                    goals = table.Column<List<string>>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_onboarding_profiles", x => x.id);
                    table.CheckConstraint("ck_onboarding_dependents", "dependents_count IS NULL OR dependents_count >= 0");
                    table.CheckConstraint("ck_onboarding_income", "declared_monthly_income IS NULL OR declared_monthly_income >= 0");
                    table.CheckConstraint("ck_onboarding_income_day", "usual_income_day IS NULL OR usual_income_day BETWEEN 1 AND 31");
                    table.ForeignKey(
                        name: "fk_onboarding_profiles_recurring_transaction_workspace_id_inco",
                        columns: x => new { x.workspace_id, x.income_recurring_transaction_id },
                        principalSchema: "planning",
                        principalTable: "recurring_transactions",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_onboarding_profiles_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_financial_snapshots_workspace_id",
                schema: "wealth",
                table: "financial_snapshots",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_financial_snapshots_workspace_id_snapshot_date_kind",
                schema: "wealth",
                table: "financial_snapshots",
                columns: new[] { "workspace_id", "snapshot_date", "kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_onboarding_profiles_workspace_id",
                schema: "tenancy",
                table: "onboarding_profiles",
                column: "workspace_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_onboarding_profiles_workspace_id_income_recurring_transacti",
                schema: "tenancy",
                table: "onboarding_profiles",
                columns: new[] { "workspace_id", "income_recurring_transaction_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "financial_snapshots",
                schema: "wealth");

            migrationBuilder.DropTable(
                name: "onboarding_profiles",
                schema: "tenancy");
        }
    }
}
