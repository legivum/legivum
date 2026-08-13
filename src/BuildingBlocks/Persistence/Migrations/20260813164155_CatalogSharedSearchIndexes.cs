using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CatalogSharedSearchIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "search_title",
                schema: "catalog",
                table: "editions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                computedColumnSql: "lower(printed_title)",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "ix_editions_shared_search_title",
                schema: "catalog",
                table: "editions",
                columns: new[] { "scope", "search_title", "id" })
                .Annotation("Npgsql:IndexOperators", new[] { "text_ops", "text_pattern_ops", "uuid_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_edition_identifiers_shared_value",
                schema: "catalog",
                table: "edition_identifiers",
                columns: new[] { "scope_key", "value", "edition_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_editions_shared_search_title",
                schema: "catalog",
                table: "editions");

            migrationBuilder.DropIndex(
                name: "ix_edition_identifiers_shared_value",
                schema: "catalog",
                table: "edition_identifiers");

            migrationBuilder.DropColumn(
                name: "search_title",
                schema: "catalog",
                table: "editions");
        }
    }
}
