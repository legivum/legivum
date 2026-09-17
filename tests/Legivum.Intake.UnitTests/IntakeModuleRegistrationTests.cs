using Legivum.Modules.Intake;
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
        Assert.True(provider.GetRequiredService<IOptions<KygmCatalogOptions>>().Value.Enabled);
        Assert.Equal(2, provider.GetServices<IIsbnMetadataSource>().Count());
        Assert.False(provider.GetRequiredService<IOptions<GoogleBooksOptions>>().Value.Enabled);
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

        Assert.Equal(2, provider.GetServices<IIsbnMetadataSource>().Count());
    }

    [Fact]
    public void Registration_WhenModernGoogleBooksIsEnabled_AddsFallbackSource()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "test-google-books-key");
            using ServiceProvider provider = CreateProvider(new Dictionary<string, string?>
            {
                ["Intake:GoogleBooks:Enabled"] = "true",
                ["Intake:GoogleBooks:ApiKeyFile"] = path,
            });

            Assert.Equal(3, provider.GetServices<IIsbnMetadataSource>().Count());
            Assert.Contains(
                provider.GetServices<IIsbnMetadataSource>(),
                source => source is GoogleBooksIsbnMetadataProvider);
        }
        finally
        {
            File.Delete(path);
        }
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
