using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReadingFinishYear : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_reading_attempts_dates",
                schema: "reading",
                table: "attempts");

            migrationBuilder.AddColumn<int>(
                name: "finished_year",
                schema: "reading",
                table: "attempts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_reading_attempts_dates",
                schema: "reading",
                table: "attempts",
                sql: "(status IN ('Reading', 'Paused') AND finished_on IS NULL AND finished_year IS NULL) OR (status IN ('Completed', 'Abandoned') AND (finished_on IS NULL OR finished_year IS NULL))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reading_attempts_finished_year",
                schema: "reading",
                table: "attempts",
                sql: "finished_year IS NULL OR (finished_year BETWEEN 1900 AND 9999 AND (started_on IS NULL OR date_part('year', started_on) <= finished_year))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_reading_attempts_dates",
                schema: "reading",
                table: "attempts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reading_attempts_finished_year",
                schema: "reading",
                table: "attempts");

            migrationBuilder.DropColumn(
                name: "finished_year",
                schema: "reading",
                table: "attempts");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reading_attempts_dates",
                schema: "reading",
                table: "attempts",
                sql: "(status IN ('Reading', 'Paused') AND finished_on IS NULL) OR (status IN ('Completed', 'Abandoned') AND finished_on IS NOT NULL)");
        }
    }
}
