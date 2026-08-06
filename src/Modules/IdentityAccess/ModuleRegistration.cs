using Microsoft.Extensions.DependencyInjection;

namespace Legivum.Modules.IdentityAccess;

public static class ModuleRegistration
{
    public static IServiceCollection AddIdentityAccessModule(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
