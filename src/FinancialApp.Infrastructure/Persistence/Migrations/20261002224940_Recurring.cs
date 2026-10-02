using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Recurring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "planning");

            migrationBuilder.AddColumn<bool>(
                name: "is_recurrence_exception",
                schema: "ledger",
                table: "transactions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateOnly>(
                name: "occurrence_date",
                schema: "ledger",
                table: "transactions",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "recurring_transaction_id",
                schema: "ledger",
                table: "transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "recurring_transactions",
                schema: "planning",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_estimated_amount = table.Column<bool>(type: "boolean", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    credit_card_id = table.Column<Guid>(type: "uuid", nullable: true),
                    responsible_member_id = table.Column<Guid>(type: "uuid", nullable: true),
                    frequency = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    interval = table.Column<short>(type: "smallint", nullable: false),
                    custom_unit = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    max_occurrences = table.Column<short>(type: "smallint", nullable: true),
                    materialized_until = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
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
                    table.PrimaryKey("pk_recurring_transactions", x => x.id);
                    table.UniqueConstraint("ak_recurring_transactions_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_recurring_amount", "amount > 0");
                    table.CheckConstraint("ck_recurring_custom_unit", "(frequency = 'Custom') = (custom_unit IS NOT NULL)");
                    table.CheckConstraint("ck_recurring_end", "end_date IS NULL OR end_date >= start_date - 1");
                    table.CheckConstraint("ck_recurring_end_xor_count", "end_date IS NULL OR max_occurrences IS NULL");
                    table.CheckConstraint("ck_recurring_frequency", "frequency IN ('Weekly','Monthly','Quarterly','Yearly','Custom')");
                    table.CheckConstraint("ck_recurring_interval", "interval BETWEEN 1 AND 365");
                    table.CheckConstraint("ck_recurring_max", "max_occurrences IS NULL OR max_occurrences > 0");
                    table.CheckConstraint("ck_recurring_source", "(account_id IS NULL) <> (credit_card_id IS NULL)");
                    table.CheckConstraint("ck_recurring_status", "status IN ('Active','Paused','Ended')");
                    table.CheckConstraint("ck_recurring_type", "type IN ('Income','Expense')");
                    table.ForeignKey(
                        name: "fk_recurring_transactions_accounts_workspace_id_account_id",
                        columns: x => new { x.workspace_id, x.account_id },
                        principalSchema: "ledger",
                        principalTable: "accounts",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_recurring_transactions_categories_workspace_id_category_id",
                        columns: x => new { x.workspace_id, x.category_id },
                        principalSchema: "ledger",
                        principalTable: "categories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_recurring_transactions_credit_cards_workspace_id_credit_car",
                        columns: x => new { x.workspace_id, x.credit_card_id },
                        principalSchema: "cards",
                        principalTable: "credit_cards",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_recurring_transactions_workspace_member_workspace_id_respon",
                        columns: x => new { x.workspace_id, x.responsible_member_id },
                        principalSchema: "tenancy",
                        principalTable: "workspace_members",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_recurring_transactions_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_transactions_workspace_id_recurring_transaction_id",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "recurring_transaction_id" });

            migrationBuilder.CreateIndex(
                name: "ux_transactions_occurrence",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "recurring_transaction_id", "occurrence_date" },
                unique: true,
                filter: "recurring_transaction_id IS NOT NULL AND NOT is_deleted");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_recurrence_pair",
                schema: "ledger",
                table: "transactions",
                sql: "(recurring_transaction_id IS NULL) = (occurrence_date IS NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_recurring_transactions_status_materialized_until",
                schema: "planning",
                table: "recurring_transactions",
                columns: new[] { "status", "materialized_until" },
                filter: "status = 'Active' AND NOT is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_recurring_transactions_workspace_id",
                schema: "planning",
                table: "recurring_transactions",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_recurring_transactions_workspace_id_account_id",
                schema: "planning",
                table: "recurring_transactions",
                columns: new[] { "workspace_id", "account_id" });

            migrationBuilder.CreateIndex(
                name: "ix_recurring_transactions_workspace_id_category_id",
                schema: "planning",
                table: "recurring_transactions",
                columns: new[] { "workspace_id", "category_id" });

            migrationBuilder.CreateIndex(
                name: "ix_recurring_transactions_workspace_id_credit_card_id",
                schema: "planning",
                table: "recurring_transactions",
                columns: new[] { "workspace_id", "credit_card_id" });

            migrationBuilder.CreateIndex(
                name: "ix_recurring_transactions_workspace_id_responsible_member_id",
                schema: "planning",
                table: "recurring_transactions",
                columns: new[] { "workspace_id", "responsible_member_id" });

            migrationBuilder.AddForeignKey(
                name: "fk_transactions_recurring_transactions_workspace_id_recurring_",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "recurring_transaction_id" },
                principalSchema: "planning",
                principalTable: "recurring_transactions",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_transactions_recurring_transactions_workspace_id_recurring_",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropTable(
                name: "recurring_transactions",
                schema: "planning");

            migrationBuilder.DropIndex(
                name: "ix_transactions_workspace_id_recurring_transaction_id",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropIndex(
                name: "ux_transactions_occurrence",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_transactions_recurrence_pair",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "is_recurrence_exception",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "occurrence_date",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "recurring_transaction_id",
                schema: "ledger",
                table: "transactions");
        }
    }
}
