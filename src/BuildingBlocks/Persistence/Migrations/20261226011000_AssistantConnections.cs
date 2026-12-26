using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssistantConnections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_security_audit_events_resource_target",
                schema: "identity",
                table: "security_audit_events");

            migrationBuilder.CreateTable(
                name: "assistant_connections",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    client_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    permissions = table.Column<string[]>(type: "text[]", nullable: false),
                    security_stamp = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    activated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_assistant_connections", x => x.id);
                    table.CheckConstraint("ck_assistant_connections_client_id", "client_id LIKE 'https://%'");
                    table.CheckConstraint("ck_assistant_connections_client_name", "btrim(client_name) <> ''");
                    table.CheckConstraint("ck_assistant_connections_permissions", "cardinality(permissions) > 0");
                    table.CheckConstraint("ck_assistant_connections_security_stamp", "security_stamp <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_assistant_connections_timestamps", "created_at < expires_at AND (activated_at IS NULL OR activated_at >= created_at) AND (last_used_at IS NULL OR last_used_at >= created_at) AND (revoked_at IS NULL OR revoked_at >= created_at)");
                    table.ForeignKey(
                        name: "fk_assistant_connections_accounts_account_id",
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
                sql: "(resource_type IS NULL AND resource_id IS NULL AND library_id IS NULL AND authorization_summary IS NULL) OR (resource_type <> '' AND resource_id IS NOT NULL AND authorization_summary <> '' AND (library_id IS NOT NULL) = (resource_type NOT IN ('AccessKey', 'AssistantConnection')))");

            migrationBuilder.CreateIndex(
                name: "ix_assistant_connections_account_id_created_at",
                schema: "identity",
                table: "assistant_connections",
                columns: new[] { "account_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "assistant_connections",
                schema: "identity");

            migrationBuilder.DropCheckConstraint(
                name: "ck_security_audit_events_resource_target",
                schema: "identity",
                table: "security_audit_events");

            // The narrower rule has no place for a connection, so its audit
            // entries keep the event and lose the reference.
            migrationBuilder.Sql(
                """
                UPDATE identity.security_audit_events
                SET resource_type = NULL, resource_id = NULL, authorization_summary = NULL
                WHERE resource_type = 'AssistantConnection';
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_security_audit_events_resource_target",
                schema: "identity",
                table: "security_audit_events",
                sql: "(resource_type IS NULL AND resource_id IS NULL AND library_id IS NULL AND authorization_summary IS NULL) OR (resource_type <> '' AND resource_id IS NOT NULL AND authorization_summary <> '' AND (library_id IS NOT NULL) = (resource_type <> 'AccessKey'))");
        }
    }
}
