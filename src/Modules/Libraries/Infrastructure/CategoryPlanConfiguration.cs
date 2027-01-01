using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class CategoryPlanConfiguration : IEntityTypeConfiguration<CategoryPlan>
{
    public void Configure(EntityTypeBuilder<CategoryPlan> builder)
    {
        builder.ToTable("category_plans", "libraries", table =>
        {
            table.HasCheckConstraint("ck_category_plans_token_hash", "octet_length(token_hash) = 32");
            table.HasCheckConstraint("ck_category_plans_book_count", "book_count BETWEEN 0 AND 200");
            table.HasCheckConstraint(
                "ck_category_plans_timestamps",
                "created_at < expires_at AND " +
                "(carried_out_at IS NULL OR (carried_out_at >= created_at AND carried_out_at < expires_at)) AND " +
                "(undone_at IS NULL OR (carried_out_at IS NOT NULL AND undone_at >= carried_out_at))");
        });
        builder.HasKey(value => value.Id).HasName("pk_category_plans");
        builder.Property(value => value.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(value => value.LibraryId).HasColumnName("library_id");
        builder.Property(value => value.AccountId).HasColumnName("account_id");
        builder.Property(value => value.CredentialId).HasColumnName("credential_id");
        builder.Property(value => value.TokenHash).HasColumnName("token_hash");
        builder.Property(value => value.Content).HasColumnName("content").HasColumnType("jsonb");
        builder.Property(value => value.BookCount).HasColumnName("book_count");
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
        builder.Property(value => value.ExpiresAt).HasColumnName("expires_at");
        builder.Property(value => value.CarriedOutAt).HasColumnName("carried_out_at");
        builder.Property(value => value.UndoneAt).HasColumnName("undone_at");
        builder.HasOne<Library>().WithMany()
            .HasForeignKey(value => value.LibraryId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_category_plans_libraries_library_id");
        builder.HasIndex(value => value.TokenHash)
            .IsUnique()
            .HasDatabaseName("ux_category_plans_token_hash");
        builder.HasIndex(value => value.AccountId)
            .HasDatabaseName("ix_category_plans_account_id");
        builder.HasIndex(value => value.LibraryId)
            .HasDatabaseName("ix_category_plans_library_id");
    }
}
