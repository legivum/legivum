using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReadingGoals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "reading_goals",
                schema: "planning",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metric = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    period = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    target = table.Column<int>(type: "integer", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reading_goals", x => x.id);
                    table.CheckConstraint("ck_reading_goals_identity", "account_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_reading_goals_metric", "metric IN ('FinishedBooks')");
                    table.CheckConstraint("ck_reading_goals_period", "period IN ('Year')");
                    table.CheckConstraint("ck_reading_goals_revision", "revision >= 1");
                    table.CheckConstraint("ck_reading_goals_target", "target BETWEEN 1 AND 1000");
                    table.CheckConstraint("ck_reading_goals_timestamps", "created_at <= updated_at");
                    table.CheckConstraint("ck_reading_goals_year", "year BETWEEN 1900 AND 9999");
                });

            migrationBuilder.CreateIndex(
                name: "ux_reading_goals_account_metric_year",
                schema: "planning",
                table: "reading_goals",
                columns: new[] { "account_id", "metric", "year" },
                unique: true,
                filter: "period = 'Year'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "reading_goals",
                schema: "planning");
        }
    }
}
