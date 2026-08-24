using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Endpoints;

namespace Legivum.Modules.IdentityAccess.Features.InvitedAccounts;

internal sealed class WebSessionResponseWriter(
    IdentityAccessCookiePolicy cookiePolicy) : IWebSessionResponseWriter
{
    public string Write(
        IWebSessionResponseContext context,
        string sessionToken,
        DateTimeOffset sessionExpiresAt)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrEmpty(sessionToken) || sessionExpiresAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Web session response is invalid.");
        }

        return context.Issue(
            IdentityAccessDefaults.SessionCookieName,
            sessionToken,
            new WebSessionCookieInstruction(
                HttpOnly: true,
                Secure: cookiePolicy.ShouldSecure(context.IsHttps),
                SameSiteStrict: true,
                Path: "/",
                ExpiresAt: sessionExpiresAt));
    }
}
