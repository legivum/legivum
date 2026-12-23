using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legivum.BuildingBlocks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PublicationPlacesAndSpinePhotos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "publication_place",
                schema: "catalog",
                table: "editions",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "result_spine_present",
                schema: "media",
                table: "cover_operations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "spine_object_id",
                schema: "media",
                table: "book_covers",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_book_covers_spine_object_id",
                schema: "media",
                table: "book_covers",
                column: "spine_object_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_book_covers_cover_objects_spine_object_id",
                schema: "media",
                table: "book_covers",
                column: "spine_object_id",
                principalSchema: "media",
                principalTable: "cover_objects",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // The rule that a book never points at retired bytes now covers
            // both of its photos.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION media.assert_book_cover_ready() RETURNS trigger
                LANGUAGE plpgsql AS $function$
                BEGIN
                    IF TG_TABLE_NAME = 'book_covers' THEN
                        IF EXISTS (
                            SELECT 1 FROM media.book_covers c
                            JOIN media.cover_objects o ON o.id IN (c.object_id, c.spine_object_id)
                            WHERE c.library_id = NEW.library_id
                              AND c.catalog_entry_id = NEW.catalog_entry_id
                              AND o.state <> 'Ready'
                        ) THEN
                            RAISE EXCEPTION 'A book cover must reference a ready object.' USING ERRCODE = '23514';
                        END IF;
                    ELSE
                        IF EXISTS (
                            SELECT 1 FROM media.book_covers c
                            JOIN media.cover_objects o ON o.id IN (c.object_id, c.spine_object_id)
                            WHERE o.id = NEW.id AND o.state <> 'Ready'
                        ) THEN
                            RAISE EXCEPTION 'A referenced cover object cannot be retired.' USING ERRCODE = '23514';
                        END IF;
                    END IF;
                    RETURN NULL;
                END;
                $function$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Without the column nothing would own the spine photos: hand them
            // to the cleanup worker before it goes.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION media.assert_book_cover_ready() RETURNS trigger
                LANGUAGE plpgsql AS $function$
                BEGIN
                    IF TG_TABLE_NAME = 'book_covers' THEN
                        IF EXISTS (
                            SELECT 1 FROM media.book_covers c
                            JOIN media.cover_objects o ON o.id = c.object_id
                            WHERE c.library_id = NEW.library_id
                              AND c.catalog_entry_id = NEW.catalog_entry_id
                              AND o.state <> 'Ready'
                        ) THEN
                            RAISE EXCEPTION 'A book cover must reference a ready object.' USING ERRCODE = '23514';
                        END IF;
                    ELSE
                        IF EXISTS (
                            SELECT 1 FROM media.book_covers c
                            JOIN media.cover_objects o ON o.id = c.object_id
                            WHERE o.id = NEW.id AND o.state <> 'Ready'
                        ) THEN
                            RAISE EXCEPTION 'A referenced cover object cannot be retired.' USING ERRCODE = '23514';
                        END IF;
                    END IF;
                    RETURN NULL;
                END;
                $function$;
                UPDATE media.cover_objects SET state = 'PendingDelete'
                WHERE id IN (SELECT spine_object_id FROM media.book_covers);
                SET CONSTRAINTS ALL IMMEDIATE;
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_book_covers_cover_objects_spine_object_id",
                schema: "media",
                table: "book_covers");

            migrationBuilder.DropIndex(
                name: "ux_book_covers_spine_object_id",
                schema: "media",
                table: "book_covers");

            migrationBuilder.DropColumn(
                name: "publication_place",
                schema: "catalog",
                table: "editions");

            migrationBuilder.DropColumn(
                name: "result_spine_present",
                schema: "media",
                table: "cover_operations");

            migrationBuilder.DropColumn(
                name: "spine_object_id",
                schema: "media",
                table: "book_covers");
        }
    }
}
