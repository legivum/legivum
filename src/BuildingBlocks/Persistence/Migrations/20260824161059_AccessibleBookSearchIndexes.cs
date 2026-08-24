using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccessibleBookSearchIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.AddColumn<string>(
                name: "search_value",
                schema: "catalog",
                table: "work_titles",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                computedColumnSql: "lower(value)",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "search_credited_as",
                schema: "catalog",
                table: "work_contributions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true,
                computedColumnSql: "lower(credited_as)",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "search_credited_as",
                schema: "catalog",
                table: "edition_contributions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true,
                computedColumnSql: "lower(credited_as)",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "ix_work_titles_search_value_trgm",
                schema: "catalog",
                table: "work_titles",
                column: "search_value")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_work_contributions_search_credited_as_trgm",
                schema: "catalog",
                table: "work_contributions",
                column: "search_credited_as")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_editions_search_title_trgm",
                schema: "catalog",
                table: "editions",
                column: "search_title")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_edition_contributions_search_credited_as_trgm",
                schema: "catalog",
                table: "edition_contributions",
                column: "search_credited_as")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_copies_state_created_id_desc",
                schema: "libraries",
                table: "copies",
                columns: new[] { "state", "created_at", "id" },
                descending: new[] { false, true, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_work_titles_search_value_trgm",
                schema: "catalog",
                table: "work_titles");

            migrationBuilder.DropIndex(
                name: "ix_work_contributions_search_credited_as_trgm",
                schema: "catalog",
                table: "work_contributions");

            migrationBuilder.DropIndex(
                name: "ix_editions_search_title_trgm",
                schema: "catalog",
                table: "editions");

            migrationBuilder.DropIndex(
                name: "ix_edition_contributions_search_credited_as_trgm",
                schema: "catalog",
                table: "edition_contributions");

            migrationBuilder.DropIndex(
                name: "ix_copies_state_created_id_desc",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropColumn(
                name: "search_value",
                schema: "catalog",
                table: "work_titles");

            migrationBuilder.DropColumn(
                name: "search_credited_as",
                schema: "catalog",
                table: "work_contributions");

            migrationBuilder.DropColumn(
                name: "search_credited_as",
                schema: "catalog",
                table: "edition_contributions");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
        }
    }
}
