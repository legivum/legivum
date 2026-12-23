using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Media.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Media.Infrastructure;

internal sealed class MediaModelConfiguration : ILegivumModelConfiguration
{
    public int Order => 600;

    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfiguration(new BookCoverConfiguration());
        modelBuilder.ApplyConfiguration(new CoverObjectConfiguration());
        modelBuilder.ApplyConfiguration(new CoverOperationConfiguration());
        RelationalModelBridgeConfiguration.Configure(modelBuilder);
    }
}

internal sealed class BookCoverConfiguration : IEntityTypeConfiguration<BookCover>
{
    public void Configure(EntityTypeBuilder<BookCover> builder)
    {
        builder.ToTable("book_covers", "media", table =>
        {
            table.HasCheckConstraint("ck_book_covers_revision", "revision > 0");
            table.HasCheckConstraint("ck_book_covers_design", CoverDesign.CheckSql);
        });
        builder.HasKey(cover => new { cover.LibraryId, cover.CatalogEntryId }).HasName("pk_book_covers");
        builder.Property(cover => cover.LibraryId).HasColumnName("library_id").ValueGeneratedNever();
        builder.Property(cover => cover.CatalogEntryId).HasColumnName("catalog_entry_id").ValueGeneratedNever();
        builder.Property(cover => cover.Revision).HasColumnName("revision").IsConcurrencyToken();
        builder.Property(cover => cover.ObjectId).HasColumnName("object_id");
        builder.Property(cover => cover.SpineObjectId).HasColumnName("spine_object_id");
        builder.Property(cover => cover.Design).HasColumnName("design").HasMaxLength(CoverDesign.MaximumLength);
        builder.HasOne<CoverObject>().WithMany().HasForeignKey(cover => cover.ObjectId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_book_covers_cover_objects_object_id");
        builder.HasIndex(cover => cover.ObjectId).IsUnique().HasDatabaseName("ux_book_covers_object_id");
        builder.HasOne<CoverObject>().WithMany().HasForeignKey(cover => cover.SpineObjectId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_book_covers_cover_objects_spine_object_id");
        builder.HasIndex(cover => cover.SpineObjectId).IsUnique().HasDatabaseName("ux_book_covers_spine_object_id");
    }
}

internal sealed class CoverObjectConfiguration : IEntityTypeConfiguration<CoverObject>
{
    public void Configure(EntityTypeBuilder<CoverObject> builder)
    {
        builder.ToTable("cover_objects", "media", table =>
        {
            table.HasCheckConstraint("ck_cover_objects_identity", "id <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("ck_cover_objects_sha256", "sha256 ~ '^[0-9a-f]{64}$'");
            table.HasCheckConstraint("ck_cover_objects_bytes", "bytes BETWEEN 1 AND 1048576 AND input_bytes BETWEEN 1 AND 8388608");
            table.HasCheckConstraint("ck_cover_objects_dimensions", "width BETWEEN 1 AND 1600 AND height BETWEEN 1 AND 1600");
            table.HasCheckConstraint("ck_cover_objects_state", "state IN ('Ready', 'PendingDelete')");
        });
        builder.HasKey(item => item.Id).HasName("pk_cover_objects");
        builder.Property(item => item.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(item => item.Sha256).HasColumnName("sha256").HasMaxLength(64);
        builder.Property(item => item.Bytes).HasColumnName("bytes");
        builder.Property(item => item.InputBytes).HasColumnName("input_bytes");
        builder.Property(item => item.Width).HasColumnName("width");
        builder.Property(item => item.Height).HasColumnName("height");
        builder.Property(item => item.State).HasColumnName("state").HasMaxLength(16).HasConversion<string>();
        builder.Property(item => item.CreatedAt).HasColumnName("created_at");
        builder.HasIndex(item => new { item.State, item.CreatedAt, item.Id }).HasDatabaseName("ix_cover_objects_cleanup");
    }
}

internal sealed class CoverOperationConfiguration : IEntityTypeConfiguration<CoverOperation>
{
    public void Configure(EntityTypeBuilder<CoverOperation> builder)
    {
        builder.ToTable("cover_operations", "media", table =>
        {
            table.HasCheckConstraint("ck_cover_operations_identity", "account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND operation_id <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("ck_cover_operations_fingerprint", "fingerprint ~ '^[0-9a-f]{64}$'");
            table.HasCheckConstraint("ck_cover_operations_revision", "result_revision > 0");
            table.HasCheckConstraint("ck_cover_operations_result_design",
                CoverDesign.CheckSql.Replace("design", "result_design", StringComparison.Ordinal));
        });
        builder.HasKey(item => new { item.AccountId, item.OperationId }).HasName("pk_cover_operations");
        builder.Property(item => item.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        builder.Property(item => item.OperationId).HasColumnName("operation_id").ValueGeneratedNever();
        builder.Property(item => item.Fingerprint).HasColumnName("fingerprint").HasMaxLength(64);
        builder.Property(item => item.LibraryId).HasColumnName("library_id");
        builder.Property(item => item.CatalogEntryId).HasColumnName("catalog_entry_id");
        builder.Property(item => item.ResultRevision).HasColumnName("result_revision");
        builder.Property(item => item.ResultPresent).HasColumnName("result_present");
        builder.Property(item => item.ResultSpinePresent).HasColumnName("result_spine_present");
        builder.Property(item => item.ResultDesign).HasColumnName("result_design")
            .HasMaxLength(CoverDesign.MaximumLength);
        builder.Property(item => item.CreatedAt).HasColumnName("created_at");
        builder.HasOne<BookCover>().WithMany().HasForeignKey(item => new { item.LibraryId, item.CatalogEntryId })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_cover_operations_book_covers_resource");
        builder.HasIndex(item => item.CreatedAt).HasDatabaseName("ix_cover_operations_retention");
    }
}
