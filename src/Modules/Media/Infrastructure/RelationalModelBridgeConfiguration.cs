using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Media.Infrastructure;

internal static class RelationalModelBridgeConfiguration
{
    internal static void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity("Legivum.Modules.Media.Domain.BookCover")
            .HasOne("Legivum.Modules.Catalog.Domain.LibraryEditionBinding", null)
            .WithMany(null)
            .HasForeignKey("CatalogEntryId", "LibraryId")
            .HasPrincipalKey("Id", "LibraryId")
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_book_covers_library_editions_entry_library");
    }
}
