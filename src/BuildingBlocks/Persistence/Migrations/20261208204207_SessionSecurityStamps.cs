using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <summary>
    /// Binds every session to the account security stamp it was created under,
    /// so rotating the stamp (a password reset) ends all of them.
    /// </summary>
    public partial class SessionSecurityStamps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "security_stamp",
                schema: "identity",
                table: "web_sessions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // Existing sessions keep working: they take the account's current
            // stamp, which only a later password reset changes.
            migrationBuilder.Sql(
                """
                UPDATE identity.web_sessions AS session
                SET security_stamp = account.security_stamp
                FROM identity.accounts AS account
                WHERE account.id = session.account_id;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_web_sessions_security_stamp",
                schema: "identity",
                table: "web_sessions",
                sql: "security_stamp <> '00000000-0000-0000-0000-000000000000'::uuid");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_web_sessions_security_stamp",
                schema: "identity",
                table: "web_sessions");

            migrationBuilder.DropColumn(
                name: "security_stamp",
                schema: "identity",
                table: "web_sessions");
        }
    }
}
