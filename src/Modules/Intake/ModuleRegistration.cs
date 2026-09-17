using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Features;
using Legivum.Modules.Intake.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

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
        services.AddOptions<GoogleBooksOptions>()
            .Bind(configuration.GetSection(GoogleBooksOptions.SectionName));
        services.AddSingleton(OpenLibraryRequestGate.OneRequestPerSecond());
        services.AddSingleton(KygmCatalogRequestGate.OneRequestPerSecond());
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
        if (configuration.GetValue<bool>($"{GoogleBooksOptions.SectionName}:Enabled"))
        {
            services.AddSingleton(GoogleBooksRequestGate.OneRequestPerSecond());
            services.AddSingleton(provider => GoogleBooksOptions.ResolveCredential(
                provider.GetRequiredService<IOptions<GoogleBooksOptions>>().Value));
            services.AddHttpClient<GoogleBooksIsbnMetadataProvider>(client =>
            {
                client.BaseAddress = new Uri("https://www.googleapis.com/");
                client.Timeout = Timeout.InfiniteTimeSpan;
                client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = System.Net.DecompressionMethods.GZip |
                    System.Net.DecompressionMethods.Deflate,
                ConnectTimeout = TimeSpan.FromSeconds(12),
            })
            .RedactLoggedHeaders(["X-Goog-Api-Key"]);
            services.AddTransient<IIsbnMetadataSource>(provider =>
                provider.GetRequiredService<GoogleBooksIsbnMetadataProvider>());
        }
        return services;
    }
}
