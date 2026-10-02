using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CreditCards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_transactions_shape",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.EnsureSchema(
                name: "cards");

            migrationBuilder.AddColumn<Guid>(
                name: "credit_card_id",
                schema: "ledger",
                table: "transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "credit_card_invoice_id",
                schema: "ledger",
                table: "transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<short>(
                name: "installment_number",
                schema: "ledger",
                table: "transactions",
                type: "smallint",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "installment_plan_id",
                schema: "ledger",
                table: "transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "credit_cards",
                schema: "cards",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    brand = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    closing_day = table.Column<short>(type: "smallint", nullable: false),
                    due_day = table.Column<short>(type: "smallint", nullable: false),
                    closing_day_purchase_goes_to_next_invoice = table.Column<bool>(type: "boolean", nullable: false),
                    payment_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    last4 = table.Column<string>(type: "character(4)", fixedLength: true, maxLength: 4, nullable: true),
                    color = table.Column<string>(type: "character(7)", fixedLength: true, maxLength: 7, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    credit_limit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_credit_cards", x => x.id);
                    table.UniqueConstraint("ak_credit_cards_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_credit_cards_brand", "brand IN ('Visa','Mastercard','Elo','Amex','Hipercard','Other')");
                    table.CheckConstraint("ck_credit_cards_color", "color ~ '^#[0-9A-F]{6}$'");
                    table.CheckConstraint("ck_credit_cards_days", "closing_day BETWEEN 1 AND 31 AND due_day BETWEEN 1 AND 31");
                    table.CheckConstraint("ck_credit_cards_last4", "last4 IS NULL OR last4 ~ '^[0-9]{4}$'");
                    table.CheckConstraint("ck_credit_cards_limit", "credit_limit >= 0");
                    table.CheckConstraint("ck_credit_cards_status", "status IN ('Active','Archived')");
                    table.ForeignKey(
                        name: "fk_credit_cards_accounts_workspace_id_payment_account_id",
                        columns: x => new { x.workspace_id, x.payment_account_id },
                        principalSchema: "ledger",
                        principalTable: "accounts",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_credit_cards_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "credit_card_invoices",
                schema: "cards",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    credit_card_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reference_month = table.Column<DateOnly>(type: "date", nullable: false),
                    period_start = table.Column<DateOnly>(type: "date", nullable: false),
                    closing_date = table.Column<DateOnly>(type: "date", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_credit_card_invoices", x => x.id);
                    table.UniqueConstraint("ak_credit_card_invoices_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_credit_card_invoices_closing_after_start", "closing_date > period_start");
                    table.CheckConstraint("ck_credit_card_invoices_due_after_closing", "due_date > closing_date");
                    table.CheckConstraint("ck_credit_card_invoices_reference_month", "extract(day from reference_month) = 1");
                    table.ForeignKey(
                        name: "fk_credit_card_invoices_credit_cards_workspace_id_credit_card_",
                        columns: x => new { x.workspace_id, x.credit_card_id },
                        principalSchema: "cards",
                        principalTable: "credit_cards",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "installment_plans",
                schema: "cards",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    installment_count = table.Column<short>(type: "smallint", nullable: false),
                    purchase_date = table.Column<DateOnly>(type: "date", nullable: false),
                    credit_card_id = table.Column<Guid>(type: "uuid", nullable: true),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    engine_version = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    first_installment_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    first_installment_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    installment_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    installment_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    total_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_installment_plans", x => x.id);
                    table.UniqueConstraint("ak_installment_plans_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_installment_plans_count", "installment_count BETWEEN 2 AND 72");
                    table.CheckConstraint("ck_installment_plans_status", "status IN ('Active','Canceled')");
                    table.CheckConstraint("ck_installment_plans_sum", "first_installment_amount + installment_amount * (installment_count - 1) = total_amount");
                    table.CheckConstraint("ck_installment_plans_total", "total_amount > 0");
                    table.ForeignKey(
                        name: "fk_installment_plans_categories_workspace_id_category_id",
                        columns: x => new { x.workspace_id, x.category_id },
                        principalSchema: "ledger",
                        principalTable: "categories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_installment_plans_credit_cards_workspace_id_credit_card_id",
                        columns: x => new { x.workspace_id, x.credit_card_id },
                        principalSchema: "cards",
                        principalTable: "credit_cards",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_transactions_card_limit",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "credit_card_id" },
                filter: "NOT is_deleted AND status <> 'Canceled'");

            migrationBuilder.CreateIndex(
                name: "ix_transactions_invoice",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "credit_card_invoice_id" },
                filter: "NOT is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_transactions_workspace_id_installment_plan_id",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "installment_plan_id" });

            migrationBuilder.CreateIndex(
                name: "ux_transactions_installment",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "installment_plan_id", "installment_number" },
                unique: true,
                filter: "installment_plan_id IS NOT NULL AND NOT is_deleted");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_card_has_invoice",
                schema: "ledger",
                table: "transactions",
                sql: "credit_card_id IS NULL OR credit_card_invoice_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_installment_number",
                schema: "ledger",
                table: "transactions",
                sql: "installment_number IS NULL OR installment_number >= 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_installment_pair",
                schema: "ledger",
                table: "transactions",
                sql: "(installment_plan_id IS NULL) = (installment_number IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_shape",
                schema: "ledger",
                table: "transactions",
                sql: "(type = 'Income' AND account_id IS NOT NULL AND credit_card_id IS NULL AND transfer_group_id IS NULL) OR (type IN ('Expense','Refund') AND ((account_id IS NOT NULL) <> (credit_card_id IS NOT NULL)) AND transfer_group_id IS NULL) OR (type = 'Transfer' AND account_id IS NOT NULL AND credit_card_id IS NULL AND category_id IS NULL AND transfer_group_id IS NOT NULL AND transfer_direction IN ('Out','In')) OR (type = 'CardPayment' AND account_id IS NOT NULL AND credit_card_id IS NOT NULL AND credit_card_invoice_id IS NOT NULL AND category_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_credit_card_invoices_credit_card_id_closing_date",
                schema: "cards",
                table: "credit_card_invoices",
                columns: new[] { "credit_card_id", "closing_date" });

            migrationBuilder.CreateIndex(
                name: "ix_credit_card_invoices_workspace_id",
                schema: "cards",
                table: "credit_card_invoices",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_credit_card_invoices_workspace_id_credit_card_id_reference_",
                schema: "cards",
                table: "credit_card_invoices",
                columns: new[] { "workspace_id", "credit_card_id", "reference_month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_credit_cards_workspace_id",
                schema: "cards",
                table: "credit_cards",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_credit_cards_workspace_id_payment_account_id",
                schema: "cards",
                table: "credit_cards",
                columns: new[] { "workspace_id", "payment_account_id" });

            migrationBuilder.CreateIndex(
                name: "ix_installment_plans_workspace_id",
                schema: "cards",
                table: "installment_plans",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_installment_plans_workspace_id_category_id",
                schema: "cards",
                table: "installment_plans",
                columns: new[] { "workspace_id", "category_id" });

            migrationBuilder.CreateIndex(
                name: "ix_installment_plans_workspace_id_credit_card_id",
                schema: "cards",
                table: "installment_plans",
                columns: new[] { "workspace_id", "credit_card_id" });

            migrationBuilder.AddForeignKey(
                name: "fk_transactions_credit_card_invoices_workspace_id_credit_card_",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "credit_card_invoice_id" },
                principalSchema: "cards",
                principalTable: "credit_card_invoices",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_transactions_credit_cards_workspace_id_credit_card_id",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "credit_card_id" },
                principalSchema: "cards",
                principalTable: "credit_cards",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_transactions_installment_plans_workspace_id_installment_pla",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "installment_plan_id" },
                principalSchema: "cards",
                principalTable: "installment_plans",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Restrict);

            // Nome do cartão único por workspace, sem diferenciar maiúsculas, entre não excluídos.
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_credit_cards_workspace_name ON cards.credit_cards (workspace_id, lower(name)) WHERE NOT is_deleted;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS cards.ux_credit_cards_workspace_name;");

            migrationBuilder.DropForeignKey(
                name: "fk_transactions_credit_card_invoices_workspace_id_credit_card_",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropForeignKey(
                name: "fk_transactions_credit_cards_workspace_id_credit_card_id",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropForeignKey(
                name: "fk_transactions_installment_plans_workspace_id_installment_pla",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropTable(
                name: "credit_card_invoices",
                schema: "cards");

            migrationBuilder.DropTable(
                name: "installment_plans",
                schema: "cards");

            migrationBuilder.DropTable(
                name: "credit_cards",
                schema: "cards");

            migrationBuilder.DropIndex(
                name: "ix_transactions_card_limit",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropIndex(
                name: "ix_transactions_invoice",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropIndex(
                name: "ix_transactions_workspace_id_installment_plan_id",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropIndex(
                name: "ux_transactions_installment",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_transactions_card_has_invoice",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_transactions_installment_number",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_transactions_installment_pair",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_transactions_shape",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "credit_card_id",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "credit_card_invoice_id",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "installment_number",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "installment_plan_id",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_shape",
                schema: "ledger",
                table: "transactions",
                sql: "(type IN ('Income','Expense','Refund') AND account_id IS NOT NULL AND transfer_group_id IS NULL AND transfer_direction IS NULL) OR (type = 'Transfer' AND account_id IS NOT NULL AND category_id IS NULL AND transfer_group_id IS NOT NULL AND transfer_direction IN ('Out','In')) OR (type = 'CardPayment')");
        }
    }
}
