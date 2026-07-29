using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Legivum.BuildingBlocks.Modularity;

public interface ILegivumModule
{
    void AddServices(
        IServiceCollection services,
        IConfiguration configuration);

    void MapEndpoints(IEndpointRouteBuilder endpoints);
}
