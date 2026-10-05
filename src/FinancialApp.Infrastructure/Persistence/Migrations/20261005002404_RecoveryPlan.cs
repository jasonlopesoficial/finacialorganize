using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RecoveryPlan : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "recovery_mode_hidden",
                schema: "planning",
                table: "onboarding_checklists",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<short>(
                name: "recovery_step",
                schema: "wealth",
                table: "financial_snapshots",
                type: "smallint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "recovery_mode_hidden",
                schema: "planning",
                table: "onboarding_checklists");

            migrationBuilder.DropColumn(
                name: "recovery_step",
                schema: "wealth",
                table: "financial_snapshots");
        }
    }
}
