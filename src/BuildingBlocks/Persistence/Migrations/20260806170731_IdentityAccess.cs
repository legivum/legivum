using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
#pragma warning disable CA1861

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IdentityAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "identity");

            migrationBuilder.CreateTable(
                name: "accounts",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    username = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    normalized_username = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    is_instance_admin = table.Column<bool>(type: "boolean", nullable: false),
                    security_stamp = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_accounts", x => x.id);
                    table.CheckConstraint("ck_accounts_normalized_username_length", "char_length(normalized_username) BETWEEN 3 AND 64");
                    table.CheckConstraint("ck_accounts_status", "status IN ('Active', 'Disabled')");
                    table.CheckConstraint("ck_accounts_timestamps", "created_at <= updated_at");
                    table.CheckConstraint("ck_accounts_username_length", "char_length(username) BETWEEN 3 AND 64");
                });

            migrationBuilder.CreateTable(
                name: "instance_setup",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<short>(type: "smallint", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    credential_hash = table.Column<byte[]>(type: "bytea", nullable: true),
                    credential_version = table.Column<short>(type: "smallint", nullable: true),
                    credential_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    generation = table.Column<long>(type: "bigint", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_by_account_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_instance_setup", x => x.id);
                    table.CheckConstraint("ck_instance_setup_completion", "(status = 'Pending' AND completed_at IS NULL AND completed_by_account_id IS NULL) OR (status = 'Completed' AND completed_at IS NOT NULL AND completed_by_account_id IS NOT NULL)");
                    table.CheckConstraint("ck_instance_setup_credential", "(credential_hash IS NULL AND credential_version IS NULL AND credential_expires_at IS NULL) OR (octet_length(credential_hash) = 32 AND credential_version > 0 AND credential_expires_at IS NOT NULL)");
                    table.CheckConstraint("ck_instance_setup_generation", "generation >= 0");
                    table.CheckConstraint("ck_instance_setup_singleton", "id = 1");
                    table.ForeignKey(
                        name: "fk_instance_setup_accounts_completed_by_account_id",
                        column: x => x.completed_by_account_id,
                        principalSchema: "identity",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "local_credentials",
                schema: "identity",
                columns: table => new
                {
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    password_hash = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    hash_algorithm = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    hash_version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_local_credentials", x => x.account_id);
                    table.CheckConstraint("ck_local_credentials_hash_version", "hash_version > 0");
                    table.CheckConstraint("ck_local_credentials_timestamps", "created_at <= updated_at");
                    table.CheckConstraint("ck_local_credentials_values", "password_hash <> '' AND hash_algorithm <> ''");
                    table.ForeignKey(
                        name: "fk_local_credentials_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "identity",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "web_sessions",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    token_version = table.Column<short>(type: "smallint", nullable: false),
                    device_label = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    idle_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    absolute_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_web_sessions", x => x.id);
                    table.CheckConstraint("ck_web_sessions_expiry", "created_at <= last_seen_at AND last_seen_at < idle_expires_at AND idle_expires_at <= absolute_expires_at");
                    table.CheckConstraint("ck_web_sessions_revoked_at", "revoked_at IS NULL OR revoked_at >= created_at");
                    table.CheckConstraint("ck_web_sessions_token_hash", "octet_length(token_hash) = 32");
                    table.CheckConstraint("ck_web_sessions_token_version", "token_version > 0");
                    table.ForeignKey(
                        name: "fk_web_sessions_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "identity",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "security_audit_events",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    @event = table.Column<string>(name: "event", type: "character varying(64)", maxLength: 64, nullable: false),
                    outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    reason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    actor_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    session_id = table.Column<Guid>(type: "uuid", nullable: true),
                    anonymous_subject_digest = table.Column<byte[]>(type: "bytea", nullable: true),
                    retention_class = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    retention_policy_version = table.Column<int>(type: "integer", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    legal_or_incident_hold = table.Column<bool>(type: "boolean", nullable: false),
                    correlation_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_security_audit_events", x => x.id);
                    table.CheckConstraint("ck_security_audit_events_correlation_id", "correlation_id ~ '^[0-9a-f]{32}$'");
                    table.CheckConstraint("ck_security_audit_events_retention", "retention_policy_version > 0 AND occurred_at < expires_at");
                    table.CheckConstraint("ck_security_audit_events_retention_class", "retention_class IN ('critical_security_admin', 'standard_account_library', 'pseudonymous_abuse')");
                    table.CheckConstraint("ck_security_audit_events_subject_digest", "anonymous_subject_digest IS NULL OR octet_length(anonymous_subject_digest) = 32");
                    table.CheckConstraint("ck_security_audit_events_values", "event <> '' AND outcome <> '' AND reason <> ''");
                    table.ForeignKey(
                        name: "fk_security_audit_events_accounts_actor_account_id",
                        column: x => x.actor_account_id,
                        principalSchema: "identity",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_security_audit_events_web_sessions_session_id",
                        column: x => x.session_id,
                        principalSchema: "identity",
                        principalTable: "web_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.InsertData(
                schema: "identity",
                table: "instance_setup",
                columns: new[] { "id", "completed_at", "completed_by_account_id", "credential_expires_at", "credential_hash", "credential_version", "generation", "status" },
                values: new object[] { (short)1, null, null, null, null, null, 0L, "Pending" });

            migrationBuilder.CreateIndex(
                name: "ux_accounts_normalized_username",
                schema: "identity",
                table: "accounts",
                column: "normalized_username",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_instance_setup_completed_by_account_id",
                schema: "identity",
                table: "instance_setup",
                column: "completed_by_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_security_audit_events_actor_account_id",
                schema: "identity",
                table: "security_audit_events",
                column: "actor_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_security_audit_events_cleanup",
                schema: "identity",
                table: "security_audit_events",
                columns: new[] { "expires_at", "id" },
                filter: "NOT legal_or_incident_hold");

            migrationBuilder.CreateIndex(
                name: "ix_security_audit_events_occurred_at",
                schema: "identity",
                table: "security_audit_events",
                column: "occurred_at");

            migrationBuilder.CreateIndex(
                name: "ix_security_audit_events_session_id",
                schema: "identity",
                table: "security_audit_events",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "ix_web_sessions_account_id_revoked_at",
                schema: "identity",
                table: "web_sessions",
                columns: new[] { "account_id", "revoked_at" });

            migrationBuilder.CreateIndex(
                name: "ux_web_sessions_token_hash",
                schema: "identity",
                table: "web_sessions",
                column: "token_hash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "instance_setup",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "local_credentials",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "security_audit_events",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "web_sessions",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "accounts",
                schema: "identity");
        }
    }
}
