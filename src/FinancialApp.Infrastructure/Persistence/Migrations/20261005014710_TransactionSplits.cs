using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TransactionSplits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "transaction_splits",
                schema: "ledger",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_transaction_splits", x => x.id);
                    table.CheckConstraint("ck_transaction_splits_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_transaction_splits_categories_workspace_id_category_id",
                        columns: x => new { x.workspace_id, x.category_id },
                        principalSchema: "ledger",
                        principalTable: "categories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_transaction_splits_transactions_workspace_id_transaction_id",
                        columns: x => new { x.workspace_id, x.transaction_id },
                        principalSchema: "ledger",
                        principalTable: "transactions",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_transaction_splits_transaction_id_category_id",
                schema: "ledger",
                table: "transaction_splits",
                columns: new[] { "transaction_id", "category_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_transaction_splits_workspace_id",
                schema: "ledger",
                table: "transaction_splits",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_transaction_splits_workspace_id_category_id",
                schema: "ledger",
                table: "transaction_splits",
                columns: new[] { "workspace_id", "category_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transaction_splits_workspace_id_transaction_id",
                schema: "ledger",
                table: "transaction_splits",
                columns: new[] { "workspace_id", "transaction_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "transaction_splits",
                schema: "ledger");
        }
    }
}
