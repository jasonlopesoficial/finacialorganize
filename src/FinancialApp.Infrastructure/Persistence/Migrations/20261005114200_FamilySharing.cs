using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FamilySharing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "member_settlements",
                schema: "ledger",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_member_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_member_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    notes = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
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
                    table.PrimaryKey("pk_member_settlements", x => x.id);
                    table.CheckConstraint("ck_member_settlements_amount", "amount > 0");
                    table.CheckConstraint("ck_member_settlements_members", "from_member_id <> to_member_id");
                    table.ForeignKey(
                        name: "fk_member_settlements_workspace_member_workspace_id_from_membe",
                        columns: x => new { x.workspace_id, x.from_member_id },
                        principalSchema: "tenancy",
                        principalTable: "workspace_members",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_member_settlements_workspace_member_workspace_id_to_member_",
                        columns: x => new { x.workspace_id, x.to_member_id },
                        principalSchema: "tenancy",
                        principalTable: "workspace_members",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "transaction_shares",
                schema: "ledger",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                    member_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_transaction_shares", x => x.id);
                    table.CheckConstraint("ck_transaction_shares_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_transaction_shares_transactions_workspace_id_transaction_id",
                        columns: x => new { x.workspace_id, x.transaction_id },
                        principalSchema: "ledger",
                        principalTable: "transactions",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_transaction_shares_workspace_member_workspace_id_member_id",
                        columns: x => new { x.workspace_id, x.member_id },
                        principalSchema: "tenancy",
                        principalTable: "workspace_members",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_member_settlements_workspace_id",
                schema: "ledger",
                table: "member_settlements",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_member_settlements_workspace_id_date",
                schema: "ledger",
                table: "member_settlements",
                columns: new[] { "workspace_id", "date" },
                filter: "NOT is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_member_settlements_workspace_id_from_member_id",
                schema: "ledger",
                table: "member_settlements",
                columns: new[] { "workspace_id", "from_member_id" });

            migrationBuilder.CreateIndex(
                name: "ix_member_settlements_workspace_id_to_member_id",
                schema: "ledger",
                table: "member_settlements",
                columns: new[] { "workspace_id", "to_member_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transaction_shares_transaction_id_member_id",
                schema: "ledger",
                table: "transaction_shares",
                columns: new[] { "transaction_id", "member_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_transaction_shares_workspace_id",
                schema: "ledger",
                table: "transaction_shares",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_transaction_shares_workspace_id_member_id",
                schema: "ledger",
                table: "transaction_shares",
                columns: new[] { "workspace_id", "member_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transaction_shares_workspace_id_transaction_id",
                schema: "ledger",
                table: "transaction_shares",
                columns: new[] { "workspace_id", "transaction_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "member_settlements",
                schema: "ledger");

            migrationBuilder.DropTable(
                name: "transaction_shares",
                schema: "ledger");
        }
    }
}
