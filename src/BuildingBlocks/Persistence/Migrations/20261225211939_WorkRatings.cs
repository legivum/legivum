using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WorkRatings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ratings",
                schema: "reading",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_id = table.Column<Guid>(type: "uuid", nullable: false),
                    half_stars = table.Column<short>(type: "smallint", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reading_ratings", x => x.id);
                    table.CheckConstraint("ck_reading_ratings_half_stars", "half_stars BETWEEN 1 AND 10");
                    table.CheckConstraint("ck_reading_ratings_identity", "account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND work_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_reading_ratings_revision", "revision >= 1");
                    table.CheckConstraint("ck_reading_ratings_timestamps", "created_at <= updated_at");
                });

            migrationBuilder.CreateIndex(
                name: "ux_reading_ratings_account_work",
                schema: "reading",
                table: "ratings",
                columns: new[] { "account_id", "work_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ratings",
                schema: "reading");
        }
    }
}
