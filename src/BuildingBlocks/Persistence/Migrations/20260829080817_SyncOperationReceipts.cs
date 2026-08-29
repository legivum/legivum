using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SyncOperationReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "sync");

            migrationBuilder.CreateTable(
                name: "operation_receipts",
                schema: "sync",
                columns: table => new
                {
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    request_fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    resulting_revision = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sync_operation_receipts", x => new { x.account_id, x.operation_id });
                    table.CheckConstraint("ck_sync_operation_receipts_identity", "account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND (get_byte(uuid_send(operation_id), 6) >> 4) = 7 AND (get_byte(uuid_send(operation_id), 8) & 192) = 128");
                    table.CheckConstraint("ck_sync_operation_receipts_kind", "kind IN ('ReadingProgressV1')");
                    table.CheckConstraint("ck_sync_operation_receipts_outcome", "outcome IN ('Applied', 'RevisionConflict')");
                    table.CheckConstraint("ck_sync_operation_receipts_request_fingerprint", "request_fingerprint ~ '^[0-9a-f]{64}$'");
                    table.CheckConstraint("ck_sync_operation_receipts_result", "(outcome = 'Applied' AND resulting_revision IS NOT NULL AND resulting_revision >= 1) OR (outcome = 'RevisionConflict' AND resulting_revision IS NULL)");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "operation_receipts",
                schema: "sync");
        }
    }
}
