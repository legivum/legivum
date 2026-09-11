using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Server;

namespace Legivum.Modules.IdentityAccess.Features.NativeAuthorization;

// Supplies OpenIddict with the instance's persisted credentials. Every token
// Legivum issues uses the Data Protection format, so these keys are not what
// protects an access or refresh token in practice; OpenIddict still requires
// them, and registering real persisted keys rather than ephemeral ones means
// the requirement stays satisfied across restarts and can never silently become
// the weak link if a JWT-format token is enabled later.
//
// The signing key lives for the lifetime of this singleton because
// ECDsaSecurityKey wraps the live ECDsa instance.
internal sealed class NativeAuthorizationServerKeys(IServiceScopeFactory scopeFactory)
    : IConfigureOptions<OpenIddictServerOptions>, IDisposable
{
    private ECDsa? signingKey;

    public void Configure(OpenIddictServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Options configuration is synchronous and runs once per instance, so a
        // single blocking read at start-up is the right cost here.
        using IServiceScope scope = scopeFactory.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<TokenProtectionKeyStore>();
        TokenProtectionKeyMaterial material = store
            .EnsureAsync(CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        ECDsa key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(material.SigningKeyPkcs8, out _);
        signingKey = key;
        CryptographicOperations.ZeroMemory(material.SigningKeyPkcs8);

        options.SigningCredentials.Add(new SigningCredentials(
            new ECDsaSecurityKey(key),
            SecurityAlgorithms.EcdsaSha256));
        options.EncryptionCredentials.Add(new EncryptingCredentials(
            new SymmetricSecurityKey(material.EncryptionKey),
            SecurityAlgorithms.Aes256KW,
            SecurityAlgorithms.Aes256CbcHmacSha512));
    }

    public void Dispose()
    {
        signingKey?.Dispose();
        signingKey = null;
    }
}
