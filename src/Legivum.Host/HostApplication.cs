using Legivum.BuildingBlocks.Modularity;

namespace Legivum.Host;

internal static class HostApplication
{
    internal static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        var modules = ModuleRegistry.Empty;

        modules.AddServices(builder.Services, builder.Configuration);

        var app = builder.Build();
        modules.MapEndpoints(app);

        return app;
    }
}
