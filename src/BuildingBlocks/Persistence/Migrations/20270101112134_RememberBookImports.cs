using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RememberBookImports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "intake");

            migrationBuilder.CreateTable(
                name: "imports",
                schema: "intake",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    library_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    book_count = table.Column<int>(type: "integer", nullable: false),
                    undone_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    kept_count = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_imports", x => x.id);
                    table.CheckConstraint("ck_imports_book_count", "book_count >= 1");
                    table.CheckConstraint("ck_imports_identity", "id <> '00000000-0000-0000-0000-000000000000'::uuid AND library_id <> '00000000-0000-0000-0000-000000000000'::uuid AND account_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_imports_source", "source ~ '^[a-z-]{1,40}$'");
                    table.CheckConstraint("ck_imports_undone", "(undone_at IS NULL AND kept_count IS NULL) OR (undone_at >= created_at AND kept_count IS NOT NULL AND kept_count BETWEEN 0 AND book_count)");
                });

            migrationBuilder.CreateTable(
                name: "import_rows",
                schema: "intake",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    import_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    work_id = table.Column<Guid>(type: "uuid", nullable: true),
                    edition_id = table.Column<Guid>(type: "uuid", nullable: true),
                    catalog_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                    copy_id = table.Column<Guid>(type: "uuid", nullable: true),
                    category_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    new_category_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    reading_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rating_id = table.Column<Guid>(type: "uuid", nullable: true),
                    note_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    list_entry_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_import_rows", x => x.id);
                    table.CheckConstraint("ck_import_rows_adds", "copy_id IS NOT NULL OR reading_id IS NOT NULL OR rating_id IS NOT NULL OR cardinality(note_ids) > 0 OR list_entry_id IS NOT NULL");
                    table.CheckConstraint("ck_import_rows_book", "(copy_id IS NULL AND edition_id IS NULL AND catalog_entry_id IS NULL AND cardinality(category_ids) = 0 AND cardinality(new_category_ids) = 0) OR (copy_id IS NOT NULL AND edition_id IS NOT NULL AND catalog_entry_id IS NOT NULL AND work_id IS NOT NULL)");
                    table.CheckConstraint("ck_import_rows_reading", "work_id IS NOT NULL OR (reading_id IS NULL AND rating_id IS NULL AND cardinality(note_ids) = 0)");
                    table.CheckConstraint("ck_import_rows_title", "char_length(title) BETWEEN 1 AND 500");
                    table.ForeignKey(
                        name: "fk_import_rows_imports_import_id",
                        column: x => x.import_id,
                        principalSchema: "intake",
                        principalTable: "imports",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_import_rows_import_id",
                schema: "intake",
                table: "import_rows",
                column: "import_id");

            migrationBuilder.CreateIndex(
                name: "ix_imports_account_library_created_desc",
                schema: "intake",
                table: "imports",
                columns: new[] { "account_id", "library_id", "created_at" },
                descending: new[] { false, false, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "import_rows",
                schema: "intake");

            migrationBuilder.DropTable(
                name: "imports",
                schema: "intake");
        }
    }
}
