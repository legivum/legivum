using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class LibraryConfiguration : IEntityTypeConfiguration<Library>
{
    public void Configure(EntityTypeBuilder<Library> builder)
    {
        builder.ToTable("libraries", "libraries", table =>
        {
            table.HasCheckConstraint(
                "ck_libraries_name",
                "char_length(name) BETWEEN 1 AND 120 AND btrim(name) <> '' AND name !~ E'[\\r\\n]'");
            table.HasCheckConstraint(
                "ck_libraries_description",
                "description IS NULL OR char_length(description) <= 2000");
            table.HasCheckConstraint(
                "ck_libraries_timestamps",
                "created_at <= updated_at");
            table.HasCheckConstraint(
                "ck_libraries_phone_copy",
                "phone_copy_id <> '00000000-0000-0000-0000-000000000000'::uuid");
        });
        builder.HasKey(library => library.Id)
            .HasName("pk_libraries");
        builder.Property(library => library.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();
        builder.Property(library => library.Name)
            .HasColumnName("name")
            .HasMaxLength(120)
            .IsRequired();
        builder.Property(library => library.Description)
            .HasColumnName("description")
            .HasMaxLength(2000);
        builder.Property(library => library.IsVisibleOnProfile)
            .HasColumnName("is_visible_on_profile")
            .HasDefaultValue(false);
        builder.Property(library => library.CreatedByAccountId)
            .HasColumnName("created_by_account_id");
        builder.Property(library => library.CreationRequestId)
            .HasColumnName("creation_request_id");
        builder.Property(library => library.PhoneCopyId)
            .HasColumnName("phone_copy_id");
        builder.Property(library => library.CreatedAt)
            .HasColumnName("created_at");
        builder.Property(library => library.UpdatedAt)
            .HasColumnName("updated_at");
        builder.HasIndex(library => new
        {
            library.CreatedByAccountId,
            library.CreationRequestId,
        })
            .IsUnique()
            .HasDatabaseName("ux_libraries_creator_request");
    }
}
