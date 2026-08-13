using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Libraries;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddLegivumPersistence(builder.Configuration);
builder.Services.AddIdentityAccessModule();
builder.Services.AddCatalogModule();
builder.Services.AddLibrariesModule();

using var host = builder.Build();
await host.StartAsync();

var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
await MigrationRunner.RunAsync(
    host.Services,
    lifetime.ApplicationStopping);

await host.StopAsync(CancellationToken.None);
