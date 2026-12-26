using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using OpenIddict.Abstractions;
using static OpenIddict.Server.DataProtection.OpenIddictServerDataProtectionConstants;

namespace Legivum.Modules.IdentityAccess.Features.NativeAuthorization;

// Tells a token request that carries something this server made from one with an
// invented value, without asking the database. Behind a tunnel or a reverse
// proxy every caller has the same address, so a limit by address alone let a
// stranger use up the room of every phone and assistant. It opens nothing: the
// exchange verifies the code or token in full either way.
internal sealed class TokenRequestRecognizer(
    IDataProtectionProvider dataProtection,
    IssuedAuthorizationCodes codes)
{
    private const long MaximumFormBytes = 32 * 1024;

    // The purposes under which OpenIddict seals a refresh token.
    private readonly IDataProtector refreshTokens = dataProtection.CreateProtector(
        Purposes.Handlers.Server,
        Purposes.Formats.RefreshToken,
        Purposes.Schemes.Server);

    // A name for the presented credential, or null when this server did not
    // make it or the request is not an ordinary form.
    internal async Task<string?> RecognizeAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.HasFormContentType || request.ContentLength is not (> 0 and <= MaximumFormBytes))
        {
            return null;
        }

        IFormCollection form;
        try
        {
            // Kept with the request, so OpenIddict reads the same form again.
            form = await request.ReadFormAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            return null;
        }

        if (form[OpenIddictConstants.Parameters.RefreshToken] is [{ Length: > 0 } token] && IsSealedHere(token))
        {
            return Name("refresh", token);
        }
        return form[OpenIddictConstants.Parameters.Code] is [{ Length: > 0 } code] && codes.Knows(code)
            ? Name("code", code)
            : null;
    }

    private bool IsSealedHere(string token)
    {
        try
        {
            byte[] envelope = WebEncoders.Base64UrlDecode(token);
            // Decoding forgives spaces and padding. Only the one spelling this
            // server sends counts, or each spelling would get room of its own.
            if (!string.Equals(WebEncoders.Base64UrlEncode(envelope), token, StringComparison.Ordinal))
            {
                return false;
            }
            _ = refreshTokens.Unprotect(envelope);
            return true;
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return false;
        }
    }

    private static string Name(string kind, string value) =>
        $"{kind}:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))}";
}
