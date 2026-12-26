using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ToReadList : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "planning");

            migrationBuilder.CreateTable(
                name: "lists",
                schema: "planning",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lists", x => x.id);
                    table.CheckConstraint("ck_lists_identity", "account_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_lists_kind", "kind IN ('ToRead')");
                    table.CheckConstraint("ck_lists_revision", "revision >= 1");
                    table.CheckConstraint("ck_lists_timestamps", "created_at <= updated_at");
                });

            migrationBuilder.CreateTable(
                name: "list_entries",
                schema: "planning",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    list_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_id = table.Column<Guid>(type: "uuid", nullable: true),
                    title = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    author = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    position = table.Column<int>(type: "integer", nullable: false),
                    declined_work_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    taken_off_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    taken_off_reason = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    finished_attempt_id = table.Column<Guid>(type: "uuid", nullable: true),
                    creation_request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    creation_fingerprint = table.Column<byte[]>(type: "bytea", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_list_entries", x => x.id);
                    table.CheckConstraint("ck_list_entries_author", "author IS NULL OR (char_length(author) BETWEEN 1 AND 300 AND author = btrim(author) AND author !~ E'[\\r\\n]')");
                    table.CheckConstraint("ck_list_entries_declined_works", "cardinality(declined_work_ids) <= 50");
                    table.CheckConstraint("ck_list_entries_identity", "(work_id IS NULL OR work_id <> '00000000-0000-0000-0000-000000000000'::uuid) AND creation_request_id <> '00000000-0000-0000-0000-000000000000'::uuid AND octet_length(creation_fingerprint) = 32");
                    table.CheckConstraint("ck_list_entries_note", "note IS NULL OR char_length(note) BETWEEN 1 AND 500");
                    table.CheckConstraint("ck_list_entries_position", "position >= 1");
                    table.CheckConstraint("ck_list_entries_revision", "revision >= 1");
                    table.CheckConstraint("ck_list_entries_taken_off", "(taken_off_at IS NULL AND taken_off_reason IS NULL AND finished_attempt_id IS NULL) OR (taken_off_at IS NOT NULL AND taken_off_reason = 'Removed' AND finished_attempt_id IS NULL) OR (taken_off_at IS NOT NULL AND taken_off_reason = 'Finished' AND finished_attempt_id IS NOT NULL)");
                    table.CheckConstraint("ck_list_entries_timestamps", "created_at <= updated_at");
                    table.CheckConstraint("ck_list_entries_title", "char_length(title) BETWEEN 1 AND 500 AND title = btrim(title) AND title !~ E'[\\r\\n]'");
                    table.ForeignKey(
                        name: "fk_list_entries_lists_list_id",
                        column: x => x.list_id,
                        principalSchema: "planning",
                        principalTable: "lists",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_list_entries_list_position",
                schema: "planning",
                table: "list_entries",
                columns: new[] { "list_id", "position", "id" },
                filter: "taken_off_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_list_entries_list_taken_off",
                schema: "planning",
                table: "list_entries",
                columns: new[] { "list_id", "taken_off_at" },
                filter: "taken_off_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_list_entries_list_creation_request",
                schema: "planning",
                table: "list_entries",
                columns: new[] { "list_id", "creation_request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_list_entries_list_work",
                schema: "planning",
                table: "list_entries",
                columns: new[] { "list_id", "work_id" },
                unique: true,
                filter: "work_id IS NOT NULL AND taken_off_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_lists_account_to_read",
                schema: "planning",
                table: "lists",
                column: "account_id",
                unique: true,
                filter: "kind = 'ToRead'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "list_entries",
                schema: "planning");

            migrationBuilder.DropTable(
                name: "lists",
                schema: "planning");
        }
    }
}
