using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CoverOperationResultDesigns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "result_design",
                schema: "media",
                table: "cover_operations",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_cover_operations_result_design",
                schema: "media",
                table: "cover_operations",
                sql: "result_design IS NULL OR result_design ~ '^(classic|band|rules|minimal):([0-9]|1[0-5])$'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_cover_operations_result_design",
                schema: "media",
                table: "cover_operations");

            migrationBuilder.DropColumn(
                name: "result_design",
                schema: "media",
                table: "cover_operations");
        }
    }
}
