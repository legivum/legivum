using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Media.Features.Covers;
using Legivum.Modules.Media.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Legivum.Modules.Media;

public static class ModuleRegistration
{
    public static IServiceCollection AddMediaModule(this IServiceCollection services, IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ILegivumModelConfiguration, MediaModelConfiguration>());
        services.TryAddSingleton<CoverImageProcessor>();
        services.AddOptions<CoverStorageOptions>();
        if (configuration is not null) services.Configure<CoverStorageOptions>(configuration.GetSection("Media"));
        services.TryAddSingleton<ICoverObjectStore, FileSystemCoverObjectStore>();
        services.AddScoped<BookCoverService>();
        // Replace the Libraries defaults, whichever module registers first.
        services.RemoveAll<ILibraryBookLookReader>();
        services.AddScoped<ILibraryBookLookReader, LibraryBookLookReader>();
        services.RemoveAll<ILibraryBookCoverUse>();
        services.AddScoped<ILibraryBookCoverUse, LibraryBookCoverUse>();
        services.RemoveAll<ILibraryBookCoverRemover>();
        services.AddScoped<ILibraryBookCoverRemover, LibraryBookCoverRemover>();
        return services;
    }

    public static IServiceCollection AddMediaCleanupWorker(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddHostedService<CoverCleanupWorker>();
        return services;
    }

    public static ILegivumModelConfiguration CreateModelConfiguration() => new MediaModelConfiguration();
}
