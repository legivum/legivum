using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Domain;
using Legivum.Modules.IdentityAccess.Features.SetupCompletion;
using Legivum.Modules.IdentityAccess.Features.SetupLink;
using Legivum.Modules.IdentityAccess.Infrastructure;
using Microsoft.AspNetCore.Identity;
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
        services.Configure<PasswordHasherOptions>(options =>
        {
            options.CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3;
            options.IterationCount = 220_000;
        });
        services.AddScoped<IPasswordHasher<Account>, PasswordHasher<Account>>();
        services.AddScoped<ISetupLinkIssuer, SetupLinkIssuer>();
        services.AddScoped<SetupCompletionService>();
        return services;
    }

    public static ILegivumModelConfiguration CreateModelConfiguration() =>
        new IdentityAccessModelConfiguration();
}
