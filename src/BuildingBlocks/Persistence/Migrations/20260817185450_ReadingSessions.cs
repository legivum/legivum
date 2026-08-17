using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReadingSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sessions",
                schema: "reading",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reading_id = table.Column<Guid>(type: "uuid", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    time_zone_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    utc_offset_minutes = table.Column<short>(type: "smallint", nullable: false),
                    note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    source = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reading_sessions", x => x.id);
                    table.CheckConstraint("ck_reading_sessions_identity", "account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND (reading_id IS NULL OR reading_id <> '00000000-0000-0000-0000-000000000000'::uuid)");
                    table.CheckConstraint("ck_reading_sessions_note", "note IS NULL OR char_length(note) BETWEEN 1 AND 2000");
                    table.CheckConstraint("ck_reading_sessions_revision", "revision >= 1");
                    table.CheckConstraint("ck_reading_sessions_source", "source = 'Web'");
                    table.CheckConstraint("ck_reading_sessions_time_order", "ended_at IS NULL OR ended_at >= started_at");
                    table.CheckConstraint("ck_reading_sessions_timestamps", "created_at <= updated_at AND updated_at >= started_at");
                    table.CheckConstraint("ck_reading_sessions_timezone", "char_length(time_zone_id) BETWEEN 1 AND 100 AND time_zone_id = btrim(time_zone_id) AND position(chr(10) in time_zone_id) = 0 AND position(chr(13) in time_zone_id) = 0 AND utc_offset_minutes BETWEEN -840 AND 840");
                    table.ForeignKey(
                        name: "fk_reading_sessions_readings_reading_id",
                        column: x => x.reading_id,
                        principalSchema: "reading",
                        principalTable: "readings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_reading_sessions_account_started_id_desc",
                schema: "reading",
                table: "sessions",
                columns: new[] { "account_id", "started_at", "id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "ix_reading_sessions_reading_started_id_desc",
                schema: "reading",
                table: "sessions",
                columns: new[] { "reading_id", "started_at", "id" },
                descending: new[] { false, true, true },
                filter: "reading_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_reading_sessions_one_active",
                schema: "reading",
                table: "sessions",
                column: "account_id",
                unique: true,
                filter: "ended_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sessions",
                schema: "reading");
        }
    }
}
