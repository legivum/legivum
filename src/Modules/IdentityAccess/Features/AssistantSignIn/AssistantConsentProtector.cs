using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace Legivum.Modules.IdentityAccess.Features.AssistantSignIn;

// An authorization request that already passed every protocol check, on its way
// through the consent page. It is sealed, so the page can show it and send it
// back but nobody can compose one, and it belongs to one account.
internal sealed record PendingAssistantRequest(
    Guid AccountId,
    string ClientId,
    string ClientName,
    string ClientHost,
    string ReturnAddress,
    string[] Permissions,
    // The query of the original request, repeated unchanged after consent.
    string Query);

// The answer on its way back to the authorization endpoint. It fits one account
// and one exact request; an approval also names the connection it creates,
// which can be activated only once.
internal sealed record AssistantDecision(Guid AccountId, string QueryHash, Guid? ConnectionId);

internal sealed class AssistantConsentProtector(IDataProtectionProvider dataProtection)
{
    internal const string DecisionParameter = "legivum_decision";
    internal static readonly TimeSpan RequestLifetime = TimeSpan.FromMinutes(10);
    internal static readonly TimeSpan DecisionLifetime = TimeSpan.FromMinutes(2);

    private readonly ITimeLimitedDataProtector requests = dataProtection
        .CreateProtector("Legivum.IdentityAccess.AssistantSignIn.Request.v1")
        .ToTimeLimitedDataProtector();

    private readonly ITimeLimitedDataProtector decisions = dataProtection
        .CreateProtector("Legivum.IdentityAccess.AssistantSignIn.Decision.v1")
        .ToTimeLimitedDataProtector();

    internal string Seal(PendingAssistantRequest request) =>
        requests.Protect(JsonSerializer.Serialize(request), RequestLifetime);

    internal PendingAssistantRequest? OpenRequest(string? sealedRequest) =>
        Open<PendingAssistantRequest>(requests, sealedRequest);

    internal string Seal(AssistantDecision decision) =>
        decisions.Protect(JsonSerializer.Serialize(decision), DecisionLifetime);

    internal AssistantDecision? OpenDecision(string? sealedDecision) =>
        Open<AssistantDecision>(decisions, sealedDecision);

    internal static string Hash(string query) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(query)));

    private static T? Open<T>(ITimeLimitedDataProtector protector, string? value)
        where T : class
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(protector.Unprotect(value));
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or JsonException)
        {
            return null;
        }
    }
}
