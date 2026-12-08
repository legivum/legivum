using System.Security.Cryptography;
using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.AspNetCore.WebUtilities;

namespace Legivum.Modules.IdentityAccess.Features.Sessions;

internal static class SessionTokenIssuer
{
    private const short TokenVersion = 1;
    private static readonly TimeSpan IdleLifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan AbsoluteLifetime = TimeSpan.FromDays(90);

    internal static IssuedSession Issue(
        Guid accountId,
        Guid securityStamp,
        DateTimeOffset now)
    {
        byte[] secret = RandomNumberGenerator.GetBytes(32);
        byte[] hash = SHA256.HashData(secret);
        try
        {
            var session = WebSession.Create(
                accountId,
                securityStamp,
                hash,
                TokenVersion,
                now,
                now.Add(IdleLifetime),
                now.Add(AbsoluteLifetime));
            return new IssuedSession(
                session,
                $"v{TokenVersion}.{WebEncoders.Base64UrlEncode(secret)}");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
            CryptographicOperations.ZeroMemory(hash);
        }
    }
}

internal sealed record IssuedSession(WebSession Session, string Token);
