using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class QuarterStarRatings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_reading_ratings_half_stars",
                schema: "reading",
                table: "ratings");

            migrationBuilder.RenameColumn(
                name: "half_stars",
                schema: "reading",
                table: "ratings",
                newName: "quarter_stars");

            // The same rating in smaller steps: four stars were 8 halves and are 16 quarters.
            migrationBuilder.Sql("UPDATE reading.ratings SET quarter_stars = quarter_stars * 2;");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reading_ratings_quarter_stars",
                schema: "reading",
                table: "ratings",
                sql: "quarter_stars BETWEEN 1 AND 20");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_reading_ratings_quarter_stars",
                schema: "reading",
                table: "ratings");

            migrationBuilder.RenameColumn(
                name: "quarter_stars",
                schema: "reading",
                table: "ratings",
                newName: "half_stars");

            // A quarter has no place among halves and goes up to the next one.
            migrationBuilder.Sql("UPDATE reading.ratings SET half_stars = (half_stars + 1) / 2;");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reading_ratings_half_stars",
                schema: "reading",
                table: "ratings",
                sql: "half_stars BETWEEN 1 AND 10");
        }
    }
}
