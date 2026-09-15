using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Features;
using Legivum.Modules.Intake.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Legivum.Modules.Intake;

public static class ModuleRegistration
{
    public static IServiceCollection AddIntakeModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<OpenLibraryOptions>()
            .Bind(configuration.GetSection(OpenLibraryOptions.SectionName))
            .Validate(
                OpenLibraryOptions.HasValidContact,
                "Intake:OpenLibrary:Contact must be an HTTPS URL or mailto URI with at most 200 characters.")
            .ValidateOnStart();
        services.AddOptions<KygmCatalogOptions>()
            .Bind(configuration.GetSection(KygmCatalogOptions.SectionName));
        services.AddOptions<GoogleBooksGdataOptions>()
            .Bind(configuration.GetSection(GoogleBooksGdataOptions.SectionName));
        services.AddSingleton(OpenLibraryRequestGate.OneRequestPerSecond());
        services.AddSingleton(KygmCatalogRequestGate.OneRequestPerSecond());
        services.AddSingleton(GoogleBooksGdataRequestGate.OneRequestPerSecond());
        services.AddScoped<IsbnIntakeLookupService>();
        services.AddScoped<IIsbnMetadataProvider, CompositeIsbnMetadataProvider>();
        services.AddHttpClient<OpenLibraryIsbnMetadataProvider>(client =>
            {
                client.BaseAddress = new Uri("https://openlibrary.org/");
                client.Timeout = Timeout.InfiniteTimeSpan;
                client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = System.Net.DecompressionMethods.GZip |
                    System.Net.DecompressionMethods.Deflate,
                ConnectTimeout = TimeSpan.FromSeconds(12),
            });
        services.AddTransient<IIsbnMetadataSource>(provider =>
            provider.GetRequiredService<OpenLibraryIsbnMetadataProvider>());
        services.AddHttpClient<KygmIsbnMetadataProvider>(client =>
            {
                client.BaseAddress = new Uri("https://koha.ekutuphane.gov.tr/");
                client.Timeout = Timeout.InfiniteTimeSpan;
                client.DefaultRequestHeaders.Accept.ParseAdd("application/xml, text/xml;q=0.9");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = System.Net.DecompressionMethods.GZip |
                    System.Net.DecompressionMethods.Deflate,
                ConnectTimeout = TimeSpan.FromSeconds(12),
            });
        services.AddTransient<IIsbnMetadataSource>(provider =>
            provider.GetRequiredService<KygmIsbnMetadataProvider>());
        services.AddHttpClient<GoogleBooksGdataIsbnMetadataProvider>(client =>
            {
                client.BaseAddress = new Uri("https://books.google.com/");
                client.Timeout = Timeout.InfiniteTimeSpan;
                client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = System.Net.DecompressionMethods.GZip |
                    System.Net.DecompressionMethods.Deflate,
                ConnectTimeout = TimeSpan.FromSeconds(12),
            });
        services.AddTransient<IIsbnMetadataSource>(provider =>
            provider.GetRequiredService<GoogleBooksGdataIsbnMetadataProvider>());
        return services;
    }
}
