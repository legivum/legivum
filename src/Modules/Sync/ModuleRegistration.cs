using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Sync.Features;
using Legivum.Modules.Sync.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Legivum.Modules.Sync;

public static class ModuleRegistration
{
    public static IServiceCollection AddSyncModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                ILegivumModelConfiguration,
                SyncModelConfiguration>());
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<SyncOperationReceiptPersistence>();
        services.AddScoped<ReadingProgressSyncService>();
        services.AddDataProtection();
        services.AddSingleton<LibraryPullCursorCodec>();
        services.AddScoped<LibraryPullService>();
        return services;
    }

    public static ILegivumModelConfiguration CreateModelConfiguration() =>
        new SyncModelConfiguration();
}
