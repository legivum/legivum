using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssistantAccessKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_security_audit_events_resource_target",
                schema: "identity",
                table: "security_audit_events");

            migrationBuilder.CreateTable(
                name: "access_keys",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_id = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    secret_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    hash_version = table.Column<short>(type: "smallint", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    permissions = table.Column<string[]>(type: "text[]", nullable: false),
                    security_stamp = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_access_keys", x => x.id);
                    table.CheckConstraint("ck_access_keys_name", "btrim(name) <> ''");
                    table.CheckConstraint("ck_access_keys_permissions", "cardinality(permissions) > 0");
                    table.CheckConstraint("ck_access_keys_public_id", "public_id ~ '^[0-9a-f]{16}$'");
                    table.CheckConstraint("ck_access_keys_secret_hash", "octet_length(secret_hash) = 32 AND hash_version > 0");
                    table.CheckConstraint("ck_access_keys_security_stamp", "security_stamp <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_access_keys_timestamps", "created_at < expires_at AND (last_used_at IS NULL OR last_used_at >= created_at) AND (revoked_at IS NULL OR revoked_at >= created_at)");
                    table.ForeignKey(
                        name: "fk_access_keys_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "identity",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_security_audit_events_resource_target",
                schema: "identity",
                table: "security_audit_events",
                sql: "(resource_type IS NULL AND resource_id IS NULL AND library_id IS NULL AND authorization_summary IS NULL) OR (resource_type <> '' AND resource_id IS NOT NULL AND authorization_summary <> '' AND (library_id IS NOT NULL) = (resource_type <> 'AccessKey'))");

            migrationBuilder.CreateIndex(
                name: "ix_access_keys_account_id_created_at",
                schema: "identity",
                table: "access_keys",
                columns: new[] { "account_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ux_access_keys_public_id",
                schema: "identity",
                table: "access_keys",
                column: "public_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "access_keys",
                schema: "identity");

            migrationBuilder.DropCheckConstraint(
                name: "ck_security_audit_events_resource_target",
                schema: "identity",
                table: "security_audit_events");

            // The narrower rule has no place for a key, so its audit entries keep
            // the event and lose the reference to a record that is gone.
            migrationBuilder.Sql(
                """
                UPDATE identity.security_audit_events
                SET resource_type = NULL, resource_id = NULL, authorization_summary = NULL
                WHERE resource_type = 'AccessKey';
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_security_audit_events_resource_target",
                schema: "identity",
                table: "security_audit_events",
                sql: "(resource_type IS NULL AND resource_id IS NULL AND library_id IS NULL AND authorization_summary IS NULL) OR (resource_type <> '' AND resource_id IS NOT NULL AND library_id IS NOT NULL AND authorization_summary <> '')");
        }
    }
}
