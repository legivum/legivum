using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Intake;
using Legivum.Modules.Libraries;
using Legivum.Modules.Planning;
using Legivum.Modules.Reading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class CatalogModelTests
{
    [Fact]
    public void CanonicalModel_ContainsTheExactCopyCatalogBridge()
    {
        var services = new ServiceCollection();
        services.AddIdentityAccessModule();
        services.AddCatalogModule();
        services.AddLibrariesModule();
        services.AddReadingModule();
        services.AddSyncModule();
        services.AddMediaModule();
        services.AddPlanningModule();
        services.AddIntakePersistence();

        var options = new DbContextOptionsBuilder<LegivumDbContext>()
            .UseNpgsql("Host=localhost;Database=legivum")
            .Options;
        using ServiceProvider provider = services.BuildServiceProvider();
        ILegivumModelConfiguration[] configurations = provider
            .GetServices<ILegivumModelConfiguration>()
            .ToArray();
        Assert.Equal([100, 200, 300, 400, 500, 600, 700, 800], configurations.Select(value => value.Order));

        using var context = new LegivumDbContext(
            options,
            configurations.Reverse());

        var copy = context.Model.FindEntityType(
            "Legivum.Modules.Libraries.Domain.Copy");
        Assert.NotNull(copy);
        string[] foreignKeys = copy!.GetForeignKeys()
            .Select(foreignKey => foreignKey.GetConstraintName())
            .Where(name => name is not null)
            .Cast<string>()
            .ToArray();

        Assert.Contains(
            "fk_copies_library_editions_catalog_entry_library",
            foreignKeys);
        Assert.Contains(
            "fk_copies_library_editions_catalog_entry_library_format",
            foreignKeys);
    }
}
