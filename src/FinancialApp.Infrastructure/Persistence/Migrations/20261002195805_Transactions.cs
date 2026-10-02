using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Transactions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "ak_workspace_member_workspace_id_id",
                schema: "tenancy",
                table: "workspace_members",
                columns: new[] { "workspace_id", "id" });

            migrationBuilder.CreateTable(
                name: "tags",
                schema: "ledger",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name_normalized = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tags", x => x.id);
                    table.UniqueConstraint("ak_tags_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.ForeignKey(
                        name: "fk_tags_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "transactions",
                schema: "ledger",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description_normalized = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: true),
                    competence_date = table.Column<DateOnly>(type: "date", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    transfer_group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    transfer_direction = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    responsible_member_id = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_transactions", x => x.id);
                    table.UniqueConstraint("ak_transactions_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_transactions_amount_positive", "amount > 0");
                    table.CheckConstraint("ck_transactions_currency", "currency = 'BRL'");
                    table.CheckConstraint("ck_transactions_description", "char_length(description) >= 1");
                    table.CheckConstraint("ck_transactions_shape", "(type IN ('Income','Expense','Refund') AND account_id IS NOT NULL AND transfer_group_id IS NULL AND transfer_direction IS NULL) OR (type = 'Transfer' AND account_id IS NOT NULL AND category_id IS NULL AND transfer_group_id IS NOT NULL AND transfer_direction IN ('Out','In')) OR (type = 'CardPayment')");
                    table.CheckConstraint("ck_transactions_source", "source IN ('Manual','Recurring','Installment','Import','OpenFinance','System')");
                    table.CheckConstraint("ck_transactions_status", "status IN ('Pending','Paid','Canceled')");
                    table.CheckConstraint("ck_transactions_type", "type IN ('Income','Expense','Transfer','CardPayment','Refund')");
                    table.ForeignKey(
                        name: "fk_transactions_accounts_workspace_id_account_id",
                        columns: x => new { x.workspace_id, x.account_id },
                        principalSchema: "ledger",
                        principalTable: "accounts",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_transactions_categories_workspace_id_category_id",
                        columns: x => new { x.workspace_id, x.category_id },
                        principalSchema: "ledger",
                        principalTable: "categories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_transactions_workspace_member_workspace_id_responsible_memb",
                        columns: x => new { x.workspace_id, x.responsible_member_id },
                        principalSchema: "tenancy",
                        principalTable: "workspace_members",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_transactions_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "transaction_tags",
                schema: "ledger",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tag_id = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_transaction_tags", x => x.id);
                    table.ForeignKey(
                        name: "fk_transaction_tags_tags_workspace_id_tag_id",
                        columns: x => new { x.workspace_id, x.tag_id },
                        principalSchema: "ledger",
                        principalTable: "tags",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_transaction_tags_transactions_workspace_id_transaction_id",
                        columns: x => new { x.workspace_id, x.transaction_id },
                        principalSchema: "ledger",
                        principalTable: "transactions",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_tags_workspace_id",
                schema: "ledger",
                table: "tags",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_tags_workspace_id_name_normalized",
                schema: "ledger",
                table: "tags",
                columns: new[] { "workspace_id", "name_normalized" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_transaction_tags_transaction_id_tag_id",
                schema: "ledger",
                table: "transaction_tags",
                columns: new[] { "transaction_id", "tag_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_transaction_tags_workspace_id",
                schema: "ledger",
                table: "transaction_tags",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_transaction_tags_workspace_id_tag_id",
                schema: "ledger",
                table: "transaction_tags",
                columns: new[] { "workspace_id", "tag_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transaction_tags_workspace_id_transaction_id",
                schema: "ledger",
                table: "transaction_tags",
                columns: new[] { "workspace_id", "transaction_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transactions_balance",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "account_id", "date" },
                filter: "NOT is_deleted AND status <> 'Canceled'");

            migrationBuilder.CreateIndex(
                name: "ix_transactions_competence",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "competence_date", "category_id" },
                filter: "NOT is_deleted AND status <> 'Canceled'");

            migrationBuilder.CreateIndex(
                name: "ix_transactions_pending",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "date" },
                filter: "status = 'Pending' AND NOT is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_transactions_transfer_group",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "transfer_group_id" },
                filter: "transfer_group_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_transactions_workspace_id",
                schema: "ledger",
                table: "transactions",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_transactions_workspace_id_category_id",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "category_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transactions_workspace_id_responsible_member_id",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "responsible_member_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "transaction_tags",
                schema: "ledger");

            migrationBuilder.DropTable(
                name: "tags",
                schema: "ledger");

            migrationBuilder.DropTable(
                name: "transactions",
                schema: "ledger");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_workspace_member_workspace_id_id",
                schema: "tenancy",
                table: "workspace_members");
        }
    }
}
