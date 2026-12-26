using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;

namespace Legivum.Modules.IdentityAccess.Features.NativeAuthorization;

internal static class NativeTokenRateLimitPolicy
{
    internal const string Name = "native-token";
    internal const int PermitLimit = 30;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private static readonly object RecognizedKey = new();

    internal static IServiceCollection AddNativeTokenRateLimit(
        this IServiceCollection services)
    {
        services.AddSingleton<IssuedAuthorizationCodes>();
        services.AddSingleton<TokenRequestRecognizer>();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = static (context, _) =>
            {
                context.HttpContext.Response.Headers.CacheControl = "no-store";
                context.HttpContext.Response.Headers.RetryAfter = "60";
                return ValueTask.CompletedTask;
            };
            options.AddPolicy(Name, static context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    // A code or token this server made has room of its own; all
                    // other requests share the room of their address.
                    // Forwarding headers are intentionally ignored here. If a
                    // deployment later enables ASP.NET Core Forwarded Headers
                    // with an explicit trusted-proxy allowlist, that middleware
                    // safely replaces RemoteIpAddress before this policy runs.
                    partitionKey: context.Items[RecognizedKey] as string ??
                        $"address:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}",
                    factory: static _ => new FixedWindowRateLimiterOptions
                    {
                        AutoReplenishment = true,
                        PermitLimit = PermitLimit,
                        QueueLimit = 0,
                        Window = Window,
                    }));
        });
        return services;
    }

    // Goes before the rate limiter, which cannot wait for a form to be read.
    internal static void UseRecognition(IApplicationBuilder branch) =>
        branch.Use(static async (context, next) =>
        {
            context.Items[RecognizedKey] = await context.RequestServices
                .GetRequiredService<TokenRequestRecognizer>()
                .RecognizeAsync(context.Request, context.RequestAborted);
            await next(context);
        });
}
