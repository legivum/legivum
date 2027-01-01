using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Subcategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_category_plans_book_count",
                schema: "libraries",
                table: "category_plans");

            migrationBuilder.AddColumn<Guid>(
                name: "parent_id",
                schema: "libraries",
                table: "categories",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_category_plans_book_count",
                schema: "libraries",
                table: "category_plans",
                sql: "book_count BETWEEN 0 AND 200");

            migrationBuilder.CreateIndex(
                name: "ix_categories_parent_library",
                schema: "libraries",
                table: "categories",
                columns: new[] { "parent_id", "library_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_categories_parent",
                schema: "libraries",
                table: "categories",
                sql: "parent_id <> id");

            migrationBuilder.AddForeignKey(
                name: "fk_categories_categories_parent_library",
                schema: "libraries",
                table: "categories",
                columns: new[] { "parent_id", "library_id" },
                principalSchema: "libraries",
                principalTable: "categories",
                principalColumns: new[] { "id", "library_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_categories_categories_parent_library",
                schema: "libraries",
                table: "categories");

            migrationBuilder.DropCheckConstraint(
                name: "ck_category_plans_book_count",
                schema: "libraries",
                table: "category_plans");

            migrationBuilder.DropIndex(
                name: "ix_categories_parent_library",
                schema: "libraries",
                table: "categories");

            migrationBuilder.DropCheckConstraint(
                name: "ck_categories_parent",
                schema: "libraries",
                table: "categories");

            migrationBuilder.DropColumn(
                name: "parent_id",
                schema: "libraries",
                table: "categories");

            migrationBuilder.AddCheckConstraint(
                name: "ck_category_plans_book_count",
                schema: "libraries",
                table: "category_plans",
                sql: "book_count BETWEEN 1 AND 200");
        }
    }
}
