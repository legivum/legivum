using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LocalCatalogMetadataEditing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "revision",
                schema: "catalog",
                table: "library_editions",
                type: "bigint",
                nullable: false,
                defaultValue: 1L);

            migrationBuilder.AddCheckConstraint(
                name: "ck_library_editions_revision",
                schema: "catalog",
                table: "library_editions",
                sql: "revision > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_library_editions_revision",
                schema: "catalog",
                table: "library_editions");

            migrationBuilder.DropColumn(
                name: "revision",
                schema: "catalog",
                table: "library_editions");
        }
    }
}
