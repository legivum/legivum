using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Features.SetupLink;
using Legivum.Modules.IdentityAccess.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Legivum.Modules.IdentityAccess;

public static class ModuleRegistration
{
    public static IServiceCollection AddIdentityAccessModule(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                ILegivumModelConfiguration,
                IdentityAccessModelConfiguration>());
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ISetupLinkIssuer, SetupLinkIssuer>();
        return services;
    }

    public static ILegivumModelConfiguration CreateModelConfiguration() =>
        new IdentityAccessModelConfiguration();
}
