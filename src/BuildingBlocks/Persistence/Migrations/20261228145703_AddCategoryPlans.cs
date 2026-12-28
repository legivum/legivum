using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCategoryPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "category_plans",
                schema: "libraries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    library_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    credential_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    content = table.Column<string>(type: "jsonb", nullable: false),
                    book_count = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    carried_out_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    undone_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_category_plans", x => x.id);
                    table.CheckConstraint("ck_category_plans_book_count", "book_count BETWEEN 1 AND 200");
                    table.CheckConstraint("ck_category_plans_timestamps", "created_at < expires_at AND (carried_out_at IS NULL OR (carried_out_at >= created_at AND carried_out_at < expires_at)) AND (undone_at IS NULL OR (carried_out_at IS NOT NULL AND undone_at >= carried_out_at))");
                    table.CheckConstraint("ck_category_plans_token_hash", "octet_length(token_hash) = 32");
                    table.ForeignKey(
                        name: "fk_category_plans_libraries_library_id",
                        column: x => x.library_id,
                        principalSchema: "libraries",
                        principalTable: "libraries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_category_plans_account_id",
                schema: "libraries",
                table: "category_plans",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_category_plans_library_id",
                schema: "libraries",
                table: "category_plans",
                column: "library_id");

            migrationBuilder.CreateIndex(
                name: "ux_category_plans_token_hash",
                schema: "libraries",
                table: "category_plans",
                column: "token_hash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "category_plans",
                schema: "libraries");
        }
    }
}
