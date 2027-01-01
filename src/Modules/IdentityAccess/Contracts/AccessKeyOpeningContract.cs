using Legivum.BuildingBlocks.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Primitives;

namespace Legivum.Modules.IdentityAccess.Contracts;

// Marks an endpoint of the ordinary API that an access key may call, and names
// every permission it takes. An endpoint without this mark refuses all keys, so
// forgetting it closes an endpoint instead of opening it.
public sealed record AccessKeyOpening(IReadOnlyList<string> Permissions);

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

public static class AccessKeyOpeningExtensions
{
    // What the answer shows must be covered by these permissions: an endpoint
    // whose answer carries a note or a place is not for this.
    public static TBuilder OpenToAccessKeys<TBuilder>(
        this TBuilder builder,
        params string[] permissions)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(permissions);
        if (permissions.Length == 0 || permissions.Any(name => !AccessPermissions.All.Contains(name)))
        {
            throw new ArgumentException("An endpoint opens to keys with known permissions only.", nameof(permissions));
        }
        return builder.WithMetadata(new AccessKeyOpening([.. permissions]));
    }
}
