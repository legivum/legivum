using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Legivum.Host.Http;

internal static class OpenApiContractPolicy
{
    internal static Task CustomizeDocument(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext _,
        CancellationToken __)
    {
        document.Info.Title = ApiContract.Name;
        document.Info.Version = ApiContract.Version;
        document.Info.Description = "The versioned HTTP API for Legivum.";
        document.Servers =
        [
            new OpenApiServer
            {
                Url = "/",
            },
        ];

        return Task.CompletedTask;
    }

    internal static Task CustomizeSchema(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken _)
    {
        if (IsProblemDetailsStatus(context.JsonPropertyInfo?.AttributeProvider))
        {
            schema.Type = JsonSchemaType.Integer | JsonSchemaType.Null;
            schema.Format = "int32";
            schema.Pattern = null;
        }

        return Task.CompletedTask;
    }

    private static bool IsProblemDetailsStatus(
        ICustomAttributeProvider? attributeProvider) =>
        attributeProvider is PropertyInfo
        {
            Name: nameof(ProblemDetails.Status),
            DeclaringType: { } declaringType,
        }
        && typeof(ProblemDetails).IsAssignableFrom(declaringType);
}
