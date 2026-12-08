using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <summary>
    /// Search columns fold Turkish dotted and dotless i (I, ı, İ, i) to "i",
    /// matching <c>SearchKey.Fold</c> on the query side.
    /// </summary>
    public partial class TurkishSearchKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "search_value",
                schema: "catalog",
                table: "work_titles",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                computedColumnSql: "lower(translate(value, 'İIı', 'iii'))",
                stored: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true,
                oldComputedColumnSql: "lower(value)",
                oldStored: true);

            migrationBuilder.AlterColumn<string>(
                name: "search_credited_as",
                schema: "catalog",
                table: "work_contributions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true,
                computedColumnSql: "lower(translate(credited_as, 'İIı', 'iii'))",
                stored: true,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300,
                oldNullable: true,
                oldComputedColumnSql: "lower(credited_as)",
                oldStored: true);

            migrationBuilder.AlterColumn<string>(
                name: "search_title",
                schema: "catalog",
                table: "editions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                computedColumnSql: "lower(translate(printed_title, 'İIı', 'iii'))",
                stored: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true,
                oldComputedColumnSql: "lower(printed_title)",
                oldStored: true);

            migrationBuilder.AlterColumn<string>(
                name: "search_credited_as",
                schema: "catalog",
                table: "edition_contributions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true,
                computedColumnSql: "lower(translate(credited_as, 'İIı', 'iii'))",
                stored: true,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300,
                oldNullable: true,
                oldComputedColumnSql: "lower(credited_as)",
                oldStored: true);

            // Publisher suggestions match on the same folded form, so the
            // prefix index is rebuilt on that expression. The table is being
            // rewritten in this transaction anyway; IF EXISTS also clears an
            // invalid index left by an interrupted concurrent build.
            migrationBuilder.Sql(
                """
                DROP INDEX IF EXISTS catalog.ix_editions_publisher_prefix;
                CREATE INDEX ix_editions_publisher_prefix
                    ON catalog.editions (lower(translate(publisher, 'İIı', 'iii')) text_pattern_ops)
                    WHERE publisher IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "search_value",
                schema: "catalog",
                table: "work_titles",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                computedColumnSql: "lower(value)",
                stored: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true,
                oldComputedColumnSql: "lower(translate(value, 'İIı', 'iii'))",
                oldStored: true);

            migrationBuilder.AlterColumn<string>(
                name: "search_credited_as",
                schema: "catalog",
                table: "work_contributions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true,
                computedColumnSql: "lower(credited_as)",
                stored: true,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300,
                oldNullable: true,
                oldComputedColumnSql: "lower(translate(credited_as, 'İIı', 'iii'))",
                oldStored: true);

            migrationBuilder.AlterColumn<string>(
                name: "search_title",
                schema: "catalog",
                table: "editions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                computedColumnSql: "lower(printed_title)",
                stored: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true,
                oldComputedColumnSql: "lower(translate(printed_title, 'İIı', 'iii'))",
                oldStored: true);

            migrationBuilder.AlterColumn<string>(
                name: "search_credited_as",
                schema: "catalog",
                table: "edition_contributions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true,
                computedColumnSql: "lower(credited_as)",
                stored: true,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300,
                oldNullable: true,
                oldComputedColumnSql: "lower(translate(credited_as, 'İIı', 'iii'))",
                oldStored: true);

            migrationBuilder.Sql(
                """
                DROP INDEX IF EXISTS catalog.ix_editions_publisher_prefix;
                CREATE INDEX ix_editions_publisher_prefix
                    ON catalog.editions (lower(publisher) text_pattern_ops)
                    WHERE publisher IS NOT NULL;
                """);
        }
    }
}
