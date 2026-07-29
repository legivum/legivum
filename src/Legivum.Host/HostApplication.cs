using Legivum.BuildingBlocks.Persistence;

namespace Legivum.Host;

internal static class HostApplication
{
    internal static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddLegivumPersistence(builder.Configuration);
        return builder.Build();
    }
}
