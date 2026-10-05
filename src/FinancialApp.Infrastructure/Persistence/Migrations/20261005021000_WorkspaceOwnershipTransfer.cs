using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WorkspaceOwnershipTransfer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ownership_transfer_requested_at",
                schema: "tenancy",
                table: "workspaces",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "pending_owner_member_id",
                schema: "tenancy",
                table: "workspaces",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_workspaces_ownership_transfer_pair",
                schema: "tenancy",
                table: "workspaces",
                sql: "(pending_owner_member_id IS NULL) = (ownership_transfer_requested_at IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_workspaces_ownership_transfer_pair",
                schema: "tenancy",
                table: "workspaces");

            migrationBuilder.DropColumn(
                name: "ownership_transfer_requested_at",
                schema: "tenancy",
                table: "workspaces");

            migrationBuilder.DropColumn(
                name: "pending_owner_member_id",
                schema: "tenancy",
                table: "workspaces");
        }
    }
}
