using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
#pragma warning disable CA1861 // EF generates inline migration metadata arrays.

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LibrariesFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "libraries");

            migrationBuilder.AddColumn<string>(
                name: "authorization_summary",
                schema: "identity",
                table: "security_audit_events",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "library_id",
                schema: "identity",
                table: "security_audit_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "resource_id",
                schema: "identity",
                table: "security_audit_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "resource_type",
                schema: "identity",
                table: "security_audit_events",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "libraries",
                schema: "libraries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_by_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    creation_request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_libraries", x => x.id);
                    table.CheckConstraint("ck_libraries_description", "description IS NULL OR char_length(description) <= 2000");
                    table.CheckConstraint("ck_libraries_name", "char_length(name) BETWEEN 1 AND 120 AND btrim(name) <> '' AND name !~ E'[\\r\\n]'");
                    table.CheckConstraint("ck_libraries_timestamps", "created_at <= updated_at");
                });

            migrationBuilder.CreateTable(
                name: "library_memberships",
                schema: "libraries",
                columns: table => new
                {
                    library_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    joined_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_library_memberships", x => new { x.library_id, x.account_id });
                    table.CheckConstraint("ck_library_memberships_role", "role IN ('Owner', 'Admin', 'Editor', 'Viewer')");
                    table.ForeignKey(
                        name: "fk_library_memberships_libraries_library_id",
                        column: x => x.library_id,
                        principalSchema: "libraries",
                        principalTable: "libraries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Cross-module account references are migration-owned so the
            // Libraries EF model does not depend on IdentityAccess entities.
            migrationBuilder.AddForeignKey(
                name: "fk_libraries_accounts_created_by_account_id",
                schema: "libraries",
                table: "libraries",
                column: "created_by_account_id",
                principalSchema: "identity",
                principalTable: "accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_library_memberships_accounts_account_id",
                schema: "libraries",
                table: "library_memberships",
                column: "account_id",
                principalSchema: "identity",
                principalTable: "accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.CreateIndex(
                name: "ix_security_audit_events_library_id_occurred_at",
                schema: "identity",
                table: "security_audit_events",
                columns: new[] { "library_id", "occurred_at" },
                filter: "library_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_security_audit_events_library_membership_target",
                schema: "identity",
                table: "security_audit_events",
                sql: "event <> 'LibraryMembershipChanged' OR (resource_type IS NOT NULL AND resource_type = 'Library' AND resource_id IS NOT NULL AND library_id IS NOT NULL AND resource_id = library_id AND authorization_summary IS NOT NULL AND authorization_summary = 'Owner')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_security_audit_events_resource_target",
                schema: "identity",
                table: "security_audit_events",
                sql: "(resource_type IS NULL AND resource_id IS NULL AND library_id IS NULL AND authorization_summary IS NULL) OR (resource_type <> '' AND resource_id IS NOT NULL AND library_id IS NOT NULL AND authorization_summary <> '')");

            migrationBuilder.CreateIndex(
                name: "ux_libraries_creator_request",
                schema: "libraries",
                table: "libraries",
                columns: new[] { "created_by_account_id", "creation_request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_library_memberships_account_cursor",
                schema: "libraries",
                table: "library_memberships",
                columns: new[] { "account_id", "joined_at", "library_id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "ux_library_memberships_owner",
                schema: "libraries",
                table: "library_memberships",
                column: "library_id",
                unique: true,
                filter: "role = 'Owner'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "library_memberships",
                schema: "libraries");

            migrationBuilder.DropTable(
                name: "libraries",
                schema: "libraries");

            migrationBuilder.DropIndex(
                name: "ix_security_audit_events_library_id_occurred_at",
                schema: "identity",
                table: "security_audit_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_security_audit_events_library_membership_target",
                schema: "identity",
                table: "security_audit_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_security_audit_events_resource_target",
                schema: "identity",
                table: "security_audit_events");

            migrationBuilder.DropColumn(
                name: "authorization_summary",
                schema: "identity",
                table: "security_audit_events");

            migrationBuilder.DropColumn(
                name: "library_id",
                schema: "identity",
                table: "security_audit_events");

            migrationBuilder.DropColumn(
                name: "resource_id",
                schema: "identity",
                table: "security_audit_events");

            migrationBuilder.DropColumn(
                name: "resource_type",
                schema: "identity",
                table: "security_audit_events");
        }
    }
}
#pragma warning restore CA1861
