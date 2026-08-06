using Legivum.BuildingBlocks.Persistence;
using Legivum.Host.Health;
using Legivum.Host.Http;
using Legivum.Host.Observability;
using Legivum.Host.Security;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.IdentityAccess.Endpoints;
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
        builder.Logging.AddLegivumLogging();
        builder.Services.AddLegivumPersistence(builder.Configuration);
        builder.Services.AddLegivumDataProtection(builder.Configuration);
        builder.Services.AddIdentityAccessModule();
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
        app.UseExceptionHandler();
        app.UseLegivumHealthEndpoints();
        app.UseLegivumStaticDelivery(app.Environment);
        app.MapLegivumSpaFallback(app.Environment);
        app.UseStatusCodePages();
        app.MapApiContract();
        app.MapIdentityAccessEndpoints();
        return app;
    }
}
