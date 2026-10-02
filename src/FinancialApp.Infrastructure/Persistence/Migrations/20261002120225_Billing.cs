using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Billing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "billing");

            migrationBuilder.CreateTable(
                name: "payment_events",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    external_event_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    event_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    processing_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    outcome = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_events", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "subscriptions",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payer_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    external_customer_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    external_subscription_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    plan = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    trial_started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    trial_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    subscription_started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    current_period_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    next_billing_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    past_due_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    suspended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    canceled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    expired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    failed_payment_count = table.Column<int>(type: "integer", nullable: false),
                    last_transition_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    trial_reminders_sent = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    payment_method_brand = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    payment_method_exp_month = table.Column<int>(type: "integer", nullable: false),
                    payment_method_exp_year = table.Column<int>(type: "integer", nullable: false),
                    payment_method_external_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    payment_method_last4 = table.Column<string>(type: "character(4)", fixedLength: true, maxLength: 4, nullable: false),
                    price_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    price_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_subscriptions", x => x.id);
                    table.UniqueConstraint("ak_subscription_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_subscriptions_price_positive", "price_amount > 0");
                    table.CheckConstraint("ck_subscriptions_status", "status IN ('Trialing','Active','PastDue','Suspended','Canceled','Expired')");
                    table.CheckConstraint("ck_subscriptions_trial_window", "trial_ends_at > trial_started_at");
                    table.ForeignKey(
                        name: "fk_subscriptions_users_payer_user_id",
                        column: x => x.payer_user_id,
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_subscriptions_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payments",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subscription_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    external_payment_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    failure_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    attempted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payments", x => x.id);
                    table.CheckConstraint("ck_payments_amount_positive", "amount > 0");
                    table.ForeignKey(
                        name: "fk_payments_subscription_workspace_id_subscription_id",
                        columns: x => new { x.workspace_id, x.subscription_id },
                        principalSchema: "billing",
                        principalTable: "subscriptions",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "subscription_status_history",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subscription_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    to_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    trigger = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_subscription_status_history", x => x.id);
                    table.ForeignKey(
                        name: "fk_subscription_status_history_subscriptions_workspace_id_subs",
                        columns: x => new { x.workspace_id, x.subscription_id },
                        principalSchema: "billing",
                        principalTable: "subscriptions",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_payment_events_provider_external_event_id",
                schema: "billing",
                table: "payment_events",
                columns: new[] { "provider", "external_event_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payments_provider_external_payment_id",
                schema: "billing",
                table: "payments",
                columns: new[] { "provider", "external_payment_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payments_workspace_id",
                schema: "billing",
                table: "payments",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_payments_workspace_id_subscription_id_attempted_at",
                schema: "billing",
                table: "payments",
                columns: new[] { "workspace_id", "subscription_id", "attempted_at" });

            migrationBuilder.CreateIndex(
                name: "ix_subscription_status_history_workspace_id",
                schema: "billing",
                table: "subscription_status_history",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_status_history_workspace_id_subscription_id_oc",
                schema: "billing",
                table: "subscription_status_history",
                columns: new[] { "workspace_id", "subscription_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_subscriptions_payer_user_id",
                schema: "billing",
                table: "subscriptions",
                column: "payer_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_subscriptions_provider_external_subscription_id",
                schema: "billing",
                table: "subscriptions",
                columns: new[] { "provider", "external_subscription_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_subscriptions_status_next_billing_at",
                schema: "billing",
                table: "subscriptions",
                columns: new[] { "status", "next_billing_at" });

            migrationBuilder.CreateIndex(
                name: "ux_subscriptions_one_current_per_workspace",
                schema: "billing",
                table: "subscriptions",
                column: "workspace_id",
                unique: true,
                filter: "status NOT IN ('Canceled','Expired')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "payment_events",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "payments",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "subscription_status_history",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "subscriptions",
                schema: "billing");
        }
    }
}
