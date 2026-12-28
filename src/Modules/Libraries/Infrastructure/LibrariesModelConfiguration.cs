using Legivum.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class LibrariesModelConfiguration : ILegivumModelConfiguration
{
    public int Order => 300;

    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfiguration(new LibraryConfiguration());
        modelBuilder.ApplyConfiguration(new LibraryInvitationConfiguration());
        modelBuilder.ApplyConfiguration(new LibraryMembershipConfiguration());
        modelBuilder.ApplyConfiguration(new AccountLibrarySyncStateConfiguration());
        modelBuilder.ApplyConfiguration(new LibraryMembershipChangeConfiguration());
        modelBuilder.ApplyConfiguration(new LibrarySyncStreamConfiguration());
        modelBuilder.ApplyConfiguration(new CopyConfiguration());
        modelBuilder.ApplyConfiguration(new LocationConfiguration());
        modelBuilder.ApplyConfiguration(new CopyLocationHistoryConfiguration());
        modelBuilder.ApplyConfiguration(new BookCategoryConfiguration());
        modelBuilder.ApplyConfiguration(new BookCategoryAssignmentConfiguration());
        modelBuilder.ApplyConfiguration(new CategoryPlanConfiguration());
        RelationalModelBridgeConfiguration.Configure(modelBuilder);
    }
}
