using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WorkspaceDeletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "deletion_requested_at",
                schema: "tenancy",
                table: "workspaces",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_workspaces_deletion_requested",
                schema: "tenancy",
                table: "workspaces",
                sql: "status <> 'PendingDeletion' OR deletion_requested_at IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_workspaces_deletion_requested",
                schema: "tenancy",
                table: "workspaces");

            migrationBuilder.DropColumn(
                name: "deletion_requested_at",
                schema: "tenancy",
                table: "workspaces");
        }
    }
}
