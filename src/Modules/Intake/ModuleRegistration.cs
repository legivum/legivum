using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Features;
using Legivum.Modules.Intake.Features.Imports;
using Legivum.Modules.Intake.Features.PhoneCopies;
using Legivum.Modules.Intake.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
        services.AddIntakePersistence();
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<OpenLibraryOptions>()
            .Bind(configuration.GetSection(OpenLibraryOptions.SectionName))
            .Validate(
                OpenLibraryOptions.HasValidContact,
                "Intake:OpenLibrary:Contact must be an HTTPS URL or mailto URI with at most 200 characters.")
            .ValidateOnStart();
        services.AddOptions<KygmCatalogOptions>()
            .Bind(configuration.GetSection(KygmCatalogOptions.SectionName));
        services.AddSingleton(OpenLibraryRequestGate.OneRequestPerSecond());
        services.AddSingleton(KygmCatalogRequestGate.OneRequestPerSecond());
        services.AddScoped<IsbnIntakeLookupService>();
        services.AddScoped<BookImportService>();
        services.AddScoped<BookImportUndoService>();
        services.AddScoped<LibraryTakeBackService>();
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
        // A source that is off must not make every answer look incomplete.
        if (configuration.GetSection(KygmCatalogOptions.SectionName)
            .GetValue(nameof(KygmCatalogOptions.Enabled), new KygmCatalogOptions().Enabled))
        {
            services.AddTransient<IIsbnMetadataSource>(provider =>
                provider.GetRequiredService<KygmIsbnMetadataProvider>());
        }
        AddTurkishUnionCatalog(services, configuration);
        AddTextSearch(services, configuration);
        return services;
    }

    /// <summary>Only the tables, for a program that asks no outside catalogue.</summary>
    public static IServiceCollection AddIntakePersistence(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ILegivumModelConfiguration, IntakeModelConfiguration>());
        return services;
    }

    public static ILegivumModelConfiguration CreateModelConfiguration() =>
        new IntakeModelConfiguration();

    private static void AddTurkishUnionCatalog(
        IServiceCollection services,
        IConfiguration configuration)
    {
        if (!configuration.GetSection(TurkishUnionCatalogOptions.SectionName)
            .GetValue(nameof(TurkishUnionCatalogOptions.Enabled), new TurkishUnionCatalogOptions().Enabled))
        {
            return;
        }
        services.AddSingleton(TurkishUnionCatalogRequestGate.OneRequestPerSecond());
        services.AddHttpClient<TurkishUnionCatalogSource>(client =>
            {
                client.BaseAddress = new Uri("https://toplukatalog.tr/");
                client.Timeout = Timeout.InfiniteTimeSpan;
                client.DefaultRequestHeaders.Accept.ParseAdd("text/html");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = System.Net.DecompressionMethods.GZip |
                    System.Net.DecompressionMethods.Deflate,
                ConnectTimeout = TimeSpan.FromSeconds(5),
            });
        services.AddTransient<IIsbnMetadataSource>(provider =>
            provider.GetRequiredService<TurkishUnionCatalogSource>());
        services.AddTransient<IBookTextSearchSource>(provider =>
            provider.GetRequiredService<TurkishUnionCatalogSource>());
    }

    private static void AddTextSearch(
        IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddScoped<BookTextSearchService>();
        // Off is not the same as silent, which would make every search incomplete.
        if (configuration.GetSection(OpenLibraryOptions.SectionName)
            .GetValue(nameof(OpenLibraryOptions.Enabled), new OpenLibraryOptions().Enabled))
        {
            services.AddTransient<IBookTextSearchSource>(provider =>
                provider.GetRequiredService<OpenLibraryIsbnMetadataProvider>());
        }

        IConfigurationSection section = configuration.GetSection(LibraryCatalogOptions.SectionName);
        services.AddOptions<LibraryCatalogOptions>()
            .Bind(section)
            .Validate(
                LibraryCatalogOptions.IsValid,
                "Intake:LibraryCatalog needs a Host, a Port, a Database and a Name.")
            .ValidateOnStart();
        if (section.Get<LibraryCatalogOptions>() is not { IsConfigured: true })
        {
            return;
        }
        services.AddSingleton(LibraryCatalogRequestGate.OneRequestPerSecond());
        services.AddTransient(provider =>
        {
            LibraryCatalogOptions options =
                provider.GetRequiredService<IOptions<LibraryCatalogOptions>>().Value;
            return new LibraryCatalogSource(
                new Z3950Client(options),
                options,
                provider.GetRequiredService<LibraryCatalogRequestGate>());
        });
        services.AddTransient<IIsbnMetadataSource>(provider =>
            provider.GetRequiredService<LibraryCatalogSource>());
        services.AddTransient<IBookTextSearchSource>(provider =>
            provider.GetRequiredService<LibraryCatalogSource>());
    }
}
