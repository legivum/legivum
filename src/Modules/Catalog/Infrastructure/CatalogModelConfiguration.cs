using Legivum.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class CatalogModelConfiguration : ILegivumModelConfiguration
{
    public int Order => 200;

    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasPostgresExtension("pg_trgm");
        modelBuilder.ApplyConfiguration(new WorkConfiguration());
        modelBuilder.ApplyConfiguration(new WorkTitleConfiguration());
        modelBuilder.ApplyConfiguration(new ContributorConfiguration());
        modelBuilder.ApplyConfiguration(new ContributorNameConfiguration());
        modelBuilder.ApplyConfiguration(new WorkContributionConfiguration());
        modelBuilder.ApplyConfiguration(new EditionConfiguration());
        modelBuilder.ApplyConfiguration(new EditionContributionConfiguration());
        modelBuilder.ApplyConfiguration(new EditionIdentifierConfiguration());
        modelBuilder.ApplyConfiguration(new LibraryEditionBindingConfiguration());
        modelBuilder.ApplyConfiguration(new CatalogWorkPromotionConfiguration());
        modelBuilder.ApplyConfiguration(new CatalogEditionPromotionConfiguration());
    }
}
