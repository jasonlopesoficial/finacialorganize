using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PaymentEventRetries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "attempts",
                schema: "billing",
                table: "payment_events",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "last_error",
                schema: "billing",
                table: "payment_events",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_events_processing_status_received_at",
                schema: "billing",
                table: "payment_events",
                columns: new[] { "processing_status", "received_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_payment_events_processing_status_received_at",
                schema: "billing",
                table: "payment_events");

            migrationBuilder.DropColumn(
                name: "attempts",
                schema: "billing",
                table: "payment_events");

            migrationBuilder.DropColumn(
                name: "last_error",
                schema: "billing",
                table: "payment_events");
        }
    }
}
