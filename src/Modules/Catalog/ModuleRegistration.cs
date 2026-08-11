using Microsoft.Extensions.DependencyInjection;

namespace Legivum.Modules.Catalog;

public static class ModuleRegistration
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services)
    {
        return services;
    }
}
