using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MembershipChangeJournal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "account_library_sync_states",
                schema: "libraries",
                columns: table => new
                {
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    current_version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_account_library_sync_states", x => x.account_id);
                    table.CheckConstraint("ck_account_library_sync_states_identity", "account_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_account_library_sync_states_version", "current_version > 0");
                });

            migrationBuilder.CreateTable(
                name: "library_change_journal",
                schema: "libraries",
                columns: table => new
                {
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    library_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_library_change_journal", x => new { x.account_id, x.library_id });
                    table.CheckConstraint("ck_library_change_journal_identity", "account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND library_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_library_change_journal_state", "state IN ('Upserted', 'Removed')");
                    table.CheckConstraint("ck_library_change_journal_version", "version > 0");
                });

            migrationBuilder.CreateIndex(
                name: "ux_library_change_journal_account_version",
                schema: "libraries",
                table: "library_change_journal",
                columns: new[] { "account_id", "version" },
                unique: true);

            // Capture at the database boundary, including bulk/raw writers.
            // AFTER ROW excludes inserts discarded by ON CONFLICT DO NOTHING.
            migrationBuilder.Sql("""
                CREATE FUNCTION libraries.capture_membership_change() RETURNS trigger
                LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog AS $function$
                DECLARE
                    target_account uuid;
                    target_library uuid;
                    allocated_version bigint;
                    change_state varchar(16);
                BEGIN
                    IF TG_OP = 'TRUNCATE' THEN
                        RAISE EXCEPTION 'Membership truncation bypasses change capture.'
                            USING ERRCODE = '0A000';
                    END IF;

                    IF TG_OP = 'UPDATE' THEN
                        IF NEW.account_id IS DISTINCT FROM OLD.account_id
                           OR NEW.library_id IS DISTINCT FROM OLD.library_id THEN
                            RAISE EXCEPTION 'Membership identity cannot be changed.'
                                USING ERRCODE = '23514', CONSTRAINT = 'ck_library_memberships_immutable_identity';
                        END IF;
                        IF NEW IS NOT DISTINCT FROM OLD THEN
                            RETURN NULL;
                        END IF;
                    END IF;

                    IF TG_OP = 'DELETE' THEN
                        target_account := OLD.account_id;
                        target_library := OLD.library_id;
                        change_state := 'Removed';
                    ELSE
                        target_account := NEW.account_id;
                        target_library := NEW.library_id;
                        change_state := 'Upserted';
                    END IF;

                    -- This row lock serializes commits for one account. An
                    -- aborted mutation also rolls back its allocated version.
                    INSERT INTO libraries.account_library_sync_states AS account_state
                        (account_id, current_version)
                    VALUES (target_account, 1)
                    ON CONFLICT (account_id) DO UPDATE
                        SET current_version = account_state.current_version + 1
                    RETURNING current_version INTO allocated_version;

                    INSERT INTO libraries.library_change_journal
                        (account_id, library_id, version, state, occurred_at)
                    VALUES (target_account, target_library, allocated_version, change_state, statement_timestamp())
                    ON CONFLICT (account_id, library_id) DO UPDATE
                        SET version = EXCLUDED.version,
                            state = EXCLUDED.state,
                            occurred_at = EXCLUDED.occurred_at;
                    RETURN NULL;
                END;
                $function$;

                CREATE TRIGGER capture_membership_change
                    AFTER INSERT OR UPDATE OR DELETE ON libraries.library_memberships
                    FOR EACH ROW EXECUTE FUNCTION libraries.capture_membership_change();
                CREATE TRIGGER reject_membership_truncate
                    BEFORE TRUNCATE ON libraries.library_memberships
                    FOR EACH STATEMENT EXECUTE FUNCTION libraries.capture_membership_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER reject_membership_truncate ON libraries.library_memberships;
                DROP TRIGGER capture_membership_change ON libraries.library_memberships;
                DROP FUNCTION libraries.capture_membership_change();
                """);

            migrationBuilder.DropTable(
                name: "account_library_sync_states",
                schema: "libraries");

            migrationBuilder.DropTable(
                name: "library_change_journal",
                schema: "libraries");
        }
    }
}
