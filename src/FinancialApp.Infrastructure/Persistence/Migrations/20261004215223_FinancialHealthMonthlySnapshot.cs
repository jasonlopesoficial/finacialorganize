using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FinancialHealthMonthlySnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_financial_snapshots_kind",
                schema: "wealth",
                table: "financial_snapshots");

            migrationBuilder.CreateIndex(
                name: "ux_financial_snapshots_monthly",
                schema: "wealth",
                table: "financial_snapshots",
                columns: new[] { "workspace_id", "snapshot_date" },
                unique: true,
                filter: "kind = 'Monthly'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_financial_snapshots_kind",
                schema: "wealth",
                table: "financial_snapshots",
                sql: "kind IN ('Onboarding','Manual','Monthly')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_financial_snapshots_monthly",
                schema: "wealth",
                table: "financial_snapshots");

            migrationBuilder.DropCheckConstraint(
                name: "ck_financial_snapshots_kind",
                schema: "wealth",
                table: "financial_snapshots");

            migrationBuilder.AddCheckConstraint(
                name: "ck_financial_snapshots_kind",
                schema: "wealth",
                table: "financial_snapshots",
                sql: "kind IN ('Onboarding','Manual')");
        }
    }
}
