using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RememberPhoneCopies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "phone_copy_id",
                schema: "libraries",
                table: "libraries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_libraries_phone_copy",
                schema: "libraries",
                table: "libraries",
                sql: "phone_copy_id <> '00000000-0000-0000-0000-000000000000'::uuid");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_libraries_phone_copy",
                schema: "libraries",
                table: "libraries");

            migrationBuilder.DropColumn(
                name: "phone_copy_id",
                schema: "libraries",
                table: "libraries");
        }
    }
}
