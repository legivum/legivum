using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Legivum.BuildingBlocks.Modularity;

public sealed class ModuleRegistry
{
    private readonly ILegivumModule[] modules;

    public static ModuleRegistry Empty { get; } = new([]);

    public ModuleRegistry(IEnumerable<ILegivumModule> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);

        this.modules = modules.ToArray();
        var moduleTypes = new HashSet<Type>();

        foreach (var module in this.modules)
        {
            if (module is null)
            {
                throw new ArgumentException(
                    "The module collection cannot contain null values.",
                    nameof(modules));
            }

            if (!moduleTypes.Add(module.GetType()))
            {
                throw new ArgumentException(
                    $"Module type '{module.GetType().FullName}' is registered more than once.",
                    nameof(modules));
            }
        }
    }

    public IServiceCollection AddServices(
        IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        foreach (var module in modules)
        {
            module.AddServices(services, configuration);
        }

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        foreach (var module in modules)
        {
            module.MapEndpoints(endpoints);
        }

        return endpoints;
    }
}
