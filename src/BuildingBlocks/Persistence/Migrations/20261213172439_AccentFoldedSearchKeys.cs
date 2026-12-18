using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <summary>
    /// Search columns fold accented Latin letters to their base letter as
    /// well as Turkish i, matching <c>SearchKey.Fold</c> on the query side.
    /// </summary>
    public partial class AccentFoldedSearchKeys : Migration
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
                computedColumnSql: "lower(translate(value, 'İIıÇçĞğÖöŞşÜüÂâÎîÛûÁáÀàÄäÃãÅåÉéÈèÊêËëÍíÌìÏïÓóÒòÔôÕõÚúÙùÑñ', 'iiiccggoossuuaaiiuuaaaaaaaaaaeeeeeeeeiiiiiioooooooouuuunn'))",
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
                computedColumnSql: "lower(translate(credited_as, 'İIıÇçĞğÖöŞşÜüÂâÎîÛûÁáÀàÄäÃãÅåÉéÈèÊêËëÍíÌìÏïÓóÒòÔôÕõÚúÙùÑñ', 'iiiccggoossuuaaiiuuaaaaaaaaaaeeeeeeeeiiiiiioooooooouuuunn'))",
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
                computedColumnSql: "lower(translate(printed_title, 'İIıÇçĞğÖöŞşÜüÂâÎîÛûÁáÀàÄäÃãÅåÉéÈèÊêËëÍíÌìÏïÓóÒòÔôÕõÚúÙùÑñ', 'iiiccggoossuuaaiiuuaaaaaaaaaaeeeeeeeeiiiiiioooooooouuuunn'))",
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
                computedColumnSql: "lower(translate(credited_as, 'İIıÇçĞğÖöŞşÜüÂâÎîÛûÁáÀàÄäÃãÅåÉéÈèÊêËëÍíÌìÏïÓóÒòÔôÕõÚúÙùÑñ', 'iiiccggoossuuaaiiuuaaaaaaaaaaeeeeeeeeiiiiiioooooooouuuunn'))",
                stored: true,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300,
                oldNullable: true,
                oldComputedColumnSql: "lower(translate(credited_as, 'İIı', 'iii'))",
                oldStored: true);

            // Publisher suggestions use the same folded form; rebuild their
            // prefix index on it.
            migrationBuilder.Sql(
                """
                DROP INDEX IF EXISTS catalog.ix_editions_publisher_prefix;
                CREATE INDEX ix_editions_publisher_prefix
                    ON catalog.editions (lower(translate(publisher, 'İIıÇçĞğÖöŞşÜüÂâÎîÛûÁáÀàÄäÃãÅåÉéÈèÊêËëÍíÌìÏïÓóÒòÔôÕõÚúÙùÑñ', 'iiiccggoossuuaaiiuuaaaaaaaaaaeeeeeeeeiiiiiioooooooouuuunn')) text_pattern_ops)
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
                computedColumnSql: "lower(translate(value, 'İIı', 'iii'))",
                stored: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true,
                oldComputedColumnSql: "lower(translate(value, 'İIıÇçĞğÖöŞşÜüÂâÎîÛûÁáÀàÄäÃãÅåÉéÈèÊêËëÍíÌìÏïÓóÒòÔôÕõÚúÙùÑñ', 'iiiccggoossuuaaiiuuaaaaaaaaaaeeeeeeeeiiiiiioooooooouuuunn'))",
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
                oldComputedColumnSql: "lower(translate(credited_as, 'İIıÇçĞğÖöŞşÜüÂâÎîÛûÁáÀàÄäÃãÅåÉéÈèÊêËëÍíÌìÏïÓóÒòÔôÕõÚúÙùÑñ', 'iiiccggoossuuaaiiuuaaaaaaaaaaeeeeeeeeiiiiiioooooooouuuunn'))",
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
                oldComputedColumnSql: "lower(translate(printed_title, 'İIıÇçĞğÖöŞşÜüÂâÎîÛûÁáÀàÄäÃãÅåÉéÈèÊêËëÍíÌìÏïÓóÒòÔôÕõÚúÙùÑñ', 'iiiccggoossuuaaiiuuaaaaaaaaaaeeeeeeeeiiiiiioooooooouuuunn'))",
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
                oldComputedColumnSql: "lower(translate(credited_as, 'İIıÇçĞğÖöŞşÜüÂâÎîÛûÁáÀàÄäÃãÅåÉéÈèÊêËëÍíÌìÏïÓóÒòÔôÕõÚúÙùÑñ', 'iiiccggoossuuaaiiuuaaaaaaaaaaeeeeeeeeiiiiiioooooooouuuunn'))",
                oldStored: true);

            // Publisher suggestions use the same folded form; rebuild their
            // prefix index on it.
            migrationBuilder.Sql(
                """
                DROP INDEX IF EXISTS catalog.ix_editions_publisher_prefix;
                CREATE INDEX ix_editions_publisher_prefix
                    ON catalog.editions (lower(translate(publisher, 'İIı', 'iii')) text_pattern_ops)
                    WHERE publisher IS NOT NULL;
                """);
        }
    }
}
