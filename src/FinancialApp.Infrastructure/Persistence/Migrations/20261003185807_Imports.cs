using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinancialApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Imports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "integrations");

            migrationBuilder.AddColumn<string>(
                name: "external_id",
                schema: "ledger",
                table: "transactions",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "import_batch_id",
                schema: "ledger",
                table: "transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "categorization_rules",
                schema: "integrations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    match_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    pattern = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_expense = table.Column<bool>(type: "boolean", nullable: false),
                    hit_count = table.Column<int>(type: "integer", nullable: false),
                    last_hit_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_categorization_rules", x => x.id);
                    table.ForeignKey(
                        name: "fk_categorization_rules_category_workspace_id_category_id",
                        columns: x => new { x.workspace_id, x.category_id },
                        principalSchema: "ledger",
                        principalTable: "categories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_categorization_rules_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "import_batches",
                schema: "integrations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    file_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    format = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    file_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    csv_data = table.Column<string>(type: "jsonb", nullable: true),
                    column_mapping = table.Column<string>(type: "jsonb", nullable: true),
                    imported_rows = table.Column<int>(type: "integer", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    undo_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_import_batches", x => x.id);
                    table.UniqueConstraint("ak_import_batches_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_import_batches_status", "status IN ('Mapping','Reviewing','Completed','Canceled','Undone')");
                    table.ForeignKey(
                        name: "fk_import_batches_accounts_workspace_id_account_id",
                        columns: x => new { x.workspace_id, x.account_id },
                        principalSchema: "ledger",
                        principalTable: "accounts",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_import_batches_workspace_workspace_id",
                        column: x => x.workspace_id,
                        principalSchema: "tenancy",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "import_rows",
                schema: "integrations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    row_number = table.Column<int>(type: "integer", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: true),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    merchant = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    external_id = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    issues = table.Column<List<string>>(type: "text[]", nullable: false),
                    suggested_category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    suggestion_source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    suggestion_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    duplicate = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    duplicate_of_transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decision = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    created_transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_import_rows", x => x.id);
                    table.ForeignKey(
                        name: "fk_import_rows_import_batches_workspace_id_batch_id",
                        columns: x => new { x.workspace_id, x.batch_id },
                        principalSchema: "integrations",
                        principalTable: "import_batches",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_transactions_external_id",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "account_id", "external_id" },
                filter: "external_id IS NOT NULL AND NOT is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_transactions_workspace_id_import_batch_id",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "import_batch_id" });

            migrationBuilder.CreateIndex(
                name: "ix_categorization_rules_workspace_id",
                schema: "integrations",
                table: "categorization_rules",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_categorization_rules_workspace_id_category_id",
                schema: "integrations",
                table: "categorization_rules",
                columns: new[] { "workspace_id", "category_id" });

            migrationBuilder.CreateIndex(
                name: "ix_categorization_rules_workspace_id_match_type_pattern_is_exp",
                schema: "integrations",
                table: "categorization_rules",
                columns: new[] { "workspace_id", "match_type", "pattern", "is_expense" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_import_batches_workspace_id",
                schema: "integrations",
                table: "import_batches",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_import_batches_workspace_id_account_id_file_sha256",
                schema: "integrations",
                table: "import_batches",
                columns: new[] { "workspace_id", "account_id", "file_sha256" });

            migrationBuilder.CreateIndex(
                name: "ix_import_rows_batch_id_row_number",
                schema: "integrations",
                table: "import_rows",
                columns: new[] { "batch_id", "row_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_import_rows_workspace_id",
                schema: "integrations",
                table: "import_rows",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_import_rows_workspace_id_batch_id",
                schema: "integrations",
                table: "import_rows",
                columns: new[] { "workspace_id", "batch_id" });

            migrationBuilder.AddForeignKey(
                name: "fk_transactions_import_batches_workspace_id_import_batch_id",
                schema: "ledger",
                table: "transactions",
                columns: new[] { "workspace_id", "import_batch_id" },
                principalSchema: "integrations",
                principalTable: "import_batches",
                principalColumns: new[] { "workspace_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_transactions_import_batches_workspace_id_import_batch_id",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropTable(
                name: "categorization_rules",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "import_rows",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "import_batches",
                schema: "integrations");

            migrationBuilder.DropIndex(
                name: "ix_transactions_external_id",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropIndex(
                name: "ix_transactions_workspace_id_import_batch_id",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "external_id",
                schema: "ledger",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "import_batch_id",
                schema: "ledger",
                table: "transactions");
        }
    }
}
