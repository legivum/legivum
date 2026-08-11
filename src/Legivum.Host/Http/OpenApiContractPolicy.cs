using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Legivum.Host.Http;

internal static class OpenApiContractPolicy
{
    private const string CookieAuthenticationScheme = "cookieAuth";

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
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??=
            new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[CookieAuthenticationScheme] =
            new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.ApiKey,
                In = ParameterLocation.Cookie,
                Name = "legivum_session",
                Description = "Opaque same-origin browser session cookie.",
            };

        foreach (OpenApiOperation operation in document.Paths.Values
            .SelectMany(path =>
                (path.Operations ?? new Dictionary<HttpMethod, OpenApiOperation>()).Values))
        {
            if (operation.OperationId is
                "getCurrentAccount" or
                "logoutCurrentSession" or
                "createLibrary" or
                "listLibraries")
            {
                operation.Security =
                [
                    new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(
                            CookieAuthenticationScheme,
                            document,
                            externalResource: null)] = [],
                    },
                ];
            }

            if (operation.OperationId is "logoutCurrentSession" or "createLibrary")
            {
                AddRequiredHeader(
                    operation,
                    "X-CSRF-Token",
                    "Antiforgery request token issued for the current session.");
            }

            if (operation.OperationId == "createLibrary")
            {
                OpenApiParameter idempotencyKey = operation.Parameters?
                    .OfType<OpenApiParameter>()
                    .Single(parameter => string.Equals(
                        parameter.Name,
                        "Idempotency-Key",
                        StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException(
                        "The library idempotency header is missing from OpenAPI.");
                idempotencyKey.Required = true;
                idempotencyKey.Description =
                    "Actor-scoped UUID used to safely replay this create request.";
                idempotencyKey.Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Format = "uuid",
                };
            }

            if (operation.OperationId == "listLibraries")
            {
                OpenApiParameter limit = GetParameter(operation, "limit");
                limit.Description = "Page size between 1 and 50. Defaults to 20.";
                OpenApiSchema limitSchema = GetMutableSchema(limit);
                limitSchema.Minimum = "1";
                limitSchema.Maximum = "50";

                OpenApiParameter cursor = GetParameter(operation, "cursor");
                cursor.Description = "Opaque cursor returned by the previous page.";
                OpenApiSchema cursorSchema = GetMutableSchema(cursor);
                cursorSchema.MinLength = 44;
                cursorSchema.MaxLength = 44;
            }
        }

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

        if (context.JsonPropertyInfo?.AttributeProvider is PropertyInfo
            {
                DeclaringType: { } declaringType,
                Name: { } propertyName,
            } && string.Equals(
                declaringType.FullName,
                "Legivum.Modules.Libraries.Contracts.CreateLibraryRequest",
                StringComparison.Ordinal))
        {
            if (propertyName == "Name")
            {
                schema.MinLength = 1;
                schema.MaxLength = 120;
            }
            else if (propertyName == "Description")
            {
                schema.MaxLength = 2_000;
            }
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

    private static void AddRequiredHeader(
        OpenApiOperation operation,
        string name,
        string description)
    {
        operation.Parameters ??= [];
        if (operation.Parameters.Any(parameter => string.Equals(
            parameter.Name,
            name,
            StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        operation.Parameters.Add(new OpenApiParameter
        {
            Name = name,
            In = ParameterLocation.Header,
            Required = true,
            Description = description,
            Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                MinLength = 1,
            },
        });
    }

    private static OpenApiParameter GetParameter(
        OpenApiOperation operation,
        string name) =>
        operation.Parameters?
            .OfType<OpenApiParameter>()
            .Single(parameter => string.Equals(
                parameter.Name,
                name,
                StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException(
            $"The {name} parameter is missing from OpenAPI.");

    private static OpenApiSchema GetMutableSchema(OpenApiParameter parameter) =>
        parameter.Schema as OpenApiSchema
        ?? throw new InvalidOperationException(
            $"The {parameter.Name} parameter schema cannot be customized.");
}
