using Legivum.BuildingBlocks.Persistence;
using Legivum.Host.Http;
using Legivum.Host.Observability;
using Microsoft.OpenApi;

namespace Legivum.Host;

internal static class HostApplication
{
    internal static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddLegivumPersistence(builder.Configuration);
        builder.Services.AddLegivumObservability(builder.Configuration);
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

        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.MapApiContract();
        return app;
    }
}
