using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Debts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "debts");

            migrationBuilder.CreateTable(
                name: "debts",
                schema: "debts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    creditor = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    original_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    balance_reference_date = table.Column<DateOnly>(type: "date", nullable: false),
                    balance_is_estimated = table.Column<bool>(type: "boolean", nullable: false),
                    interest_rate = table.Column<decimal>(type: "numeric(12,8)", precision: 19, scale: 4, nullable: true),
                    interest_rate_period = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    cet_rate = table.Column<decimal>(type: "numeric(12,8)", precision: 19, scale: 4, nullable: true),
                    cet_period = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    amortization = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    total_installments = table.Column<short>(type: "smallint", nullable: true),
                    remaining_installments = table.Column<short>(type: "smallint", nullable: true),
                    installment_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    minimum_payment = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    due_day = table.Column<short>(type: "smallint", nullable: true),
                    allows_prepayment = table.Column<bool>(type: "boolean", nullable: true),
                    delinquent_since_override = table.Column<DateOnly>(type: "date", nullable: true),
                    payment_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    linked_recurring_transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    paid_off_on = table.Column<DateOnly>(type: "date", nullable: true),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    current_balance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_debts", x => x.id);
                    table.UniqueConstraint("ak_debts_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_debts_balance", "current_balance >= 0");
                    table.CheckConstraint("ck_debts_cet_period", "(cet_rate IS NULL) = (cet_period IS NULL)");
                    table.CheckConstraint("ck_debts_due_day", "due_day IS NULL OR due_day BETWEEN 1 AND 31");
                    table.CheckConstraint("ck_debts_installment_amount", "installment_amount IS NULL OR installment_amount > 0");
                    table.CheckConstraint("ck_debts_installments", "remaining_installments IS NULL OR total_installments IS NULL OR remaining_installments <= total_installments");
                    table.CheckConstraint("ck_debts_minimum", "minimum_payment IS NULL OR minimum_payment >= 0");
                    table.CheckConstraint("ck_debts_rate", "interest_rate IS NULL OR (interest_rate >= 0 AND interest_rate <= 10)");
                    table.CheckConstraint("ck_debts_rate_period", "(interest_rate IS NULL) = (interest_rate_period IS NULL)");
                    table.CheckConstraint("ck_debts_status", "status IN ('Active','PaidOff')");
                    table.ForeignKey(
                        name: "fk_debts_accounts_workspace_id_payment_account_id",
                        columns: x => new { x.workspace_id, x.payment_account_id },
                        principalSchema: "ledger",
                        principalTable: "accounts",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_debts_recurring_transaction_workspace_id_linked_recurring_t",
                        columns: x => new { x.workspace_id, x.linked_recurring_transaction_id },
                        principalSchema: "planning",
                        principalTable: "recurring_transactions",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_debts_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "debt_balance_history",
                schema: "debts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    debt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reference_date = table.Column<DateOnly>(type: "date", nullable: false),
                    balance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_debt_balance_history", x => x.id);
                    table.CheckConstraint("ck_debt_balance_history_balance", "balance >= 0");
                    table.ForeignKey(
                        name: "fk_debt_balance_history_debts_workspace_id_debt_id",
                        columns: x => new { x.workspace_id, x.debt_id },
                        principalSchema: "debts",
                        principalTable: "debts",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "debt_payments",
                schema: "debts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    debt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    principal = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    interest = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    balance_reduction = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_debt_payments", x => x.id);
                    table.CheckConstraint("ck_debt_payments_amount", "amount > 0");
                    table.CheckConstraint("ck_debt_payments_kind", "kind IN ('Regular','Extra','Settlement')");
                    table.CheckConstraint("ck_debt_payments_split", "principal IS NULL OR principal + coalesce(interest, 0) = amount");
                    table.ForeignKey(
                        name: "fk_debt_payments_debts_workspace_id_debt_id",
                        columns: x => new { x.workspace_id, x.debt_id },
                        principalSchema: "debts",
                        principalTable: "debts",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_debt_payments_transaction_workspace_id_transaction_id",
                        columns: x => new { x.workspace_id, x.transaction_id },
                        principalSchema: "ledger",
                        principalTable: "transactions",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_debt_balance_history_workspace_id",
                schema: "debts",
                table: "debt_balance_history",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_debt_balance_history_workspace_id_debt_id",
                schema: "debts",
                table: "debt_balance_history",
                columns: new[] { "workspace_id", "debt_id" });

            migrationBuilder.CreateIndex(
                name: "ix_debt_payments_workspace_id",
                schema: "debts",
                table: "debt_payments",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_debt_payments_workspace_id_debt_id",
                schema: "debts",
                table: "debt_payments",
                columns: new[] { "workspace_id", "debt_id" });

            migrationBuilder.CreateIndex(
                name: "ix_debt_payments_workspace_id_transaction_id",
                schema: "debts",
                table: "debt_payments",
                columns: new[] { "workspace_id", "transaction_id" });

            migrationBuilder.CreateIndex(
                name: "ix_debts_workspace_id",
                schema: "debts",
                table: "debts",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_debts_workspace_id_linked_recurring_transaction_id",
                schema: "debts",
                table: "debts",
                columns: new[] { "workspace_id", "linked_recurring_transaction_id" });

            migrationBuilder.CreateIndex(
                name: "ix_debts_workspace_id_payment_account_id",
                schema: "debts",
                table: "debts",
                columns: new[] { "workspace_id", "payment_account_id" });

            migrationBuilder.CreateIndex(
                name: "ix_debts_workspace_id_status",
                schema: "debts",
                table: "debts",
                columns: new[] { "workspace_id", "status" },
                filter: "NOT is_deleted");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "debt_balance_history",
                schema: "debts");

            migrationBuilder.DropTable(
                name: "debt_payments",
                schema: "debts");

            migrationBuilder.DropTable(
                name: "debts",
                schema: "debts");
        }
    }
}
