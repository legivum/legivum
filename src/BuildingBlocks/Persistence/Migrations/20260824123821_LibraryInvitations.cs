using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LibraryInvitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_security_audit_events_library_membership_target",
                schema: "identity",
                table: "security_audit_events");

            migrationBuilder.CreateTable(
                name: "library_invitations",
                schema: "libraries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    library_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issuer_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    allows_account_creation = table.Column<bool>(type: "boolean", nullable: false),
                    credential_hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                    credential_version = table.Column<short>(type: "smallint", nullable: false),
                    creation_request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    consumed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_library_invitations", x => x.id);
                    table.CheckConstraint("ck_library_invitations_credential", "octet_length(credential_hash) = 32 AND credential_version > 0");
                    table.CheckConstraint("ck_library_invitations_identity", "library_id <> '00000000-0000-0000-0000-000000000000'::uuid AND issuer_account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND creation_request_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_library_invitations_lifecycle", "created_at <= updated_at AND created_at < expires_at AND (consumed_at IS NULL OR (consumed_at >= created_at AND consumed_at <= updated_at AND consumed_at < expires_at)) AND (revoked_at IS NULL OR (revoked_at >= created_at AND revoked_at <= updated_at AND revoked_at < expires_at)) AND NOT (consumed_at IS NOT NULL AND revoked_at IS NOT NULL)");
                    table.CheckConstraint("ck_library_invitations_revision", "revision > 0");
                    table.CheckConstraint("ck_library_invitations_role", "role IN ('Admin', 'Editor', 'Viewer')");
                    table.ForeignKey(
                        name: "fk_library_invitations_accounts_issuer_account_id",
                        column: x => x.issuer_account_id,
                        principalSchema: "identity",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_library_invitations_libraries_library_id",
                        column: x => x.library_id,
                        principalSchema: "libraries",
                        principalTable: "libraries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_security_audit_events_invited_account_target",
                schema: "identity",
                table: "security_audit_events",
                sql: "event <> 'InvitedAccountCreated' OR (resource_type IS NOT NULL AND resource_type = 'Account' AND resource_id IS NOT NULL AND library_id IS NOT NULL AND authorization_summary IS NOT NULL AND authorization_summary IN ('Admin', 'Editor', 'Viewer'))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_security_audit_events_library_invitation_target",
                schema: "identity",
                table: "security_audit_events",
                sql: "event <> 'LibraryInvitationChanged' OR (resource_type IS NOT NULL AND resource_type = 'LibraryInvitation' AND resource_id IS NOT NULL AND library_id IS NOT NULL AND authorization_summary IS NOT NULL AND authorization_summary IN ('Admin', 'Editor', 'Viewer'))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_security_audit_events_library_membership_target",
                schema: "identity",
                table: "security_audit_events",
                sql: "event <> 'LibraryMembershipChanged' OR (resource_type IS NOT NULL AND resource_type = 'Library' AND resource_id IS NOT NULL AND library_id IS NOT NULL AND resource_id = library_id AND authorization_summary IS NOT NULL AND authorization_summary IN ('Owner', 'Admin', 'Editor', 'Viewer'))");

            migrationBuilder.CreateIndex(
                name: "ix_library_invitations_issuer_account_id",
                schema: "libraries",
                table: "library_invitations",
                column: "issuer_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_library_invitations_pending_cursor",
                schema: "libraries",
                table: "library_invitations",
                columns: new[] { "library_id", "created_at", "id" },
                descending: new[] { false, true, true },
                filter: "consumed_at IS NULL AND revoked_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_library_invitations_credential_hash",
                schema: "libraries",
                table: "library_invitations",
                column: "credential_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_library_invitations_issuer_request",
                schema: "libraries",
                table: "library_invitations",
                columns: new[] { "library_id", "issuer_account_id", "creation_request_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "library_invitations",
                schema: "libraries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_security_audit_events_invited_account_target",
                schema: "identity",
                table: "security_audit_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_security_audit_events_library_invitation_target",
                schema: "identity",
                table: "security_audit_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_security_audit_events_library_membership_target",
                schema: "identity",
                table: "security_audit_events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_security_audit_events_library_membership_target",
                schema: "identity",
                table: "security_audit_events",
                sql: "event <> 'LibraryMembershipChanged' OR (resource_type IS NOT NULL AND resource_type = 'Library' AND resource_id IS NOT NULL AND library_id IS NOT NULL AND resource_id = library_id AND authorization_summary IS NOT NULL AND authorization_summary = 'Owner')");
        }
    }
}
