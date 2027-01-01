using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Intake;
using Legivum.Modules.Libraries;
using Legivum.Modules.Media;
using Legivum.Modules.Planning;
using Legivum.Modules.Reading;
using Legivum.Modules.Sync;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddLegivumPersistence(builder.Configuration);
builder.Services.AddIdentityAccessModule();
builder.Services.AddCatalogModule();
builder.Services.AddLibrariesModule();
builder.Services.AddMediaModule();
builder.Services.AddReadingModule();
builder.Services.AddPlanningModule();
builder.Services.AddSyncModule();
builder.Services.AddIntakePersistence();

using var host = builder.Build();
var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
try
{
    await MigrationRunner.WaitForDatabaseAsync(
        host.Services,
        TimeSpan.FromMinutes(1),
        lifetime.ApplicationStopping);
    await host.StartAsync();
    await MigrationRunner.RunAsync(
        host.Services,
        lifetime.ApplicationStopping);

    // A fresh self-hosted deployment must be able to sign in from the Android app
    // straight after this one-shot run, with no extra administrative command.
    await host.Services.EnsureNativeClientAsync(lifetime.ApplicationStopping);
}
catch (Exception exception)
{
    // Left unhandled, this would abort the process. As the first process of a
    // container it does not end then, and whoever waits for it waits forever.
    await Console.Error.WriteLineAsync($"The database was not migrated: {exception}");
    return 1;
}

await host.StopAsync(CancellationToken.None);
return 0;
