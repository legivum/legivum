namespace Legivum.Modules.IdentityAccess;

internal static class IdentityAccessDefaults
{
    internal const string AntiforgeryCookieName = "legivum_antiforgery";
    internal const string AntiforgeryHeaderName = "X-CSRF-Token";
    internal const string SessionCookieName = "legivum_session";
}
