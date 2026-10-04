using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Wealth : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "manual_essential_monthly",
                schema: "planning",
                table: "goals",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<short>(
                name: "reserve_months",
                schema: "planning",
                table: "goals",
                type: "smallint",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "net_worth",
                schema: "wealth",
                table: "financial_snapshots",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "total_assets",
                schema: "wealth",
                table: "financial_snapshots",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "total_liabilities",
                schema: "wealth",
                table: "financial_snapshots",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_emergency_reserve",
                schema: "ledger",
                table: "accounts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "assets",
                schema: "wealth",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    current_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    valuation_date = table.Column<DateOnly>(type: "date", nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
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
                    table.PrimaryKey("pk_assets", x => x.id);
                    table.UniqueConstraint("ak_assets_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_assets_status", "status IN ('Active','Sold','Archived')");
                    table.CheckConstraint("ck_assets_type", "type IN ('Investment','RealEstate','Vehicle','Cash','Other')");
                    table.CheckConstraint("ck_assets_value", "current_value >= 0");
                    table.ForeignKey(
                        name: "fk_assets_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "liabilities",
                schema: "wealth",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    current_balance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    reference_date = table.Column<DateOnly>(type: "date", nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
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
                    table.PrimaryKey("pk_liabilities", x => x.id);
                    table.UniqueConstraint("ak_liabilities_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_liabilities_balance", "current_balance >= 0");
                    table.CheckConstraint("ck_liabilities_status", "status IN ('Active','Sold','Archived')");
                    table.ForeignKey(
                        name: "fk_liabilities_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "asset_valuations",
                schema: "wealth",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    valuation_date = table.Column<DateOnly>(type: "date", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_valuations", x => x.id);
                    table.CheckConstraint("ck_asset_valuations_value", "value >= 0");
                    table.ForeignKey(
                        name: "fk_asset_valuations_assets_workspace_id_asset_id",
                        columns: x => new { x.workspace_id, x.asset_id },
                        principalSchema: "wealth",
                        principalTable: "assets",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_goals_manual_essential",
                schema: "planning",
                table: "goals",
                sql: "manual_essential_monthly IS NULL OR manual_essential_monthly > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_goals_reserve_months",
                schema: "planning",
                table: "goals",
                sql: "reserve_months IS NULL OR (type = 'EmergencyFund' AND reserve_months IN (3, 6, 9, 12))");

            migrationBuilder.CreateIndex(
                name: "ix_asset_valuations_asset_id_valuation_date",
                schema: "wealth",
                table: "asset_valuations",
                columns: new[] { "asset_id", "valuation_date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_asset_valuations_workspace_id",
                schema: "wealth",
                table: "asset_valuations",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_valuations_workspace_id_asset_id",
                schema: "wealth",
                table: "asset_valuations",
                columns: new[] { "workspace_id", "asset_id" });

            migrationBuilder.CreateIndex(
                name: "ix_assets_workspace_id",
                schema: "wealth",
                table: "assets",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_assets_workspace_id_status",
                schema: "wealth",
                table: "assets",
                columns: new[] { "workspace_id", "status" },
                filter: "NOT is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_liabilities_workspace_id",
                schema: "wealth",
                table: "liabilities",
                column: "workspace_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "asset_valuations",
                schema: "wealth");

            migrationBuilder.DropTable(
                name: "liabilities",
                schema: "wealth");

            migrationBuilder.DropTable(
                name: "assets",
                schema: "wealth");

            migrationBuilder.DropCheckConstraint(
                name: "ck_goals_manual_essential",
                schema: "planning",
                table: "goals");

            migrationBuilder.DropCheckConstraint(
                name: "ck_goals_reserve_months",
                schema: "planning",
                table: "goals");

            migrationBuilder.DropColumn(
                name: "manual_essential_monthly",
                schema: "planning",
                table: "goals");

            migrationBuilder.DropColumn(
                name: "reserve_months",
                schema: "planning",
                table: "goals");

            migrationBuilder.DropColumn(
                name: "net_worth",
                schema: "wealth",
                table: "financial_snapshots");

            migrationBuilder.DropColumn(
                name: "total_assets",
                schema: "wealth",
                table: "financial_snapshots");

            migrationBuilder.DropColumn(
                name: "total_liabilities",
                schema: "wealth",
                table: "financial_snapshots");

            migrationBuilder.DropColumn(
                name: "is_emergency_reserve",
                schema: "ledger",
                table: "accounts");
        }
    }
}
