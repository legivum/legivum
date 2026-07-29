using Legivum.BuildingBlocks.Modularity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Legivum.Foundation.Tests.Modularity;

public sealed class ModuleRegistryTests
{
    [Fact]
    public void AddServices_InvokesModulesInDeclaredOrder()
    {
        var calls = new List<string>();
        var registry = new ModuleRegistry(
        [
            new FirstProbeModule(calls),
            new SecondProbeModule(calls),
        ]);

        registry.AddServices(
            new ServiceCollection(),
            new ConfigurationBuilder().Build());

        Assert.Equal(["first:services", "second:services"], calls);
    }

    [Fact]
    public void MapEndpoints_InvokesModulesInDeclaredOrder()
    {
        var calls = new List<string>();
        var registry = new ModuleRegistry(
        [
            new FirstProbeModule(calls),
            new SecondProbeModule(calls),
        ]);
        var app = WebApplication.CreateBuilder().Build();

        registry.MapEndpoints(app);

        Assert.Equal(["first:endpoints", "second:endpoints"], calls);
    }

    [Fact]
    public void Constructor_WhenModuleTypeIsDuplicated_Throws()
    {
        var calls = new List<string>();

        var exception = Assert.Throws<ArgumentException>(
            () => new ModuleRegistry(
            [
                new FirstProbeModule(calls),
                new FirstProbeModule(calls),
            ]));

        Assert.Equal("modules", exception.ParamName);
    }

    [Fact]
    public void Constructor_WhenSourceCollectionChanges_KeepsOriginalModules()
    {
        var calls = new List<string>();
        var modules = new List<ILegivumModule>
        {
            new FirstProbeModule(calls),
        };
        var registry = new ModuleRegistry(modules);
        modules.Clear();

        registry.AddServices(
            new ServiceCollection(),
            new ConfigurationBuilder().Build());

        Assert.Equal(["first:services"], calls);
    }

    private sealed class FirstProbeModule(List<string> calls) : ILegivumModule
    {
        public void AddServices(
            IServiceCollection services,
            IConfiguration configuration)
        {
            calls.Add("first:services");
        }

        public void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
            calls.Add("first:endpoints");
        }
    }

    private sealed class SecondProbeModule(List<string> calls) : ILegivumModule
    {
        public void AddServices(
            IServiceCollection services,
            IConfiguration configuration)
        {
            calls.Add("second:services");
        }

        public void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
            calls.Add("second:endpoints");
        }
    }
}
