using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BookCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "categories",
                schema: "libraries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    library_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    subject = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    search_name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true, computedColumnSql: "lower(translate(name, 'İIıÇçĞğÖöŞşÜüÂâÎîÛûÁáÀàÄäÃãÅåÉéÈèÊêËëÍíÌìÏïÓóÒòÔôÕõÚúÙùÑñ', 'iiiccggoossuuaaiiuuaaaaaaaaaaeeeeeeeeiiiiiioooooooouuuunn'))", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_categories", x => x.id);
                    table.UniqueConstraint("ak_categories_id_library_id", x => new { x.id, x.library_id });
                    table.CheckConstraint("ck_categories_name", "char_length(name) BETWEEN 1 AND 80 AND name = btrim(name) AND name !~ '[[:cntrl:]]'");
                    table.CheckConstraint("ck_categories_subject", "subject IS NULL OR subject ~ '^[a-z]+(-[a-z]+)*$'");
                    table.CheckConstraint("ck_categories_timestamps", "created_at <= updated_at");
                    table.ForeignKey(
                        name: "fk_categories_libraries_library_id",
                        column: x => x.library_id,
                        principalSchema: "libraries",
                        principalTable: "libraries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "book_categories",
                schema: "libraries",
                columns: table => new
                {
                    catalog_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    library_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_book_categories", x => new { x.catalog_entry_id, x.category_id });
                    table.ForeignKey(
                        name: "fk_book_categories_categories_category_library",
                        columns: x => new { x.category_id, x.library_id },
                        principalSchema: "libraries",
                        principalTable: "categories",
                        principalColumns: new[] { "id", "library_id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_book_categories_library_editions_entry_library",
                        columns: x => new { x.catalog_entry_id, x.library_id },
                        principalSchema: "catalog",
                        principalTable: "library_editions",
                        principalColumns: new[] { "id", "library_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_book_categories_category_library",
                schema: "libraries",
                table: "book_categories",
                columns: new[] { "category_id", "library_id" });

            migrationBuilder.CreateIndex(
                name: "ix_book_categories_entry_library",
                schema: "libraries",
                table: "book_categories",
                columns: new[] { "catalog_entry_id", "library_id" });

            migrationBuilder.CreateIndex(
                name: "ux_categories_library_search_name",
                schema: "libraries",
                table: "categories",
                columns: new[] { "library_id", "search_name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "book_categories",
                schema: "libraries");

            migrationBuilder.DropTable(
                name: "categories",
                schema: "libraries");
        }
    }
}
