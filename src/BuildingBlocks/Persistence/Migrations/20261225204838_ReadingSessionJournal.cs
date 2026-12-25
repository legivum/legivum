using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReadingSessionJournal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_reading_sessions_source",
                schema: "reading",
                table: "sessions");

            migrationBuilder.AddColumn<bool>(
                name: "times_known",
                schema: "reading",
                table: "sessions",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "trashed_at",
                schema: "reading",
                table: "sessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_reading_sessions_source",
                schema: "reading",
                table: "sessions",
                sql: "source IN ('Web', 'Manual')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reading_sessions_times_known",
                schema: "reading",
                table: "sessions",
                sql: "times_known OR ended_at IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reading_sessions_trash",
                schema: "reading",
                table: "sessions",
                sql: "trashed_at IS NULL OR (ended_at IS NOT NULL AND created_at <= trashed_at AND trashed_at <= updated_at)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_reading_sessions_source",
                schema: "reading",
                table: "sessions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reading_sessions_times_known",
                schema: "reading",
                table: "sessions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reading_sessions_trash",
                schema: "reading",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "times_known",
                schema: "reading",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "trashed_at",
                schema: "reading",
                table: "sessions");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reading_sessions_source",
                schema: "reading",
                table: "sessions",
                sql: "source = 'Web'");
        }
    }
}
