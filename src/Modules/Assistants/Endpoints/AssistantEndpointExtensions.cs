using Legivum.Modules.IdentityAccess.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace Legivum.Modules.Assistants.Endpoints;

public static class AssistantEndpointExtensions
{
    public static IApplicationBuilder UseAssistantAccess(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseWhen(
            static context => context.Request.Path.StartsWithSegments(AssistantEndpoint.Path),
            static branch => branch.UseMiddleware<AssistantAccessMiddleware>());
    }

    // The protocol endpoint is not a Legivum API resource, so it stays out of
    // the OpenAPI document, like the OAuth endpoints.
    public static IEndpointRouteBuilder MapAssistantEndpoint(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapMcp(AssistantEndpoint.Path)
            .WithMetadata(new ExcludeFromDescriptionAttribute());
        return endpoints;
    }
}
