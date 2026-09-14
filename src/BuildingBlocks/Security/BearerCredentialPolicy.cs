namespace Legivum.BuildingBlocks.Security;

// Antiforgery protects credentials the browser attaches automatically. An
// Authorization header is never attached automatically: a cross-site request
// carrying one is not a simple request, so it is preflighted and answered by
// the narrow CORS policy. A request that presents a bearer credential is
// therefore outside the CSRF threat model, and the bearer token itself is the
// only thing that can authenticate it.
public static class BearerCredentialPolicy
{
    private const string Prefix = "Bearer ";

    public static bool CarriesBearerCredential(string? authorizationHeader) =>
        TryReadToken(authorizationHeader, out _);

    public static bool TryReadToken(string? authorizationHeader, out string token)
    {
        token = string.Empty;
        if (string.IsNullOrWhiteSpace(authorizationHeader) ||
            !authorizationHeader.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string candidate = authorizationHeader[Prefix.Length..].Trim();
        if (candidate.Length == 0)
        {
            return false;
        }

        token = candidate;
        return true;
    }
}
