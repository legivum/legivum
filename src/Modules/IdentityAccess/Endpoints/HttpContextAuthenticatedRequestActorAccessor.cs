using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Features.Authentication;
using Microsoft.AspNetCore.Http;

namespace Legivum.Modules.IdentityAccess.Endpoints;

internal sealed class HttpContextAuthenticatedRequestActorAccessor(
    IHttpContextAccessor httpContextAccessor,
    SessionService sessionService) : IAuthenticatedRequestActorAccessor
{
    public async ValueTask<AuthenticatedRequestActor?> GetCurrentAsync(
        CancellationToken cancellationToken)
    {
        HttpContext? context = httpContextAccessor.HttpContext;
        if (context is null)
        {
            return null;
        }

        context.Request.Cookies.TryGetValue(
            IdentityAccessDefaults.SessionCookieName,
            out string? token);
        AuthenticatedSession? session = await sessionService.AuthenticateAsync(
            token,
            touch: true,
            cancellationToken);
        return session is null
            ? null
            : new AuthenticatedRequestActor(
                session.AccountId,
                session.SessionId,
                session.IsInstanceAdmin);
    }
}
