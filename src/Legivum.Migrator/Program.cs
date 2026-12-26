using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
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

using var host = builder.Build();
await host.StartAsync();

var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
await MigrationRunner.RunAsync(
    host.Services,
    lifetime.ApplicationStopping);

// A fresh self-hosted deployment must be able to sign in from the Android app
// straight after this one-shot run, with no extra administrative command.
await host.Services.EnsureNativeClientAsync(lifetime.ApplicationStopping);

await host.StopAsync(CancellationToken.None);
