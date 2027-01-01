using Legivum.BuildingBlocks.Security;
using Microsoft.Extensions.Primitives;

namespace Legivum.Modules.IdentityAccess.Contracts;

// Attached to the request once its key was verified and the endpoint found to
// be open to it. Nothing a client sends can set it.
public sealed record AcceptedAccessKey(AssistantActor Actor);

public static class AccessKeyCredential
{
    public const string Prefix = "legivum_key_";

    // The cookie of the account's own browser session.
    public const string SessionCookieName = "legivum_session";

    // True as soon as one of the headers carries something shaped like a key,
    // so a second header cannot lead the request past the check.
    public static bool IsPresentedIn(StringValues authorization) =>
        authorization.Any(static value =>
            BearerCredentialPolicy.TryReadToken(value, out string token) &&
            token.StartsWith(Prefix, StringComparison.Ordinal));
}
