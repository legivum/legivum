using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Features.Books;
using Legivum.Modules.Libraries.Features.Categories;
using Legivum.Modules.Libraries.Features.Copies;
using Legivum.Modules.Libraries.Features.Creation;
using Legivum.Modules.Libraries.Features.Imports;
using Legivum.Modules.Libraries.Features.Invitations;
using Legivum.Modules.Libraries.Features.Listing;
using Legivum.Modules.Libraries.Features.Locations;
using Legivum.Modules.Libraries.Features.Members;
using Legivum.Modules.Libraries.Features.PhoneCopies;
using Legivum.Modules.Libraries.Features.Search;
using Legivum.Modules.Libraries.Features.Sync;
using Legivum.Modules.Libraries.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Legivum.Modules.Libraries;

public static class ModuleRegistration
{
    public static IServiceCollection AddLibrariesModule(
        this IServiceCollection services,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<LibrarySyncOptions>().ValidateOnStart();
        if (configuration is not null)
            services.Configure<LibrarySyncOptions>(configuration.GetSection("LibrarySync"));
        services.TryAddSingleton<IValidateOptions<LibrarySyncOptions>, LibrarySyncOptionsValidator>();
        services.TryAddSingleton(provider =>
        {
            LibrarySyncOptions options = provider.GetRequiredService<IOptions<LibrarySyncOptions>>().Value;
            return new LibrarySyncPolicy(options.AccessLeaseDays, options.CursorLifetimeDays, options.RemovedRetentionDays);
        });
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                ILegivumModelConfiguration,
                LibrariesModelConfiguration>());
        services.AddScoped<CreateLibraryService>();
        services.AddScoped<AddLibraryBookService>();
        services.AddScoped<PromoteLibraryCatalogEntryService>();
        services.AddScoped<ReuseSharedLibraryBookService>();
        services.AddScoped<ListLibraryBooksService>();
        services.AddScoped<BookExportService>();
        services.AddScoped<LibraryBookMetadataService>();
        services.AddScoped<LibraryNameService>();
        services.AddScoped<BookCategoryService>();
        services.AddScoped<IAccountCategoryReader, AccountCategoryReader>();
        services.AddScoped<IAssistantCategoryPlanner, AssistantCategoryPlanner>();
        services.AddScoped<ILibraryBookImporter, LibraryBookImporter>();
        services.AddScoped<ILibraryBookImportUndo, LibraryBookImportUndo>();
        services.AddScoped<ICopiedLibraryRemover, CopiedLibraryRemover>();
        services.AddScoped<ILibraryReadingAccessReader, LibraryReadingAccessReader>();
        services.AddScoped<ILibraryReadingBookLocator, LibraryReadingBookLocator>();
        services.AddScoped<ILibraryTitleMatchReader, LibraryTitleMatchReader>();
        // Media replaces these when it is registered.
        services.TryAddScoped<ILibraryBookLookReader, NoLibraryBookLooks>();
        services.TryAddScoped<ILibraryBookCoverUse, NoLibraryBookCovers>();
        services.TryAddScoped<ILibraryBookCoverRemover, NoLibraryBookCoverRemover>();
        services.AddScoped<ILibraryBookAccessReader, LibraryBookAccessReader>();
        services.AddScoped<ListLibrariesService>();
        services.AddScoped<LibraryInvitationManagementService>();
        services.AddScoped<LibraryInvitationAcceptanceService>();
        services.AddScoped<InvitationRequestOriginPolicy>();
        services.AddSingleton<InvitationAcceptanceAbuseGuard>();
        services.AddScoped<LocationService>();
        services.AddScoped<CopyManagementService>();
        services.AddScoped<AccessibleBookSearchService>();
        services.AddScoped<MetadataSuggestionService>();
        services.AddScoped<IAccountBookReader, AccountBookReader>();
        services.AddScoped<IAssistantBookEditor, AssistantBookEditor>();
        services.AddScoped<LibraryMemberManagementService>();
        services.AddScoped<LibrarySyncRetention>();
        services.AddScoped<ILibraryPullReader, LibraryPullReader>();
        return services;
    }

    public static ILegivumModelConfiguration CreateModelConfiguration() =>
        new LibrariesModelConfiguration();

    public static IServiceCollection AddLibrarySyncCleanupWorker(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddHostedService<LibrarySyncCleanupWorker>();
        return services;
    }
}
