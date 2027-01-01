using Legivum.Modules.IdentityAccess.Contracts;

namespace Legivum.Modules.IdentityAccess.Endpoints;

internal static class IdentityAccessDefaults
{
    internal const string AntiforgeryCookieName = "legivum_antiforgery";
    internal const string AntiforgeryHeaderName = "X-CSRF-Token";
    internal const string SessionCookieName = AccessKeyCredential.SessionCookieName;
}
