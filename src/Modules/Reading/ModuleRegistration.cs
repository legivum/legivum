using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Reading.Features;
using Legivum.Modules.Reading.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Legivum.Modules.Reading;

public static class ModuleRegistration
{
    public static IServiceCollection AddReadingModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                ILegivumModelConfiguration,
                ReadingModelConfiguration>());
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ReadingTitles>();
        services.AddScoped<ReadingService>();
        services.AddScoped<IReadingProgressMutationPort>(provider =>
            provider.GetRequiredService<ReadingService>());
        services.AddScoped<ReadingSessionService>();
        services.AddScoped<IAccountReadingReader, AccountReadingReader>();
        services.AddScoped<IOpenReadingReader, OpenReadingReader>();
        services.AddScoped<IFinishedReadingCounter, FinishedReadingCounter>();
        services.AddScoped<WorkRatingService>();
        services.AddScoped<ReadingNoteService>();
        services.AddScoped<IAccountReadingNoteReader, AccountReadingNoteReader>();
        services.AddScoped<IAssistantReadings, AssistantReadings>();
        services.AddScoped<IReadingImporter, ReadingImporter>();
        services.AddScoped<IReadingImportUndo, ReadingImportUndo>();
        services.AddScoped<ICopiedReadingRemover, CopiedReadingRemover>();
        return services;
    }

    public static ILegivumModelConfiguration CreateModelConfiguration() =>
        new ReadingModelConfiguration();
}
