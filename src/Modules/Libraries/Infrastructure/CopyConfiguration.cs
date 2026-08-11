using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class CopyConfiguration : IEntityTypeConfiguration<Copy>
{
    public void Configure(EntityTypeBuilder<Copy> builder)
    {
        builder.ToTable("copies", "libraries");

        builder.HasKey(c => c.Id);

        builder.Property(c => c.CatalogEntryId)
            .HasConversion(
                id => id.Value,
                value => new Catalog.Contracts.CatalogEditionId(value))
            .IsRequired();

        builder.Property(c => c.LibraryId)
            .IsRequired();
    }
}
