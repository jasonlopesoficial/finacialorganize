using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DiagnosisHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_financial_snapshots_workspace_id_snapshot_date_kind",
                schema: "wealth",
                table: "financial_snapshots");

            migrationBuilder.CreateIndex(
                name: "ix_financial_snapshots_workspace_id_created_at",
                schema: "wealth",
                table: "financial_snapshots",
                columns: new[] { "workspace_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_financial_snapshots_workspace_id_created_at",
                schema: "wealth",
                table: "financial_snapshots");

            migrationBuilder.CreateIndex(
                name: "ix_financial_snapshots_workspace_id_snapshot_date_kind",
                schema: "wealth",
                table: "financial_snapshots",
                columns: new[] { "workspace_id", "snapshot_date", "kind" },
                unique: true);
        }
    }
}
