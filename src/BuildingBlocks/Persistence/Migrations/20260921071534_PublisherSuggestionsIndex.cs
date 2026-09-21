using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PublisherSuggestionsIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Recreate an invalid index left by an interrupted concurrent build.
            migrationBuilder.Sql(
                "DROP INDEX CONCURRENTLY IF EXISTS catalog.ix_editions_publisher_prefix;",
                suppressTransaction: true);
            migrationBuilder.Sql(
                """
                CREATE INDEX CONCURRENTLY ix_editions_publisher_prefix
                    ON catalog.editions (lower(publisher) text_pattern_ops)
                    WHERE publisher IS NOT NULL;
                """,
                suppressTransaction: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DROP INDEX CONCURRENTLY IF EXISTS catalog.ix_editions_publisher_prefix;",
                suppressTransaction: true);
        }
    }
}
