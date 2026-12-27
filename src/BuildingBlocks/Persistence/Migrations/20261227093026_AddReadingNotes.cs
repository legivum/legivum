using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReadingNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "notes",
                schema: "reading",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title_snapshot = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    quote = table.Column<string>(type: "character varying(5000)", maxLength: 5000, nullable: true),
                    text = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: true),
                    page = table.Column<int>(type: "integer", nullable: true),
                    search_text = table.Column<string>(type: "text", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reading_notes", x => x.id);
                    table.CheckConstraint("ck_reading_notes_content", "(quote IS NOT NULL OR text IS NOT NULL) AND (quote IS NULL OR char_length(quote) BETWEEN 1 AND 5000) AND (text IS NULL OR char_length(text) BETWEEN 1 AND 10000)");
                    table.CheckConstraint("ck_reading_notes_identity", "id <> '00000000-0000-0000-0000-000000000000'::uuid AND account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND work_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_reading_notes_page", "page IS NULL OR page BETWEEN 1 AND 100000");
                    table.CheckConstraint("ck_reading_notes_revision", "revision >= 1");
                    table.CheckConstraint("ck_reading_notes_timestamps", "created_at <= updated_at");
                    table.CheckConstraint("ck_reading_notes_title_snapshot", "char_length(title_snapshot) BETWEEN 1 AND 500");
                });

            migrationBuilder.CreateIndex(
                name: "ix_reading_notes_account_created",
                schema: "reading",
                table: "notes",
                columns: new[] { "account_id", "created_at", "id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "ix_reading_notes_account_work",
                schema: "reading",
                table: "notes",
                columns: new[] { "account_id", "work_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "notes",
                schema: "reading");
        }
    }
}
