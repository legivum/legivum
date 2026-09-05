using Legivum.BuildingBlocks.Persistence;
using Legivum.BuildingBlocks.Security;
using Legivum.Host.Health;
using Legivum.Host.Http;
using Legivum.Host.Observability;
using Legivum.Host.Security;
using Legivum.Modules.Catalog;
using Legivum.Modules.Catalog.Endpoints;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.IdentityAccess.Endpoints;
using Legivum.Modules.Intake;
using Legivum.Modules.Intake.Endpoints;
using Legivum.Modules.Libraries;
using Legivum.Modules.Libraries.Endpoints;
using Legivum.Modules.Reading;
using Legivum.Modules.Reading.Endpoints;
using Legivum.Modules.Sync;
using Legivum.Modules.Sync.Endpoints;
using Microsoft.OpenApi;
using OpenTelemetry;

namespace Legivum.Host;

internal static class HostApplication
{
    internal static WebApplication Build(
        string[] args,
        Action<WebApplicationBuilder>? configureForTests = null,
        Action<OpenTelemetryBuilder>?
            configureTelemetryExportersForTests = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        Uri canonicalOrigin = CanonicalOriginPolicy.Resolve(builder.Configuration);
        builder.Logging.AddLegivumLogging();
        builder.Services.AddLegivumPersistence(builder.Configuration);
        builder.Services.AddLegivumDataProtection();
        builder.Services.AddIdentityAccessModule(
            forceSecureCookies: canonicalOrigin.Scheme == Uri.UriSchemeHttps);
        builder.Services.AddCatalogModule();
        builder.Services.AddIntakeModule(builder.Configuration);
        builder.Services.AddLibrariesModule();
        builder.Services.AddReadingModule();
        builder.Services.AddSyncModule();
        builder.Services.AddLegivumObservability(
            builder.Configuration,
            configureTelemetryExportersForTests);
        builder.Services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = ProblemDetailsPolicy.Customize;
        });
        builder.Services.AddOpenApi(ApiContract.DocumentName, options =>
        {
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
            options.AddDocumentTransformer(
                OpenApiContractPolicy.CustomizeDocument);
            options.AddSchemaTransformer(
                OpenApiContractPolicy.CustomizeSchema);
        });
        builder.Services.AddExceptionHandler<SafeExceptionHandler>();
        configureForTests?.Invoke(builder);

        var app = builder.Build();
        if (canonicalOrigin.Scheme == Uri.UriSchemeHttps)
        {
            // The canonical origin is operator-owned startup configuration, not
            // request input. It is therefore safe to project its HTTPS scheme
            // onto internal HTTP requests from a TLS-terminating proxy.
            app.Use(static (context, next) =>
            {
                context.Request.Scheme = Uri.UriSchemeHttps;
                return next(context);
            });
        }
        app.UseExceptionHandler();
        app.UseLegivumHealthEndpoints();
        app.UseLegivumStaticDelivery(app.Environment);
        app.MapLegivumSpaFallback(app.Environment);
        app.UseStatusCodePages();
        app.MapApiContract();
        app.MapIdentityAccessEndpoints();
        app.MapCatalogEndpoints();
        app.MapIntakeEndpoints();
        app.MapLibrariesEndpoints();
        app.MapReadingEndpoints();
        app.MapSyncEndpoints();
        return app;
    }
}
