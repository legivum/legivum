using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CopyBindings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "binding",
                schema: "libraries",
                table: "copies",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_copies_binding",
                schema: "libraries",
                table: "copies",
                sql: "binding IS NULL OR (catalog_format = 'Print' AND binding IN ('Paperback', 'Hardcover', 'HardcoverWithJacket', 'Leather', 'Spiral'))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_copies_binding",
                schema: "libraries",
                table: "copies");

            migrationBuilder.DropColumn(
                name: "binding",
                schema: "libraries",
                table: "copies");
        }
    }
}
