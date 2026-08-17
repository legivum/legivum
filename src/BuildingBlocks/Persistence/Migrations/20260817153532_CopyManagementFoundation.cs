using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CopyManagementFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_copies_state",
                schema: "libraries",
                table: "copies");

            migrationBuilder.AddColumn<DateOnly>(
                name: "acquired_on",
                schema: "libraries",
                table: "copies",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "acquisition_source",
                schema: "libraries",
                table: "copies",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "archived_at",
                schema: "libraries",
                table: "copies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "archived_by_account_id",
                schema: "libraries",
                table: "copies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "condition",
                schema: "libraries",
                table: "copies",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "location_id",
                schema: "libraries",
                table: "copies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "note",
                schema: "libraries",
                table: "copies",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "revision",
                schema: "libraries",
                table: "copies",
                type: "bigint",
                nullable: false,
                defaultValue: 1L);

            migrationBuilder.AddUniqueConstraint(
                name: "ak_copies_id_library_id",
                schema: "libraries",
                table: "copies",
                columns: new[] { "id", "library_id" });

            migrationBuilder.CreateTable(
                name: "locations",
                schema: "libraries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    library_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    depth = table.Column<int>(type: "integer", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    created_by_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    creation_request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_fingerprint = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_locations", x => x.id);
                    table.UniqueConstraint("ak_locations_id_library_id", x => new { x.id, x.library_id });
                    table.CheckConstraint("ck_locations_fingerprint", "octet_length(request_fingerprint) = 32");
                    table.CheckConstraint("ck_locations_name", "char_length(name) BETWEEN 1 AND 120 AND name = btrim(name) AND position(chr(10) in name) = 0 AND position(chr(13) in name) = 0");
                    table.CheckConstraint("ck_locations_parent_depth", "(depth = 0 AND parent_location_id IS NULL) OR (depth BETWEEN 1 AND 16 AND parent_location_id IS NOT NULL)");
                    table.CheckConstraint("ck_locations_sort_order", "sort_order >= 0");
                    table.CheckConstraint("ck_locations_timestamps", "created_at <= updated_at");
                    table.CheckConstraint("ck_locations_type", "type IS NULL OR (char_length(type) BETWEEN 1 AND 40 AND type = btrim(type) AND position(chr(10) in type) = 0 AND position(chr(13) in type) = 0)");
                    table.ForeignKey(
                        name: "fk_locations_accounts_created_by_account_id",
                        column: x => x.created_by_account_id,
                        principalSchema: "identity",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_locations_libraries_library_id",
                        column: x => x.library_id,
                        principalSchema: "libraries",
                        principalTable: "libraries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_locations_parent_library",
                        columns: x => new { x.parent_location_id, x.library_id },
                        principalSchema: "libraries",
                        principalTable: "locations",
                        principalColumns: new[] { "id", "library_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "copy_location_history",
                schema: "libraries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    copy_id = table.Column<Guid>(type: "uuid", nullable: false),
                    library_id = table.Column<Guid>(type: "uuid", nullable: false),
                    previous_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    new_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    moved_by_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    copy_revision = table.Column<long>(type: "bigint", nullable: false),
                    moved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_copy_location_history", x => x.id);
                    table.CheckConstraint("ck_copy_location_history_changed", "previous_location_id IS DISTINCT FROM new_location_id");
                    table.CheckConstraint("ck_copy_location_history_revision", "copy_revision >= 2");
                    table.ForeignKey(
                        name: "fk_copy_location_history_accounts_moved_by_account_id",
                        column: x => x.moved_by_account_id,
                        principalSchema: "identity",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_copy_location_history_copies_copy_library",
                        columns: x => new { x.copy_id, x.library_id },
                        principalSchema: "libraries",
                        principalTable: "copies",
                        principalColumns: new[] { "id", "library_id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_copy_location_history_new_location_library",
                        columns: x => new { x.new_location_id, x.library_id },
                        principalSchema: "libraries",
                        principalTable: "locations",
                        principalColumns: new[] { "id", "library_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_copy_location_history_previous_location_library",
                        columns: x => new { x.previous_location_id, x.library_id },
                        principalSchema: "libraries",
                        principalTable: "locations",
                        principalColumns: new[] { "id", "library_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_copies_archived_by_account_id",
                schema: "libraries",
                table: "copies",
                column: "archived_by_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_copies_location_library",
                schema: "libraries",
                table: "copies",
                columns: new[] { "location_id", "library_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_copies_acquisition_source",
                schema: "libraries",
                table: "copies",
                sql: "acquisition_source IS NULL OR (char_length(acquisition_source) BETWEEN 1 AND 200 AND acquisition_source = btrim(acquisition_source) AND position(chr(10) in acquisition_source) = 0 AND position(chr(13) in acquisition_source) = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_copies_archive_state",
                schema: "libraries",
                table: "copies",
                sql: "state NOT IN ('Active', 'Archived') OR (state = 'Active' AND archived_at IS NULL AND archived_by_account_id IS NULL) OR (state = 'Archived' AND archived_at IS NOT NULL AND archived_by_account_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_copies_condition",
                schema: "libraries",
                table: "copies",
                sql: "condition IS NULL OR (char_length(condition) BETWEEN 1 AND 120 AND condition = btrim(condition) AND position(chr(10) in condition) = 0 AND position(chr(13) in condition) = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_copies_note",
                schema: "libraries",
                table: "copies",
                sql: "note IS NULL OR char_length(note) BETWEEN 1 AND 2000");

            migrationBuilder.AddCheckConstraint(
                name: "ck_copies_revision",
                schema: "libraries",
                table: "copies",
                sql: "revision >= 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_copies_state",
                schema: "libraries",
                table: "copies",
                sql: "state IN ('Active', 'Archived')");

            migrationBuilder.CreateIndex(
                name: "ix_copy_location_history_copy_moved_desc",
                schema: "libraries",
                table: "copy_location_history",
                columns: new[] { "copy_id", "library_id", "moved_at", "id" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "ix_copy_location_history_moved_by_account_id",
                schema: "libraries",
                table: "copy_location_history",
                column: "moved_by_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_copy_location_history_new_location_library",
                schema: "libraries",
                table: "copy_location_history",
                columns: new[] { "new_location_id", "library_id" });

            migrationBuilder.CreateIndex(
                name: "ix_copy_location_history_previous_location_library",
                schema: "libraries",
                table: "copy_location_history",
                columns: new[] { "previous_location_id", "library_id" });

            migrationBuilder.CreateIndex(
                name: "ix_locations_created_by_account_id",
                schema: "libraries",
                table: "locations",
                column: "created_by_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_locations_library_parent_order",
                schema: "libraries",
                table: "locations",
                columns: new[] { "library_id", "parent_location_id", "sort_order", "name", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_locations_parent_library",
                schema: "libraries",
                table: "locations",
                columns: new[] { "parent_location_id", "library_id" });

            migrationBuilder.CreateIndex(
                name: "ux_locations_creator_request",
                schema: "libraries",
                table: "locations",
                columns: new[] { "created_by_account_id", "creation_request_id" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_copies_accounts_archived_by_account_id",
                schema: "libraries",
                table: "copies",
                column: "archived_by_account_id",
                principalSchema: "identity",
                principalTable: "accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_copies_locations_location_library",
                schema: "libraries",
                table: "copies",
                columns: new[] { "location_id", "library_id" },
                principalSchema: "libraries",
                principalTable: "locations",
                principalColumns: new[] { "id", "library_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_copies_accounts_archived_by_account_id",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropForeignKey(
                name: "fk_copies_locations_location_library",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropTable(
                name: "copy_location_history",
                schema: "libraries");

            migrationBuilder.DropTable(
                name: "locations",
                schema: "libraries");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_copies_id_library_id",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropIndex(
                name: "ix_copies_archived_by_account_id",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropIndex(
                name: "ix_copies_location_library",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropCheckConstraint(
                name: "ck_copies_acquisition_source",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropCheckConstraint(
                name: "ck_copies_archive_state",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropCheckConstraint(
                name: "ck_copies_condition",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropCheckConstraint(
                name: "ck_copies_note",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropCheckConstraint(
                name: "ck_copies_revision",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropCheckConstraint(
                name: "ck_copies_state",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropColumn(
                name: "acquired_on",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropColumn(
                name: "acquisition_source",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropColumn(
                name: "archived_at",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropColumn(
                name: "archived_by_account_id",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropColumn(
                name: "condition",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropColumn(
                name: "location_id",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropColumn(
                name: "note",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropColumn(
                name: "revision",
                schema: "libraries",
                table: "copies");

            migrationBuilder.AddCheckConstraint(
                name: "ck_copies_state",
                schema: "libraries",
                table: "copies",
                sql: "state = 'Active'");
        }
    }
}
