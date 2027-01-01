using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Planning.Features.Goals;
using Legivum.Modules.Planning.Features.ToRead;
using Legivum.Modules.Planning.Infrastructure;
using Legivum.Modules.Reading.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Legivum.Modules.Planning;

public static class ModuleRegistration
{
    public static IServiceCollection AddPlanningModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                ILegivumModelConfiguration,
                PlanningModelConfiguration>());
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ToReadStore>();
        services.AddScoped<ToReadProjector>();
        services.AddScoped<ToReadService>();
        services.AddScoped<IToReadImporter, ToReadImporter>();
        services.AddScoped<IToReadImportUndo, ToReadImportUndo>();
        services.AddScoped<ICopiedToReadReader, CopiedToReadReader>();
        services.AddScoped<YearlyGoalService>();
        services.AddScoped<IAccountGoalReader>(provider => provider.GetRequiredService<YearlyGoalService>());
        services.AddScoped<IAssistantToReadList, AssistantToReadList>();
        services.AddScoped<IAssistantGoal, AssistantGoal>();
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IReadingCompletionHandler, FinishedBookHandler>());
        return services;
    }

    public static ILegivumModelConfiguration CreateModelConfiguration() =>
        new PlanningModelConfiguration();
}
