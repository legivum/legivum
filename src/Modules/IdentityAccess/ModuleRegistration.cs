using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Domain;
using Legivum.Modules.IdentityAccess.Endpoints;
using Legivum.Modules.IdentityAccess.Features.AccessKeys;
using Legivum.Modules.IdentityAccess.Features.AccountCapabilities;
using Legivum.Modules.IdentityAccess.Features.AssistantSignIn;
using Legivum.Modules.IdentityAccess.Features.Auditing;
using Legivum.Modules.IdentityAccess.Features.AuditRetention;
using Legivum.Modules.IdentityAccess.Features.Authentication;
using Legivum.Modules.IdentityAccess.Features.InvitedAccounts;
using Legivum.Modules.IdentityAccess.Features.NativeAuthorization;
using Legivum.Modules.IdentityAccess.Features.PasswordReset;
using Legivum.Modules.IdentityAccess.Features.SetupCodes;
using Legivum.Modules.IdentityAccess.Features.SetupCompletion;
using Legivum.Modules.IdentityAccess.Features.SetupLink;
using Legivum.Modules.IdentityAccess.Features.SetupState;
using Legivum.Modules.IdentityAccess.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Validation;

namespace Legivum.Modules.IdentityAccess;

public static class ModuleRegistration
{
    public const string AuditRetentionMeterName =
        "Legivum.IdentityAccess.AuditRetention";

