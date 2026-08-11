using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Libraries.Infrastructure;

internal static class RelationalModelBridgeConfiguration
{
    public static void ConfigureCrossModuleBoundaries(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity("Legivum.Modules.Libraries.Domain.Copy")
            .HasOne("Legivum.Modules.Catalog.Domain.LibraryEditionBinding")
            .WithMany()
            .HasForeignKey("CatalogEntryId", "LibraryId")
            .HasPrincipalKey("Legivum.Modules.Catalog.Domain.LibraryEditionBinding", "Id", "LibraryId")
            .HasConstraintName("fk_copies_library_editions");
    }
}
