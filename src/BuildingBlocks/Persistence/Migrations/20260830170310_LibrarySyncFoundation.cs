using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LibrarySyncFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "sync_version",
                schema: "libraries",
                table: "library_memberships",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "account_library_sync_states",
                schema: "libraries",
                columns: table => new
                {
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    current_version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_account_library_sync_states", x => x.account_id);
                    table.CheckConstraint("ck_account_library_sync_states_current_version", "current_version >= 0");
                });

            migrationBuilder.CreateTable(
                name: "library_change_journal",
                schema: "libraries",
                columns: table => new
                {
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    library_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    removed_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_library_change_journal", x => new { x.account_id, x.library_id });
                    table.CheckConstraint("ck_library_change_journal_removed_expiry", "(state = 'Removed' AND removed_expires_at IS NOT NULL AND removed_expires_at > occurred_at) OR (state = 'Upserted' AND removed_expires_at IS NULL)");
                    table.CheckConstraint("ck_library_change_journal_state", "state IN ('Upserted', 'Removed')");
                    table.CheckConstraint("ck_library_change_journal_version", "version > 0");
                });

            migrationBuilder.CreateIndex(
                name: "ix_library_memberships_account_baseline_keyset",
                schema: "libraries",
                table: "library_memberships",
                columns: new[] { "account_id", "library_id" })
                .Annotation("Npgsql:IndexInclude", new[] { "sync_version" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_library_memberships_sync_version",
                schema: "libraries",
                table: "library_memberships",
                sql: "sync_version >= 0");

            migrationBuilder.CreateIndex(
                name: "ix_library_change_journal_account_version",
                schema: "libraries",
                table: "library_change_journal",
                columns: new[] { "account_id", "version", "library_id" });

            migrationBuilder.CreateIndex(
                name: "ix_library_change_journal_removed_expiry",
                schema: "libraries",
                table: "library_change_journal",
                column: "removed_expires_at",
                filter: "state = 'Removed'");

            // Cross-module account references are migration-owned so the
            // Libraries EF model does not depend on IdentityAccess entities.
            migrationBuilder.AddForeignKey(
                name: "fk_account_library_sync_states_accounts_account_id",
                schema: "libraries",
                table: "account_library_sync_states",
                column: "account_id",
                principalSchema: "identity",
                principalTable: "accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_library_change_journal_accounts_account_id",
                schema: "libraries",
                table: "library_change_journal",
                column: "account_id",
                principalSchema: "identity",
                principalTable: "accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_library_change_journal_libraries_library_id",
                schema: "libraries",
                table: "library_change_journal",
                column: "library_id",
                principalSchema: "libraries",
                principalTable: "libraries",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "account_library_sync_states",
                schema: "libraries");

            migrationBuilder.DropTable(
                name: "library_change_journal",
                schema: "libraries");

            migrationBuilder.DropIndex(
                name: "ix_library_memberships_account_baseline_keyset",
                schema: "libraries",
                table: "library_memberships");

            migrationBuilder.DropCheckConstraint(
                name: "ck_library_memberships_sync_version",
                schema: "libraries",
                table: "library_memberships");

            migrationBuilder.DropColumn(
                name: "sync_version",
                schema: "libraries",
                table: "library_memberships");
        }
    }
}
