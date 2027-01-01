using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Legivum.Modules.Catalog;

public static class ModuleRegistration
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                ILegivumModelConfiguration,
                CatalogModelConfiguration>());
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ICatalogDraftWriter, CatalogDraftWriter>();
        services.AddScoped<ICatalogDraftRemover, CatalogDraftRemover>();
        services.AddScoped<ICatalogPromotionService, CatalogPromotionService>();
        services.AddScoped<ISharedCatalogBindingWriter, SharedCatalogBindingWriter>();
        services.AddScoped<
            ISharedCatalogEditionSearchReader,
            SharedCatalogEditionSearchReader>();
        services.AddScoped<ICatalogBookProjectionReader, CatalogBookProjectionReader>();
        services.AddScoped<ICatalogEditionFactsReader, CatalogEditionFactsReader>();
        services.AddScoped<ICatalogLocalMetadataStore, CatalogLocalMetadataStore>();
        services.AddScoped<ICatalogNameStore, CatalogNameStore>();
        services.AddScoped<ICatalogReadingTargetReader, CatalogReadingTargetReader>();
        return services;
    }

    public static ILegivumModelConfiguration CreateModelConfiguration() =>
        new CatalogModelConfiguration();
}
