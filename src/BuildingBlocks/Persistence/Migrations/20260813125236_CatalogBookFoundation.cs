using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CatalogBookFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "catalog");

            migrationBuilder.CreateTable(
                name: "contributors",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    owner_library_id = table.Column<Guid>(type: "uuid", nullable: true),
                    scope_key = table.Column<Guid>(type: "uuid", nullable: false),
                    provenance = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contributors", x => x.id);
                    table.UniqueConstraint("ak_contributors_id_scope_key", x => new { x.id, x.scope_key });
                    table.CheckConstraint("ck_contributors_provenance", "provenance = 'Manual'");
                    table.CheckConstraint("ck_contributors_scope_owner", "(scope = 'Shared' AND owner_library_id IS NULL AND scope_key = '00000000-0000-0000-0000-000000000000'::uuid) OR (scope = 'Library' AND owner_library_id IS NOT NULL AND scope_key = owner_library_id AND owner_library_id <> '00000000-0000-0000-0000-000000000000'::uuid)");
                    table.CheckConstraint("ck_contributors_timestamps", "created_at <= updated_at");
                    table.ForeignKey(
                        name: "fk_contributors_libraries_owner_library_id",
                        column: x => x.owner_library_id,
                        principalSchema: "libraries",
                        principalTable: "libraries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "works",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    owner_library_id = table.Column<Guid>(type: "uuid", nullable: true),
                    scope_key = table.Column<Guid>(type: "uuid", nullable: false),
                    provenance = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_works", x => x.id);
                    table.UniqueConstraint("ak_works_id_scope_key", x => new { x.id, x.scope_key });
                    table.CheckConstraint("ck_works_provenance", "provenance = 'Manual'");
                    table.CheckConstraint("ck_works_scope_owner", "(scope = 'Shared' AND owner_library_id IS NULL AND scope_key = '00000000-0000-0000-0000-000000000000'::uuid) OR (scope = 'Library' AND owner_library_id IS NOT NULL AND scope_key = owner_library_id AND owner_library_id <> '00000000-0000-0000-0000-000000000000'::uuid)");
                    table.CheckConstraint("ck_works_timestamps", "created_at <= updated_at");
                    table.ForeignKey(
                        name: "fk_works_libraries_owner_library_id",
                        column: x => x.owner_library_id,
                        principalSchema: "libraries",
                        principalTable: "libraries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "contributor_names",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    contributor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope_key = table.Column<Guid>(type: "uuid", nullable: false),
                    display_name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    language = table.Column<string>(type: "character varying(35)", maxLength: 35, nullable: true),
                    script = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    is_preferred = table.Column<bool>(type: "boolean", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contributor_names", x => x.id);
                    table.CheckConstraint("ck_contributor_names_display_name", "char_length(display_name) BETWEEN 1 AND 300 AND display_name !~ E'[\\r\\n]'");
                    table.CheckConstraint("ck_contributor_names_language", "language IS NULL OR (char_length(language) BETWEEN 1 AND 35 AND language ~ '^[a-z]{2,8}(-[A-Z][a-z]{3})?(-([A-Z]{2}|[0-9]{3}))?$')");
                    table.CheckConstraint("ck_contributor_names_position", "position BETWEEN 0 AND 15");
                    table.CheckConstraint("ck_contributor_names_script", "script IS NULL OR (char_length(script) BETWEEN 1 AND 8 AND script ~ '^[A-Za-z]+$')");
                    table.ForeignKey(
                        name: "fk_contributor_names_contributors_contributor_scope",
                        columns: x => new { x.contributor_id, x.scope_key },
                        principalSchema: "catalog",
                        principalTable: "contributors",
                        principalColumns: new[] { "id", "scope_key" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "editions",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    owner_library_id = table.Column<Guid>(type: "uuid", nullable: true),
                    scope_key = table.Column<Guid>(type: "uuid", nullable: false),
                    provenance = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    printed_title = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    subtitle = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    language = table.Column<string>(type: "character varying(35)", maxLength: 35, nullable: true),
                    publisher = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    publication_year = table.Column<int>(type: "integer", nullable: true),
                    edition_number = table.Column<int>(type: "integer", nullable: true),
                    edition_statement = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    format = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    page_count = table.Column<int>(type: "integer", nullable: true),
                    duration_seconds = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_editions", x => x.id);
                    table.UniqueConstraint("ak_editions_id_scope_key", x => new { x.id, x.scope_key });
                    table.UniqueConstraint("ak_editions_id_scope_key_format", x => new { x.id, x.scope_key, x.format });
                    table.CheckConstraint("ck_editions_duration", "(duration_seconds IS NULL OR duration_seconds BETWEEN 1 AND 10000000) AND (format = 'Audiobook' OR duration_seconds IS NULL)");
                    table.CheckConstraint("ck_editions_edition_number", "edition_number IS NULL OR edition_number BETWEEN 1 AND 1000000");
                    table.CheckConstraint("ck_editions_format", "format IN ('Print', 'EBook', 'Audiobook')");
                    table.CheckConstraint("ck_editions_language", "language IS NULL OR (char_length(language) BETWEEN 1 AND 35 AND language ~ '^[a-z]{2,8}(-[A-Z][a-z]{3})?(-([A-Z]{2}|[0-9]{3}))?$')");
                    table.CheckConstraint("ck_editions_page_count", "page_count IS NULL OR page_count BETWEEN 1 AND 10000000");
                    table.CheckConstraint("ck_editions_printed_title", "char_length(printed_title) BETWEEN 1 AND 500 AND printed_title !~ E'[\\r\\n]'");
                    table.CheckConstraint("ck_editions_provenance", "provenance = 'Manual'");
                    table.CheckConstraint("ck_editions_publication_year", "publication_year IS NULL OR publication_year BETWEEN 1 AND 9999");
                    table.CheckConstraint("ck_editions_publisher", "publisher IS NULL OR (char_length(publisher) BETWEEN 1 AND 300 AND publisher !~ E'[\\r\\n]')");
                    table.CheckConstraint("ck_editions_scope_owner", "(scope = 'Shared' AND owner_library_id IS NULL AND scope_key = '00000000-0000-0000-0000-000000000000'::uuid) OR (scope = 'Library' AND owner_library_id IS NOT NULL AND scope_key = owner_library_id AND owner_library_id <> '00000000-0000-0000-0000-000000000000'::uuid)");
                    table.CheckConstraint("ck_editions_statement", "edition_statement IS NULL OR (char_length(edition_statement) BETWEEN 1 AND 120 AND edition_statement !~ E'[\\r\\n]')");
                    table.CheckConstraint("ck_editions_subtitle", "subtitle IS NULL OR (char_length(subtitle) BETWEEN 1 AND 500 AND subtitle !~ E'[\\r\\n]')");
                    table.CheckConstraint("ck_editions_timestamps", "created_at <= updated_at");
                    table.ForeignKey(
                        name: "fk_editions_libraries_owner_library_id",
                        column: x => x.owner_library_id,
                        principalSchema: "libraries",
                        principalTable: "libraries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_editions_works_work_scope",
                        columns: x => new { x.work_id, x.scope_key },
                        principalSchema: "catalog",
                        principalTable: "works",
                        principalColumns: new[] { "id", "scope_key" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "work_contributions",
                schema: "catalog",
                columns: table => new
                {
                    work_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contributor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    scope_key = table.Column<Guid>(type: "uuid", nullable: false),
                    credited_as = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_contributions", x => new { x.work_id, x.contributor_id, x.role });
                    table.CheckConstraint("ck_work_contributions_credited_as", "char_length(credited_as) BETWEEN 1 AND 300 AND credited_as !~ E'[\\r\\n]'");
                    table.CheckConstraint("ck_work_contributions_position", "position BETWEEN 0 AND 15");
                    table.CheckConstraint("ck_work_contributions_role", "role = 'Author'");
                    table.ForeignKey(
                        name: "fk_work_contributions_contributors_contributor_scope",
                        columns: x => new { x.contributor_id, x.scope_key },
                        principalSchema: "catalog",
                        principalTable: "contributors",
                        principalColumns: new[] { "id", "scope_key" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_work_contributions_works_work_scope",
                        columns: x => new { x.work_id, x.scope_key },
                        principalSchema: "catalog",
                        principalTable: "works",
                        principalColumns: new[] { "id", "scope_key" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "work_titles",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope_key = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    value = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    language = table.Column<string>(type: "character varying(35)", maxLength: 35, nullable: true),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_titles", x => x.id);
                    table.CheckConstraint("ck_work_titles_kind", "kind IN ('Preferred', 'Original', 'Alternative')");
                    table.CheckConstraint("ck_work_titles_language", "language IS NULL OR (char_length(language) BETWEEN 1 AND 35 AND language ~ '^[a-z]{2,8}(-[A-Z][a-z]{3})?(-([A-Z]{2}|[0-9]{3}))?$')");
                    table.CheckConstraint("ck_work_titles_position", "position BETWEEN 0 AND 15");
                    table.CheckConstraint("ck_work_titles_value", "char_length(value) BETWEEN 1 AND 500 AND value !~ E'[\\r\\n]'");
                    table.ForeignKey(
                        name: "fk_work_titles_works_work_scope",
                        columns: x => new { x.work_id, x.scope_key },
                        principalSchema: "catalog",
                        principalTable: "works",
                        principalColumns: new[] { "id", "scope_key" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "edition_contributions",
                schema: "catalog",
                columns: table => new
                {
                    edition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contributor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    scope_key = table.Column<Guid>(type: "uuid", nullable: false),
                    credited_as = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_edition_contributions", x => new { x.edition_id, x.contributor_id, x.role });
                    table.CheckConstraint("ck_edition_contributions_credited_as", "char_length(credited_as) BETWEEN 1 AND 300 AND credited_as !~ E'[\\r\\n]'");
                    table.CheckConstraint("ck_edition_contributions_position", "position BETWEEN 0 AND 15");
                    table.CheckConstraint("ck_edition_contributions_role", "role = 'Translator'");
                    table.ForeignKey(
                        name: "fk_edition_contributions_contributors_contributor_scope",
                        columns: x => new { x.contributor_id, x.scope_key },
                        principalSchema: "catalog",
                        principalTable: "contributors",
                        principalColumns: new[] { "id", "scope_key" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_edition_contributions_editions_edition_scope",
                        columns: x => new { x.edition_id, x.scope_key },
                        principalSchema: "catalog",
                        principalTable: "editions",
                        principalColumns: new[] { "id", "scope_key" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "edition_identifiers",
                schema: "catalog",
                columns: table => new
                {
                    edition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    value = table.Column<string>(type: "character varying(13)", maxLength: 13, nullable: false),
                    scope_key = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_edition_identifiers", x => new { x.edition_id, x.type, x.value });
                    table.CheckConstraint("ck_edition_identifiers_type_value", "CASE WHEN type = 'Isbn10' AND value ~ '^[0-9]{9}[0-9X]$' THEN (substring(value, 1, 1)::integer * 10 + substring(value, 2, 1)::integer * 9 + substring(value, 3, 1)::integer * 8 + substring(value, 4, 1)::integer * 7 + substring(value, 5, 1)::integer * 6 + substring(value, 6, 1)::integer * 5 + substring(value, 7, 1)::integer * 4 + substring(value, 8, 1)::integer * 3 + substring(value, 9, 1)::integer * 2 + CASE right(value, 1) WHEN 'X' THEN 10 ELSE right(value, 1)::integer END) % 11 = 0 ELSE FALSE END OR CASE WHEN type = 'Isbn13' AND value ~ '^97[89][0-9]{10}$' THEN (10 - (substring(value, 1, 1)::integer + substring(value, 2, 1)::integer * 3 + substring(value, 3, 1)::integer + substring(value, 4, 1)::integer * 3 + substring(value, 5, 1)::integer + substring(value, 6, 1)::integer * 3 + substring(value, 7, 1)::integer + substring(value, 8, 1)::integer * 3 + substring(value, 9, 1)::integer + substring(value, 10, 1)::integer * 3 + substring(value, 11, 1)::integer + substring(value, 12, 1)::integer * 3) % 10) % 10 = right(value, 1)::integer ELSE FALSE END");
                    table.ForeignKey(
                        name: "fk_edition_identifiers_editions_edition_scope",
                        columns: x => new { x.edition_id, x.scope_key },
                        principalSchema: "catalog",
                        principalTable: "editions",
                        principalColumns: new[] { "id", "scope_key" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "library_editions",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    library_id = table.Column<Guid>(type: "uuid", nullable: false),
                    edition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    edition_scope_key = table.Column<Guid>(type: "uuid", nullable: false),
                    edition_format = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_library_editions", x => x.id);
                    table.UniqueConstraint("ak_library_editions_id_library_id", x => new { x.id, x.library_id });
                    table.UniqueConstraint("ak_library_editions_id_library_id_format", x => new { x.id, x.library_id, x.edition_format });
                    table.CheckConstraint("ck_library_editions_scope", "edition_scope_key = '00000000-0000-0000-0000-000000000000'::uuid OR edition_scope_key = library_id");
                    table.ForeignKey(
                        name: "fk_library_editions_editions_edition_scope_format",
                        columns: x => new { x.edition_id, x.edition_scope_key, x.edition_format },
                        principalSchema: "catalog",
                        principalTable: "editions",
                        principalColumns: new[] { "id", "scope_key", "format" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_library_editions_libraries_library_id",
                        column: x => x.library_id,
                        principalSchema: "libraries",
                        principalTable: "libraries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "copies",
                schema: "libraries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    library_id = table.Column<Guid>(type: "uuid", nullable: false),
                    catalog_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    catalog_format = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_by_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    creation_request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_fingerprint = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                    medium = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "Active"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_copies", x => x.id);
                    table.CheckConstraint("ck_copies_catalog_format", "catalog_format IN ('Print', 'EBook', 'Audiobook')");
                    table.CheckConstraint("ck_copies_fingerprint", "octet_length(request_fingerprint) = 32");
                    table.CheckConstraint("ck_copies_format_medium", "(catalog_format = 'Print' AND medium = 'Physical') OR (catalog_format = 'EBook' AND medium = 'Digital') OR (catalog_format = 'Audiobook' AND medium IN ('Physical', 'Digital'))");
                    table.CheckConstraint("ck_copies_medium", "medium IN ('Physical', 'Digital')");
                    table.CheckConstraint("ck_copies_state", "state = 'Active'");
                    table.CheckConstraint("ck_copies_timestamps", "created_at <= updated_at");
                    table.ForeignKey(
                        name: "fk_copies_accounts_created_by_account_id",
                        column: x => x.created_by_account_id,
                        principalSchema: "identity",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_copies_libraries_library_id",
                        column: x => x.library_id,
                        principalSchema: "libraries",
                        principalTable: "libraries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_copies_library_editions_catalog_entry_library",
                        columns: x => new { x.catalog_entry_id, x.library_id },
                        principalSchema: "catalog",
                        principalTable: "library_editions",
                        principalColumns: new[] { "id", "library_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_copies_library_editions_catalog_entry_library_format",
                        columns: x => new { x.catalog_entry_id, x.library_id, x.catalog_format },
                        principalSchema: "catalog",
                        principalTable: "library_editions",
                        principalColumns: new[] { "id", "library_id", "edition_format" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_contributor_names_contributor_scope",
                schema: "catalog",
                table: "contributor_names",
                columns: new[] { "contributor_id", "scope_key" });

            migrationBuilder.CreateIndex(
                name: "ux_contributor_names_contributor_position",
                schema: "catalog",
                table: "contributor_names",
                columns: new[] { "contributor_id", "position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_contributor_names_preferred",
                schema: "catalog",
                table: "contributor_names",
                column: "contributor_id",
                unique: true,
                filter: "is_preferred");

            migrationBuilder.CreateIndex(
                name: "ix_contributors_owner_library_id",
                schema: "catalog",
                table: "contributors",
                column: "owner_library_id",
                filter: "owner_library_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_copies_catalog_entry_library_format",
                schema: "libraries",
                table: "copies",
                columns: new[] { "catalog_entry_id", "library_id", "catalog_format" });

            migrationBuilder.CreateIndex(
                name: "ix_copies_library_created_id_desc",
                schema: "libraries",
                table: "copies",
                columns: new[] { "library_id", "created_at", "id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "ux_copies_creator_request",
                schema: "libraries",
                table: "copies",
                columns: new[] { "created_by_account_id", "creation_request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_edition_contributions_contributor_scope",
                schema: "catalog",
                table: "edition_contributions",
                columns: new[] { "contributor_id", "scope_key" });

            migrationBuilder.CreateIndex(
                name: "ix_edition_contributions_edition_scope",
                schema: "catalog",
                table: "edition_contributions",
                columns: new[] { "edition_id", "scope_key" });

            migrationBuilder.CreateIndex(
                name: "ux_edition_contributions_edition_role_position",
                schema: "catalog",
                table: "edition_contributions",
                columns: new[] { "edition_id", "role", "position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_edition_identifiers_edition_scope",
                schema: "catalog",
                table: "edition_identifiers",
                columns: new[] { "edition_id", "scope_key" });

            migrationBuilder.CreateIndex(
                name: "ix_editions_owner_library_id",
                schema: "catalog",
                table: "editions",
                column: "owner_library_id",
                filter: "owner_library_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_editions_work_scope",
                schema: "catalog",
                table: "editions",
                columns: new[] { "work_id", "scope_key" });

            migrationBuilder.CreateIndex(
                name: "ix_library_editions_edition_scope_format",
                schema: "catalog",
                table: "library_editions",
                columns: new[] { "edition_id", "edition_scope_key", "edition_format" });

            migrationBuilder.CreateIndex(
                name: "ux_library_editions_library_edition",
                schema: "catalog",
                table: "library_editions",
                columns: new[] { "library_id", "edition_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_work_contributions_contributor_scope",
                schema: "catalog",
                table: "work_contributions",
                columns: new[] { "contributor_id", "scope_key" });

            migrationBuilder.CreateIndex(
                name: "ix_work_contributions_work_scope",
                schema: "catalog",
                table: "work_contributions",
                columns: new[] { "work_id", "scope_key" });

            migrationBuilder.CreateIndex(
                name: "ux_work_contributions_work_role_position",
                schema: "catalog",
                table: "work_contributions",
                columns: new[] { "work_id", "role", "position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_work_titles_work_scope",
                schema: "catalog",
                table: "work_titles",
                columns: new[] { "work_id", "scope_key" });

            migrationBuilder.CreateIndex(
                name: "ux_work_titles_original",
                schema: "catalog",
                table: "work_titles",
                column: "work_id",
                unique: true,
                filter: "kind = 'Original'");

            migrationBuilder.CreateIndex(
                name: "ux_work_titles_preferred_language",
                schema: "catalog",
                table: "work_titles",
                columns: new[] { "work_id", "language" },
                unique: true,
                filter: "kind = 'Preferred'")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ux_work_titles_work_kind_position",
                schema: "catalog",
                table: "work_titles",
                columns: new[] { "work_id", "kind", "position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_works_owner_library_id",
                schema: "catalog",
                table: "works",
                column: "owner_library_id",
                filter: "owner_library_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "contributor_names",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "copies",
                schema: "libraries");

            migrationBuilder.DropTable(
                name: "edition_contributions",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "edition_identifiers",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "work_contributions",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "work_titles",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "library_editions",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "contributors",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "editions",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "works",
                schema: "catalog");
        }
    }
}
