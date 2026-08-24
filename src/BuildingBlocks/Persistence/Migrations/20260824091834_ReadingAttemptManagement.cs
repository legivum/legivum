using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReadingAttemptManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_reading_attempts_one_open",
                schema: "reading",
                table: "attempts");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "trashed_at",
                schema: "reading",
                table: "attempts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_reading_attempts_one_open",
                schema: "reading",
                table: "attempts",
                column: "reading_id",
                unique: true,
                filter: "trashed_at IS NULL AND status IN ('Reading', 'Paused')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reading_attempts_trash_timestamp",
                schema: "reading",
                table: "attempts",
                sql: "trashed_at IS NULL OR (created_at <= trashed_at AND trashed_at <= updated_at)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_reading_attempts_one_open",
                schema: "reading",
                table: "attempts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reading_attempts_trash_timestamp",
                schema: "reading",
                table: "attempts");

            migrationBuilder.DropColumn(
                name: "trashed_at",
                schema: "reading",
                table: "attempts");

            migrationBuilder.CreateIndex(
                name: "ux_reading_attempts_one_open",
                schema: "reading",
                table: "attempts",
                column: "reading_id",
                unique: true,
                filter: "status IN ('Reading', 'Paused')");
        }
    }
}
