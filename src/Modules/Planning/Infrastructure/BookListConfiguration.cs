using Legivum.Modules.Planning.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Planning.Infrastructure;

internal sealed class BookListConfiguration : IEntityTypeConfiguration<BookList>
{
    public void Configure(EntityTypeBuilder<BookList> builder)
    {
        builder.ToTable("lists", "planning", table =>
        {
            table.HasCheckConstraint(
                "ck_lists_identity",
                "account_id <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("ck_lists_kind", "kind IN ('ToRead')");
            table.HasCheckConstraint("ck_lists_revision", "revision >= 1");
            table.HasCheckConstraint("ck_lists_timestamps", "created_at <= updated_at");
        });
        builder.HasKey(value => value.Id).HasName("pk_lists");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.AccountId).HasColumnName("account_id");
        builder.Property(value => value.Kind).HasColumnName("kind").HasMaxLength(16).HasConversion<string>();
        builder.Property(value => value.Revision).HasColumnName("revision")
            .HasDefaultValue(1L).IsConcurrencyToken();
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.UpdatedAt).HasColumnName("updated_at");
        builder.HasMany(value => value.Entries).WithOne()
            .HasForeignKey(value => value.ListId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_list_entries_lists_list_id");
        builder.HasIndex(value => value.AccountId)
            .IsUnique()
            .HasFilter("kind = 'ToRead'")
            .HasDatabaseName("ux_lists_account_to_read");
    }
}
