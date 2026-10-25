using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PrivateBookCovers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "media");

            migrationBuilder.CreateTable(
                name: "cover_objects",
                schema: "media",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    bytes = table.Column<int>(type: "integer", nullable: false),
                    input_bytes = table.Column<int>(type: "integer", nullable: false),
                    width = table.Column<int>(type: "integer", nullable: false),
                    height = table.Column<int>(type: "integer", nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cover_objects", x => x.id);
                    table.CheckConstraint("ck_cover_objects_bytes", "bytes BETWEEN 1 AND 1048576 AND input_bytes BETWEEN 1 AND 8388608");
                    table.CheckConstraint("ck_cover_objects_dimensions", "width BETWEEN 1 AND 1600 AND height BETWEEN 1 AND 1600");
                    table.CheckConstraint("ck_cover_objects_identity", "id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_cover_objects_sha256", "sha256 ~ '^[0-9a-f]{64}$'");
                    table.CheckConstraint("ck_cover_objects_state", "state IN ('Ready', 'PendingDelete')");
                });

            migrationBuilder.CreateTable(
                name: "book_covers",
                schema: "media",
                columns: table => new
                {
                    library_id = table.Column<Guid>(type: "uuid", nullable: false),
                    catalog_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    object_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_book_covers", x => new { x.library_id, x.catalog_entry_id });
                    table.CheckConstraint("ck_book_covers_revision", "revision > 0");
                    table.ForeignKey(
                        name: "fk_book_covers_cover_objects_object_id",
                        column: x => x.object_id,
                        principalSchema: "media",
                        principalTable: "cover_objects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_book_covers_library_editions_entry_library",
                        columns: x => new { x.catalog_entry_id, x.library_id },
                        principalSchema: "catalog",
                        principalTable: "library_editions",
                        principalColumns: new[] { "id", "library_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cover_operations",
                schema: "media",
                columns: table => new
                {
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    library_id = table.Column<Guid>(type: "uuid", nullable: false),
                    catalog_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    result_revision = table.Column<long>(type: "bigint", nullable: false),
                    result_present = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cover_operations", x => new { x.account_id, x.operation_id });
                    table.CheckConstraint("ck_cover_operations_fingerprint", "fingerprint ~ '^[0-9a-f]{64}$'");
                    table.CheckConstraint("ck_cover_operations_identity", "account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND operation_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_cover_operations_revision", "result_revision > 0");
                    table.ForeignKey(
                        name: "fk_cover_operations_book_covers_resource",
                        columns: x => new { x.library_id, x.catalog_entry_id },
                        principalSchema: "media",
                        principalTable: "book_covers",
                        principalColumns: new[] { "library_id", "catalog_entry_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_book_covers_catalog_entry_id_library_id",
                schema: "media",
                table: "book_covers",
                columns: new[] { "catalog_entry_id", "library_id" });

            migrationBuilder.CreateIndex(
                name: "ux_book_covers_object_id",
                schema: "media",
                table: "book_covers",
                column: "object_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cover_objects_cleanup",
                schema: "media",
                table: "cover_objects",
                columns: new[] { "state", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_cover_operations_library_id_catalog_entry_id",
                schema: "media",
                table: "cover_operations",
                columns: new[] { "library_id", "catalog_entry_id" });

            migrationBuilder.CreateIndex(
                name: "ix_cover_operations_retention",
                schema: "media",
                table: "cover_operations",
                column: "created_at");

            // PostgreSQL enforces the cross-row state invariant at COMMIT, so
            // replacing a reference and retiring its old object can be ordered
            // safely by EF without ever committing a reference to retired data.
            migrationBuilder.Sql("""
                CREATE FUNCTION media.assert_book_cover_ready() RETURNS trigger
                LANGUAGE plpgsql AS $function$
                BEGIN
                    IF TG_TABLE_NAME = 'book_covers' THEN
                        IF EXISTS (
                            SELECT 1 FROM media.book_covers c
                            JOIN media.cover_objects o ON o.id = c.object_id
                            WHERE c.library_id = NEW.library_id
                              AND c.catalog_entry_id = NEW.catalog_entry_id
                              AND o.state <> 'Ready'
                        ) THEN
                            RAISE EXCEPTION 'A book cover must reference a ready object.' USING ERRCODE = '23514';
                        END IF;
                    ELSE
                        IF EXISTS (
                            SELECT 1 FROM media.book_covers c
                            JOIN media.cover_objects o ON o.id = c.object_id
                            WHERE o.id = NEW.id AND o.state <> 'Ready'
                        ) THEN
                            RAISE EXCEPTION 'A referenced cover object cannot be retired.' USING ERRCODE = '23514';
                        END IF;
                    END IF;
                    RETURN NULL;
                END;
                $function$;
                CREATE CONSTRAINT TRIGGER book_cover_ready
                    AFTER INSERT OR UPDATE ON media.book_covers
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW
                    EXECUTE FUNCTION media.assert_book_cover_ready();
                CREATE CONSTRAINT TRIGGER referenced_cover_ready
                    AFTER UPDATE ON media.cover_objects
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW
                    EXECUTE FUNCTION media.assert_book_cover_ready();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER referenced_cover_ready ON media.cover_objects;
                DROP TRIGGER book_cover_ready ON media.book_covers;
                DROP FUNCTION media.assert_book_cover_ready();
                """);
            migrationBuilder.DropTable(
                name: "cover_operations",
                schema: "media");

            migrationBuilder.DropTable(
                name: "book_covers",
                schema: "media");

            migrationBuilder.DropTable(
                name: "cover_objects",
                schema: "media");
        }
    }
}