    public static IServiceCollection AddIdentityAccessModule(
        this IServiceCollection services,
        bool forceSecureCookies = false)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<
                ILegivumModelConfiguration,
                IdentityAccessModelConfiguration>());
        services.TryAddSingleton(TimeProvider.System);
        services.Configure<PasswordHasherOptions>(options =>
        {
            options.CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3;
            options.IterationCount = 220_000;
        });
        services.AddAntiforgery(options =>
        {
            options.HeaderName = IdentityAccessDefaults.AntiforgeryHeaderName;
            options.Cookie.Name = IdentityAccessDefaults.AntiforgeryCookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = forceSecureCookies
                ? CookieSecurePolicy.Always
                : CookieSecurePolicy.SameAsRequest;
        });
        services.AddHttpContextAccessor();
        services.AddSingleton(new IdentityAccessCookiePolicy(forceSecureCookies));
        services.AddSingleton<IPasswordHasher<Account>, PasswordHasher<Account>>();
        services.AddSingleton<PasswordVerificationSentinel>();
        services.AddSingleton<LoginAbuseGuard>();
        services.AddSingleton<SetupCompletionAbuseGuard>();
        services.AddScoped<ISetupLinkIssuer, SetupLinkIssuer>();
        services.AddScoped<SetupStatusService>();
        services.AddScoped<SetupCompletionService>();
        services.AddSingleton<PasswordResetAbuseGuard>();
        services.AddScoped<IPasswordResetLinkIssuer, PasswordResetLinkIssuer>();
        services.AddScoped<IAccountListing, AccountListing>();
        services.AddScoped<PasswordResetService>();
        services.AddScoped<LoginService>();
        services.AddScoped<SessionService>();
        services.AddScoped<HttpContextAuthenticatedRequestActorAccessor>();
        services.AddScoped<IAuthenticatedRequestActorAccessor>(
            provider => provider.GetRequiredService<HttpContextAuthenticatedRequestActorAccessor>());
        services.AddScoped<
            ILibraryMembershipAuditRecorder,
            LibraryMembershipAuditRecorder>();
        services.AddScoped<
            IInstanceAdministrationReader,
            InstanceAdministrationReader>();
        services.AddScoped<IAccountDirectoryReader, AccountDirectoryReader>();
        services.AddScoped<IInvitedAccountProvisioner, InvitedAccountProvisioner>();
        services.AddScoped<IWebSessionResponseWriter, WebSessionResponseWriter>();
        services.AddScoped<SecurityAuditCleanupService>();
        services.AddHostedService<SecurityAuditCleanupWorker>();
        services.AddScoped<NativeGrantSessionStore>();
        services.AddScoped<NativeAuthorizationService>();
        services.AddScoped<NativeClientProvisioner>();
        services.AddScoped<TokenProtectionKeyStore>();
        services.AddScoped<PasswordConfirmation>();
        services.AddSingleton<AccessKeyHasher>();
        services.AddScoped<AccessKeyService>();
        services.AddScoped<IAssistantAuditRecorder, AssistantAuditRecorder>();
        services.AddScoped<AccessKeyAuthenticator>();
        services.AddScoped<IAssistantAuthenticator, HttpContextAssistantAuthenticator>();
        services.AddSingleton<AssistantSignInPolicy>();
        services.AddSingleton<AssistantConsentProtector>();
        services.AddSingleton<IClientMetadataSource, ClientMetadataHttpSource>();
        services.AddSingleton<ClientMetadataCache>();
        services.AddScoped<AssistantClientRegistrar>();
        services.AddScoped<AssistantConnectionService>();
        services.AddScoped<AssistantAuthorizationHandler>();
        services.AddNativeTokenRateLimit();

        // The OAuth entity stores live in the single LegivumDbContext. They are
        // registered here rather than with the authorization server so the
        // one-shot migrator can provision the native client without composing a
        // web request pipeline.
        services.AddOpenIddict()
            .AddCore(options => options
                .UseEntityFrameworkCore()
                .UseDbContext<LegivumDbContext>());
        return services;
    }

    // A home server's app store gives nobody a terminal. Where a file is
    // configured, the running application writes the setup code into it.
    public static IServiceCollection AddSetupCodeFile(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (SetupCodeFile.PathFrom(configuration) is string path)
        {
            services.AddScoped<SetupCodeIssuer>();
            services.AddHostedService(provider => ActivatorUtilities
                .CreateInstance<SetupCodeWorker>(provider, new SetupCodeFile(path)));
        }

        return services;
    }

    // The authorization server and the bearer validation stack are host-only
    // composition: they need the ASP.NET Core request pipeline and the
    // persistent Data Protection key ring.
    public static IServiceCollection AddNativeAuthorizationServer(
        this IServiceCollection services,
        bool allowInsecureTransport = false)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<
            IConfigureOptions<OpenIddictServerOptions>,
            NativeAuthorizationServerKeys>();
        // Fills in what depends on the configured origin once it is known.
        services.AddOptions<OpenIddictServerOptions>()
            .Configure<AssistantSignInPolicy>(static (options, policy) =>
            {
                if (policy.IsEnabled)
                {
                    options.Resources.Add(new Uri(policy.Resource));
                }
            });
        services.AddOpenIddict()
            .AddServer(options =>
            {
                options
                    .SetAuthorizationEndpointUris(
                        NativeAuthorizationEndpointRouteBuilderExtensions.AuthorizationPath)
                    .SetTokenEndpointUris(
                        NativeAuthorizationEndpointRouteBuilderExtensions.TokenPath)
                    .SetRevocationEndpointUris(
                        NativeAuthorizationEndpointRouteBuilderExtensions.RevocationPath);

                // Only the two grants a native public client needs. Implicit,
                // password, client-credentials and device flows stay closed at
                // the server level as well as in the client allowlist.
                options.AllowAuthorizationCodeFlow()
                    .AllowRefreshTokenFlow();
                options.RequireProofKeyForCodeExchange();
                // Registering a scope only makes its name known. Which client may
                // ask for it is decided by the client's own permissions.
                options.RegisterScopes(
                    [NativeClientRegistry.ApiScope, .. AssistantPermissions.All]);

                options.SetAccessTokenLifetime(NativeClientRegistry.AccessTokenLifetime);
                options.SetAuthorizationCodeLifetime(
                    NativeClientRegistry.AuthorizationCodeLifetime);
                options.SetRefreshTokenLifetime(NativeClientRegistry.RefreshTokenLifetime);

                // Refresh tokens roll on every use (OpenIddict's default) and a
                // rotated token is dead immediately: choosing the leeway
                // explicitly makes a replay a compromise signal, never a
                // tolerated retry.
                options.SetRefreshTokenReuseLeeway(NativeClientRegistry.RefreshTokenReuseLeeway);

                // Tokens are protected by the existing persistent ASP.NET Core
                // Data Protection key ring. No ephemeral key and no development
                // signing certificate is registered, so a production instance
                // keeps issuing valid tokens across restarts.
                options.DisableAccessTokenEncryption();
                options.UseDataProtection();

                // Revocation must also end the Legivum device session so an
                // unexpired access token cannot outlive the logout.
                options.AddEventHandler(
                    RevokeReplayedRefreshTokenSessionHandler.Descriptor);
                options.AddEventHandler(RevokeNativeGrantSessionHandler.Descriptor);
                options.AddEventHandler(AttachAssistantIssuerHandler.Descriptor);
                options.AddEventHandler(RememberIssuedCodeHandler.Descriptor);

                var aspNetCore = options.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableTokenEndpointPassthrough();
                if (allowInsecureTransport)
                {
                    aspNetCore.DisableTransportSecurityRequirement();
                }
            })
            .AddValidation(options =>
            {
                options.UseLocalServer();
                options.UseDataProtection();

                // Consult the token and authorization entries on every request
                // so a revoked grant stops working immediately instead of at
                // access-token expiry.
                options.EnableTokenEntryValidation();
                // Legivum issues no reference access tokens. Without this, every
                // invented token would be looked up in the database as one.
                options.RemoveEventHandler(
                    OpenIddictValidationHandlers.Protection.ValidateReferenceTokenIdentifier.Descriptor);
                options.EnableAuthorizationEntryValidation();

                options.UseAspNetCore();
            });
        return services;
    }

    // Idempotent provisioning for the one-shot migrator: a fresh self-hosted
    // deployment needs no extra administrative command to sign in from Android.
    // The instance token protection key set is deliberately not created here —
    // it belongs to the host, which owns the Data Protection key ring.
    //
    // Exposed as an extension on the provider so composition roots reach it
    // through the module's public surface without naming a type that every
    // module declares.
    public static async Task EnsureNativeClientAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        var provisioner = scope.ServiceProvider.GetRequiredService<NativeClientProvisioner>();
        await provisioner.EnsureAsync(cancellationToken);
    }

    public static ILegivumModelConfiguration CreateModelConfiguration() =>
        new IdentityAccessModelConfiguration();
}
