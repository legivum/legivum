using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Domain;
using Legivum.Modules.IdentityAccess.Endpoints;
using Legivum.Modules.IdentityAccess.Features.AccountCapabilities;
using Legivum.Modules.IdentityAccess.Features.Auditing;
using Legivum.Modules.IdentityAccess.Features.AuditRetention;
using Legivum.Modules.IdentityAccess.Features.Authentication;
using Legivum.Modules.IdentityAccess.Features.InvitedAccounts;
using Legivum.Modules.IdentityAccess.Features.SetupCompletion;
using Legivum.Modules.IdentityAccess.Features.SetupLink;
using Legivum.Modules.IdentityAccess.Features.SetupState;
using Legivum.Modules.IdentityAccess.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
        services.AddScoped<LoginService>();
        services.AddScoped<SessionService>();
        services.AddScoped<
            IAuthenticatedRequestActorAccessor,
            HttpContextAuthenticatedRequestActorAccessor>();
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
        return services;
    }

    public static ILegivumModelConfiguration CreateModelConfiguration() =>
        new IdentityAccessModelConfiguration();
}
