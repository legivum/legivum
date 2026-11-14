using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LibrarySyncRetention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "purged_through_version",
                schema: "libraries",
                table: "account_library_sync_states",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "library_sync_stream",
                schema: "libraries",
                columns: table => new
                {
                    singleton = table.Column<bool>(type: "boolean", nullable: false),
                    incarnation = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_library_sync_stream", x => x.singleton);
                    table.CheckConstraint("ck_library_sync_stream_incarnation", "incarnation <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_library_sync_stream_singleton", "singleton");
                });

            migrationBuilder.Sql("INSERT INTO libraries.library_sync_stream (singleton) VALUES (TRUE);");

            migrationBuilder.CreateIndex(
                name: "ix_library_memberships_account_library",
                schema: "libraries",
                table: "library_memberships",
                columns: new[] { "account_id", "library_id" });

            migrationBuilder.CreateIndex(
                name: "ix_library_change_journal_expired_removed",
                schema: "libraries",
                table: "library_change_journal",
                columns: new[] { "account_id", "occurred_at", "library_id" },
                filter: "state = 'Removed'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_account_library_sync_states_floor",
                schema: "libraries",
                table: "account_library_sync_states",
                sql: "purged_through_version >= 0 AND purged_through_version <= current_version");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "library_sync_stream",
                schema: "libraries");

            migrationBuilder.DropIndex(
                name: "ix_library_memberships_account_library",
                schema: "libraries",
                table: "library_memberships");

            migrationBuilder.DropIndex(
                name: "ix_library_change_journal_expired_removed",
                schema: "libraries",
                table: "library_change_journal");

            migrationBuilder.DropCheckConstraint(
                name: "ck_account_library_sync_states_floor",
                schema: "libraries",
                table: "account_library_sync_states");

            migrationBuilder.DropColumn(
                name: "purged_through_version",
                schema: "libraries",
                table: "account_library_sync_states");
        }
    }
}
