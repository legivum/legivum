using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CatalogPromotionFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "ak_editions_id_scope_key_work_id",
                schema: "catalog",
                table: "editions",
                columns: new[] { "id", "scope_key", "work_id" });

            migrationBuilder.CreateTable(
                name: "work_promotions",
                schema: "catalog",
                columns: table => new
                {
                    local_work_id = table.Column<Guid>(type: "uuid", nullable: false),
                    local_scope_key = table.Column<Guid>(type: "uuid", nullable: false),
                    shared_work_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shared_scope_key = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_promotions", x => x.local_work_id);
                    table.UniqueConstraint("ak_work_promotions_local_shared", x => new { x.local_work_id, x.shared_work_id });
                    table.CheckConstraint("ck_work_promotions_scopes", "local_scope_key <> '00000000-0000-0000-0000-000000000000'::uuid AND shared_scope_key = '00000000-0000-0000-0000-000000000000'::uuid AND local_work_id <> shared_work_id");
                    table.ForeignKey(
                        name: "fk_work_promotions_works_local_scope",
                        columns: x => new { x.local_work_id, x.local_scope_key },
                        principalSchema: "catalog",
                        principalTable: "works",
                        principalColumns: new[] { "id", "scope_key" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_work_promotions_works_shared_scope",
                        columns: x => new { x.shared_work_id, x.shared_scope_key },
                        principalSchema: "catalog",
                        principalTable: "works",
                        principalColumns: new[] { "id", "scope_key" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "edition_promotions",
                schema: "catalog",
                columns: table => new
                {
                    local_edition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    local_scope_key = table.Column<Guid>(type: "uuid", nullable: false),
                    shared_edition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shared_scope_key = table.Column<Guid>(type: "uuid", nullable: false),
                    local_work_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shared_work_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_edition_promotions", x => x.local_edition_id);
                    table.CheckConstraint("ck_edition_promotions_scopes", "local_scope_key <> '00000000-0000-0000-0000-000000000000'::uuid AND shared_scope_key = '00000000-0000-0000-0000-000000000000'::uuid AND local_edition_id <> shared_edition_id");
                    table.ForeignKey(
                        name: "fk_edition_promotions_editions_local_scope",
                        columns: x => new { x.local_edition_id, x.local_scope_key, x.local_work_id },
                        principalSchema: "catalog",
                        principalTable: "editions",
                        principalColumns: new[] { "id", "scope_key", "work_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_edition_promotions_editions_shared_scope",
                        columns: x => new { x.shared_edition_id, x.shared_scope_key, x.shared_work_id },
                        principalSchema: "catalog",
                        principalTable: "editions",
                        principalColumns: new[] { "id", "scope_key", "work_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_edition_promotions_work_promotion",
                        columns: x => new { x.local_work_id, x.shared_work_id },
                        principalSchema: "catalog",
                        principalTable: "work_promotions",
                        principalColumns: new[] { "local_work_id", "shared_work_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_edition_promotions_local_scope",
                schema: "catalog",
                table: "edition_promotions",
                columns: new[] { "local_edition_id", "local_scope_key", "local_work_id" });

            migrationBuilder.CreateIndex(
                name: "ix_edition_promotions_shared_scope",
                schema: "catalog",
                table: "edition_promotions",
                columns: new[] { "shared_edition_id", "shared_scope_key", "shared_work_id" });

            migrationBuilder.CreateIndex(
                name: "ix_edition_promotions_work_promotion",
                schema: "catalog",
                table: "edition_promotions",
                columns: new[] { "local_work_id", "shared_work_id" });

            migrationBuilder.CreateIndex(
                name: "ux_edition_promotions_shared_edition",
                schema: "catalog",
                table: "edition_promotions",
                column: "shared_edition_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_work_promotions_local_scope",
                schema: "catalog",
                table: "work_promotions",
                columns: new[] { "local_work_id", "local_scope_key" });

            migrationBuilder.CreateIndex(
                name: "ix_work_promotions_shared_scope",
                schema: "catalog",
                table: "work_promotions",
                columns: new[] { "shared_work_id", "shared_scope_key" });

            migrationBuilder.CreateIndex(
                name: "ux_work_promotions_shared_work",
                schema: "catalog",
                table: "work_promotions",
                column: "shared_work_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "edition_promotions",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "work_promotions",
                schema: "catalog");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_editions_id_scope_key_work_id",
                schema: "catalog",
                table: "editions");
        }
    }
}
