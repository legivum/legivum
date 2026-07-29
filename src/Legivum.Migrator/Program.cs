using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddLegivumPersistence(builder.Configuration);

using var host = builder.Build();
await host.StartAsync();

var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
await MigrationRunner.RunAsync(
    host.Services,
    lifetime.ApplicationStopping);

await host.StopAsync(CancellationToken.None);
