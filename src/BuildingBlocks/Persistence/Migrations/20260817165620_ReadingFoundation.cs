using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReadingFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "reading");

            migrationBuilder.CreateTable(
                name: "readings",
                schema: "reading",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title_snapshot = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_readings", x => x.id);
                    table.CheckConstraint("ck_readings_identity", "account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND work_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_readings_timestamps", "created_at <= updated_at");
                    table.CheckConstraint("ck_readings_title_snapshot", "char_length(title_snapshot) BETWEEN 1 AND 500 AND title_snapshot = btrim(title_snapshot) AND position(chr(10) in title_snapshot) = 0 AND position(chr(13) in title_snapshot) = 0");
                });

            migrationBuilder.CreateTable(
                name: "attempts",
                schema: "reading",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reading_id = table.Column<Guid>(type: "uuid", nullable: false),
                    edition_id = table.Column<Guid>(type: "uuid", nullable: true),
                    copy_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    started_on = table.Column<DateOnly>(type: "date", nullable: true),
                    finished_on = table.Column<DateOnly>(type: "date", nullable: true),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L),
                    progress_sequence = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reading_attempts", x => x.id);
                    table.CheckConstraint("ck_reading_attempts_date_order", "started_on IS NULL OR finished_on IS NULL OR started_on <= finished_on");
                    table.CheckConstraint("ck_reading_attempts_dates", "(status IN ('Reading', 'Paused') AND finished_on IS NULL) OR (status IN ('Completed', 'Abandoned') AND finished_on IS NOT NULL)");
                    table.CheckConstraint("ck_reading_attempts_identity", "reading_id <> '00000000-0000-0000-0000-000000000000'::uuid AND (edition_id IS NULL OR edition_id <> '00000000-0000-0000-0000-000000000000'::uuid) AND (copy_id IS NULL OR copy_id <> '00000000-0000-0000-0000-000000000000'::uuid)");
                    table.CheckConstraint("ck_reading_attempts_progress_sequence", "progress_sequence >= 0");
                    table.CheckConstraint("ck_reading_attempts_revision", "revision >= 1");
                    table.CheckConstraint("ck_reading_attempts_status", "status IN ('Reading', 'Paused', 'Completed', 'Abandoned')");
                    table.CheckConstraint("ck_reading_attempts_timestamps", "created_at <= updated_at");
                    table.ForeignKey(
                        name: "fk_reading_attempts_readings_reading_id",
                        column: x => x.reading_id,
                        principalSchema: "reading",
                        principalTable: "readings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "progress_observations",
                schema: "reading",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    attempt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ordinal = table.Column<long>(type: "bigint", nullable: false),
                    unit = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    value = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_progress_observations", x => x.id);
                    table.CheckConstraint("ck_progress_observations_identity", "attempt_id <> '00000000-0000-0000-0000-000000000000'::uuid AND ordinal >= 1");
                    table.CheckConstraint("ck_progress_observations_timestamps", "occurred_at <= recorded_at");
                    table.CheckConstraint("ck_progress_observations_unit", "unit IN ('Page', 'Percent', 'Location', 'Seconds')");
                    table.CheckConstraint("ck_progress_observations_value", "(unit = 'Percent' AND value BETWEEN 0 AND 100) OR (unit IN ('Page', 'Location', 'Seconds') AND value BETWEEN 0 AND 100000000 AND value = trunc(value))");
                    table.ForeignKey(
                        name: "fk_progress_observations_attempts_attempt_id",
                        column: x => x.attempt_id,
                        principalSchema: "reading",
                        principalTable: "attempts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_reading_attempts_reading_created_id_desc",
                schema: "reading",
                table: "attempts",
                columns: new[] { "reading_id", "created_at", "id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "ux_reading_attempts_one_open",
                schema: "reading",
                table: "attempts",
                column: "reading_id",
                unique: true,
                filter: "status IN ('Reading', 'Paused')");

            migrationBuilder.CreateIndex(
                name: "ix_progress_observations_attempt_recorded_id_desc",
                schema: "reading",
                table: "progress_observations",
                columns: new[] { "attempt_id", "recorded_at", "id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "ux_progress_observations_attempt_ordinal",
                schema: "reading",
                table: "progress_observations",
                columns: new[] { "attempt_id", "ordinal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_readings_account_updated_id_desc",
                schema: "reading",
                table: "readings",
                columns: new[] { "account_id", "updated_at", "id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "ux_readings_account_work",
                schema: "reading",
                table: "readings",
                columns: new[] { "account_id", "work_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "progress_observations",
                schema: "reading");

            migrationBuilder.DropTable(
                name: "attempts",
                schema: "reading");

            migrationBuilder.DropTable(
                name: "readings",
                schema: "reading");
        }
    }
}
