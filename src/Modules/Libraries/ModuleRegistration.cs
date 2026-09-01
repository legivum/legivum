using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Features.Books;
using Legivum.Modules.Libraries.Features.Copies;
using Legivum.Modules.Libraries.Features.Creation;
using Legivum.Modules.Libraries.Features.Invitations;
using Legivum.Modules.Libraries.Features.Listing;
using Legivum.Modules.Libraries.Features.Locations;
using Legivum.Modules.Libraries.Features.Members;
using Legivum.Modules.Libraries.Features.Search;
using Legivum.Modules.Libraries.Features.Sync;
using Legivum.Modules.Libraries.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Legivum.Modules.Libraries;

public static class ModuleRegistration
{
    public static IServiceCollection AddLibrariesModule(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                ILegivumModelConfiguration,
                LibrariesModelConfiguration>());
        services.AddScoped<LibrarySyncMutationWriter>();
        services.AddScoped<LibrarySyncCleanupService>();
        services.AddHostedService<LibrarySyncCleanupWorker>();
        services.AddScoped<ILibraryPullProjectionReader, LibraryPullProjectionReader>();
        services.AddScoped<CreateLibraryService>();
        services.AddScoped<AddLibraryBookService>();
        services.AddScoped<PromoteLibraryCatalogEntryService>();
        services.AddScoped<ReuseSharedLibraryBookService>();
        services.AddScoped<ListLibraryBooksService>();
        services.AddScoped<LibraryBookMetadataService>();
        services.AddScoped<ILibraryReadingAccessReader, LibraryReadingAccessReader>();
        services.AddScoped<ListLibrariesService>();
        services.AddScoped<LibraryInvitationManagementService>();
        services.AddScoped<LibraryInvitationAcceptanceService>();
        services.AddScoped<InvitationRequestOriginPolicy>();
        services.AddSingleton<InvitationAcceptanceAbuseGuard>();
        services.AddScoped<LocationService>();
        services.AddScoped<CopyManagementService>();
        services.AddScoped<AccessibleBookSearchService>();
        services.AddScoped<LibraryMemberManagementService>();
        return services;
    }

    public static ILegivumModelConfiguration CreateModelConfiguration() =>
        new LibrariesModelConfiguration();
}
