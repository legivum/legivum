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
        services.AddSingleton(OpenLibraryRequestGate.OneRequestPerSecond());
        services.AddScoped<IsbnIntakeLookupService>();
        services.AddHttpClient<IIsbnMetadataProvider, OpenLibraryIsbnMetadataProvider>(client =>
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
        return services;
    }
}
