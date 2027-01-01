using Legivum.BuildingBlocks.Persistence;
using Legivum.BuildingBlocks.Security;
using Legivum.Host.Health;
using Legivum.Host.Http;
using Legivum.Host.Observability;
using Legivum.Host.Security;
using Legivum.Modules.Assistants;
using Legivum.Modules.Assistants.Endpoints;
using Legivum.Modules.Catalog;
using Legivum.Modules.Catalog.Endpoints;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.IdentityAccess.Endpoints;
using Legivum.Modules.Intake;
using Legivum.Modules.Intake.Endpoints;
using Legivum.Modules.Libraries;
using Legivum.Modules.Libraries.Endpoints;
using Legivum.Modules.Media;
using Legivum.Modules.Media.Endpoints;
using Legivum.Modules.Planning;
using Legivum.Modules.Planning.Endpoints;
using Legivum.Modules.Reading;
using Legivum.Modules.Reading.Endpoints;
using Legivum.Modules.Sync;
using Legivum.Modules.Sync.Endpoints;
using Microsoft.OpenApi;
using OpenTelemetry;

namespace Legivum.Host;

internal static class HostApplication
{
    // ASP.NET Core's marker for "authentication middleware already placed".
    private const string AuthenticationMiddlewareSetKey = "__AuthenticationMiddlewareSet";

    internal static WebApplication Build(
        string[] args,
        Action<WebApplicationBuilder>? configureForTests = null,
        Action<OpenTelemetryBuilder>?
            configureTelemetryExportersForTests = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        Uri canonicalOrigin = CanonicalOriginPolicy.Resolve(builder.Configuration);
        bool allowInsecureLoopbackOAuth = InsecureLoopbackOAuthPolicy.Resolve(
            builder.Configuration,
            canonicalOrigin);
        builder.Logging.AddLegivumLogging();
        builder.Services.AddLegivumPersistence(builder.Configuration);
        builder.Services.AddLegivumDataProtection();
        builder.Services.AddIdentityAccessModule(
            forceSecureCookies: canonicalOrigin.Scheme == Uri.UriSchemeHttps);
        builder.Services.AddSetupCodeFile(builder.Configuration);
        builder.Services.AddNativeAuthorizationServer(allowInsecureLoopbackOAuth);
        builder.Services.AddNativeClientCors();
        builder.Services.AddCatalogModule();
        builder.Services.AddIntakeModule(builder.Configuration);
        builder.Services.AddLibrariesModule(builder.Configuration);
        builder.Services.AddLibrarySyncCleanupWorker();
        builder.Services.AddMediaModule(builder.Configuration);
        builder.Services.AddMediaCleanupWorker();
        builder.Services.AddReadingModule();
        builder.Services.AddPlanningModule();
        builder.Services.AddSyncModule();
        builder.Services.AddAssistantsModule();
        builder.Services.AddLegivumObservability(
            builder.Configuration,
            configureTelemetryExportersForTests);
        builder.Services.AddLegivumStaticDelivery();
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
        app.UseBrowserProtectionHeaders();
        app.UseExceptionHandler();
        app.UseLegivumHealthEndpoints();
        app.UseTokenRequestRecognition();
        app.UseRateLimiter();
        // The cross-origin grant is confined to the bearer API surface; the
        // OAuth protocol endpoints and the served web assets stay same-origin.
        app.UseWhen(
            static context => context.Request.Path.StartsWithSegments(
                NativeClientCorsPolicy.ProtectedApiPrefix),
            branch => branch.UseCors(NativeClientCorsPolicy.Name));
        // Registers the client of an assistant's authorization request, because
        // OpenIddict can only judge a client it knows. So this comes first.
        app.UseAssistantSignIn();
        // OpenIddict is the only authentication scheme, and it is only needed
        // where it answers or authenticates a request: the OAuth protocol
        // endpoints, and API calls that present a bearer credential (its
        // validation handler relies on the per-request transaction this
        // middleware creates). Cookie requests, static delivery and the health
        // endpoints never reach it, so they stay independent of the database.
        // No endpoint carries an authorization policy, so the authorization
        // middleware would add nothing.
        app.UseWhen(
            static context =>
                context.Request.Path.StartsWithSegments(
                    NativeAuthorizationEndpointRouteBuilderExtensions.EndpointPrefix) ||
                BearerCredentialPolicy.CarriesBearerCredential(
                    context.Request.Headers.Authorization),
            branch => branch.UseAuthentication());
        // Decides who may use the assistant endpoint before anything else sees
        // the request. A token from signing in is read by OpenIddict, so this
        // follows the authentication middleware.
        app.UseAssistantAccess();
        // The same for access keys on the ordinary API, which is closed to them
        // except where an endpoint says otherwise.
        app.UseAccessKeyApi();
        // WebApplication inserts UseAuthentication at the very front of the
        // pipeline whenever an authentication scheme is registered and it has
        // not seen the middleware on the outer builder. A branch writes that
        // marker to its own copy of the properties, so without this line the
        // framework would add a second, global authentication middleware ahead
        // of the HTTPS projection, the exception handler and the health
        // endpoints. The DB-less static delivery and liveness tests guard it.
        ((IApplicationBuilder)app).Properties[AuthenticationMiddlewareSetKey] = true;
        app.UseLegivumStaticDelivery(app.Environment);
        app.MapLegivumSpaFallback(app.Environment);
        app.UseStatusCodePages();
        app.MapApiContract();
        app.MapIdentityAccessEndpoints();
        app.MapAccessKeyEndpoints();
        app.MapAssistantSignInEndpoints();
        app.MapNativeAuthorizationEndpoints();
        app.MapCatalogEndpoints();
        app.MapIntakeEndpoints();
        app.MapLibrariesEndpoints();
        app.MapMediaEndpoints();
        app.MapReadingEndpoints();
        app.MapPlanningEndpoints();
        app.MapSyncEndpoints();
        app.MapAssistantEndpoint();
        app.MapProgramEndpoints();
        return app;
    }
}
