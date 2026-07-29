using Legivum.BuildingBlocks.Persistence;
using Legivum.Host.Http;
using Microsoft.OpenApi;

namespace Legivum.Host;

internal static class HostApplication
{
    internal static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddLegivumPersistence(builder.Configuration);
        builder.Services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = ProblemDetailsPolicy.Customize;
        });
        builder.Services.AddOpenApi(ApiContract.DocumentName, options =>
        {
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = ApiContract.Name;
                document.Info.Version = ApiContract.Version;
                document.Info.Description =
                    "The versioned HTTP API for Legivum.";
                return Task.CompletedTask;
            });
        });

        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.MapApiContract();
        return app;
    }
}
