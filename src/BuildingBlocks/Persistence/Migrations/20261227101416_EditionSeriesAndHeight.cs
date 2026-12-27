using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EditionSeriesAndHeight : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "height_millimetres",
                schema: "catalog",
                table: "editions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "series_number",
                schema: "catalog",
                table: "editions",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "series_title",
                schema: "catalog",
                table: "editions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_editions_height",
                schema: "catalog",
                table: "editions",
                sql: "height_millimetres IS NULL OR height_millimetres BETWEEN 20 AND 2000");

            migrationBuilder.AddCheckConstraint(
                name: "ck_editions_series",
                schema: "catalog",
                table: "editions",
                sql: "(series_title IS NULL OR (char_length(series_title) BETWEEN 1 AND 300 AND series_title !~ E'[\\r\\n]')) AND (series_number IS NULL OR (series_title IS NOT NULL AND char_length(series_number) BETWEEN 1 AND 40 AND series_number !~ E'[\\r\\n]'))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_editions_height",
                schema: "catalog",
                table: "editions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_editions_series",
                schema: "catalog",
                table: "editions");

            migrationBuilder.DropColumn(
                name: "height_millimetres",
                schema: "catalog",
                table: "editions");

            migrationBuilder.DropColumn(
                name: "series_number",
                schema: "catalog",
                table: "editions");

            migrationBuilder.DropColumn(
                name: "series_title",
                schema: "catalog",
                table: "editions");
        }
    }
}
