using Legivum.Modules.Catalog;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Legivum.Catalog.UnitTests;

public sealed class SharedCatalogEditionSearchReaderTests
{
    [Fact]
    public void Assemble_PreservesCandidateOrderAndContributorPositions()
    {
        Guid workId = Guid.CreateVersion7();
        Guid editionId = Guid.CreateVersion7();
        SharedCatalogSearchCandidate[] candidates =
        [
            new(
                editionId,
                workId,
                workId,
                "Republic",
                "A dialogue",
                "9780306406157",
                "Print"),
        ];

        IReadOnlyList<SharedCatalogEditionSearchItem> result =
            SharedCatalogEditionSearchReader.Assemble(
                candidates,
                [
                    new(workId, "Second", 1),
                    new(workId, "First", 0),
                ],
                [new(editionId, "Translator", 0)]);

        SharedCatalogEditionSearchItem item = Assert.Single(result);
        Assert.Equal(editionId, item.SharedEditionId);
        Assert.Equal(workId, item.WorkId);
        Assert.Equal(["First", "Second"], item.Authors);
        Assert.Equal(["Translator"], item.Translators);
    }

    [Fact]
    public void AddCatalogModule_RegistersSharedSearchReaderAsScopedContract()
    {
        var services = new ServiceCollection();
        services.AddCatalogModule();

        ServiceDescriptor descriptor = Assert.Single(
            services,
            value => value.ServiceType == typeof(ISharedCatalogEditionSearchReader));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(SharedCatalogEditionSearchReader), descriptor.ImplementationType);
    }
}
