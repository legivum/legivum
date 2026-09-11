namespace Legivum.Modules.IdentityAccess.Domain;

// OpenIddict requires an asymmetric signing key and an encryption key to be
// registered even when every token it issues uses the ASP.NET Core Data
// Protection format. The instance therefore keeps one long-lived key set, and
// it keeps it the way the rest of Legivum keeps secrets: the raw material never
// touches the database, only its Data-Protection-protected form does. The key
// ring on the mounted volume stays the single root of trust, so there is no
// ephemeral key, no development certificate and nothing for the operator to
// configure.
internal sealed class TokenProtectionKeySet
{
    internal const short SingletonId = 1;
    internal const int EncryptionKeyLength = 32;

    private TokenProtectionKeySet()
    {
    }

    internal short Id { get; private set; }

    internal byte[] ProtectedSigningKey { get; private set; } = [];

    internal byte[] ProtectedEncryptionKey { get; private set; } = [];

    internal DateTimeOffset CreatedAt { get; private set; }

    internal static TokenProtectionKeySet Create(
        byte[] protectedSigningKey,
        byte[] protectedEncryptionKey,
        DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(protectedSigningKey);
        ArgumentNullException.ThrowIfNull(protectedEncryptionKey);
        if (protectedSigningKey.Length == 0 ||
            protectedEncryptionKey.Length == 0 ||
            createdAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Token protection key material is invalid.");
        }

        return new TokenProtectionKeySet
        {
            Id = SingletonId,
            ProtectedSigningKey = [.. protectedSigningKey],
            ProtectedEncryptionKey = [.. protectedEncryptionKey],
            CreatedAt = createdAt,
        };
    }
}
