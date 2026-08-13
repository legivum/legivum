using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Infrastructure;

internal static class RelationalModelBridgeConfiguration
{
    internal static void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity("Legivum.Modules.Catalog.Domain.Work")
            .HasOne("Legivum.Modules.Libraries.Domain.Library", null)
            .WithMany(null)
            .HasForeignKey("OwnerLibraryId")
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_works_libraries_owner_library_id");

        modelBuilder.Entity("Legivum.Modules.Catalog.Domain.Contributor")
            .HasOne("Legivum.Modules.Libraries.Domain.Library", null)
            .WithMany(null)
            .HasForeignKey("OwnerLibraryId")
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_contributors_libraries_owner_library_id");

        modelBuilder.Entity("Legivum.Modules.Catalog.Domain.Edition")
            .HasOne("Legivum.Modules.Libraries.Domain.Library", null)
            .WithMany(null)
            .HasForeignKey("OwnerLibraryId")
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_editions_libraries_owner_library_id");

        modelBuilder.Entity("Legivum.Modules.Catalog.Domain.LibraryEditionBinding")
            .HasOne("Legivum.Modules.Libraries.Domain.Library", null)
            .WithMany(null)
            .HasForeignKey("LibraryId")
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_library_editions_libraries_library_id");

        modelBuilder.Entity("Legivum.Modules.Libraries.Domain.Copy")
            .HasOne("Legivum.Modules.IdentityAccess.Domain.Account", null)
            .WithMany(null)
            .HasForeignKey("CreatedByAccountId")
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_copies_accounts_created_by_account_id");

        modelBuilder.Entity("Legivum.Modules.Libraries.Domain.Copy")
            .HasOne("Legivum.Modules.Catalog.Domain.LibraryEditionBinding", null)
            .WithMany(null)
            .HasForeignKey("CatalogEntryId", "LibraryId")
            .HasPrincipalKey("Id", "LibraryId")
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_copies_library_editions_catalog_entry_library");

        modelBuilder.Entity("Legivum.Modules.Libraries.Domain.Copy")
            .HasOne("Legivum.Modules.Catalog.Domain.LibraryEditionBinding", null)
            .WithMany(null)
            .HasForeignKey("CatalogEntryId", "LibraryId", "CatalogFormat")
            .HasPrincipalKey("Id", "LibraryId", "EditionFormat")
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_copies_library_editions_catalog_entry_library_format");
    }
}
