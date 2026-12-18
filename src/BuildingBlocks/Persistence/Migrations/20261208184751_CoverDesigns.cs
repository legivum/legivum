using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CoverDesigns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "design",
                schema: "media",
                table: "book_covers",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_book_covers_design",
                schema: "media",
                table: "book_covers",
                sql: "design IS NULL OR design ~ '^(classic|band|rules|minimal):([0-9]|1[0-5])$'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_book_covers_design",
                schema: "media",
                table: "book_covers");

            migrationBuilder.DropColumn(
                name: "design",
                schema: "media",
                table: "book_covers");
        }
    }
}
