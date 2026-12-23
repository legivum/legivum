using Legivum.Modules.Intake;
using Legivum.Modules.Intake.Features;
using Legivum.Modules.Intake.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Legivum.Intake.UnitTests;

public sealed class IntakeModuleRegistrationTests
{
    [Fact]
    public void Registration_EnablesOpenLibraryByDefault()
    {
        using ServiceProvider provider = CreateProvider(
            new Dictionary<string, string?>());

        Assert.True(provider.GetRequiredService<IOptions<OpenLibraryOptions>>().Value.Enabled);
        Assert.IsType<OpenLibraryIsbnMetadataProvider>(
            Assert.Single(provider.GetServices<IIsbnMetadataSource>()));
        Assert.IsType<CompositeIsbnMetadataProvider>(
            provider.GetRequiredService<Legivum.Modules.Intake.Contracts.IIsbnMetadataProvider>());
    }

    [Fact]
    public void Registration_DoesNotReEnableLegacyFeedFromConfiguration()
    {
        using ServiceProvider provider = CreateProvider(new Dictionary<string, string?>
        {
            ["Intake:GoogleBooksGdata:Enabled"] = "true",
        });

        Assert.Single(provider.GetServices<IIsbnMetadataSource>());
    }

    [Fact]
    public void Registration_AsksALibraryOnlyWhenOneIsConfigured()
    {
        using ServiceProvider provider = CreateProvider(new Dictionary<string, string?>
        {
            ["Intake:LibraryCatalog:Name"] = "City Library",
            ["Intake:LibraryCatalog:Host"] = "catalog.example",
            ["Intake:LibraryCatalog:Database"] = "books",
        });

        Assert.Equal(2, provider.GetServices<IIsbnMetadataSource>().Count());
        Assert.Equal(2, provider.GetServices<IBookTextSearchSource>().Count());
    }

    [Theory]
    [InlineData("not a host", "books")]
    [InlineData("catalog.example", "")]
    public void Registration_RejectsAnIncompleteLibrary(string host, string database)
    {
        using ServiceProvider provider = CreateProvider(new Dictionary<string, string?>
        {
            ["Intake:LibraryCatalog:Name"] = "City Library",
            ["Intake:LibraryCatalog:Host"] = host,
            ["Intake:LibraryCatalog:Database"] = database,
        });

        Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<LibraryCatalogOptions>>().Value);
    }

    [Fact]
    public void Registration_RejectsUnsafeContactConfiguration()
    {
        using ServiceProvider provider = CreateProvider(new Dictionary<string, string?>
        {
            ["Intake:OpenLibrary:Contact"] = "http://example.com/contact",
        });

        Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<OpenLibraryOptions>>().Value);
    }

    private static ServiceProvider CreateProvider(
        IReadOnlyDictionary<string, string?> values)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        var services = new ServiceCollection();
        services.AddIntakeModule(configuration);
        return services.BuildServiceProvider();
    }
}
