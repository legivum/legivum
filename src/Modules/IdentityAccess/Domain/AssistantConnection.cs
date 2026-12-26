namespace Legivum.Modules.IdentityAccess.Domain;

// One assistant an account signed in, with what it was allowed. The record is
// the authority on the grant: tokens name it, and every call, refresh and
// revocation looks it up, so ending it ends every token issued under it.
internal sealed class AssistantConnection
{
    internal const int MaximumClientIdLength = 100;
    internal const int MaximumClientNameLength = 64;

    private AssistantConnection()
    {
    }

    internal Guid Id { get; private set; }

    internal Guid AccountId { get; private set; }

    // The HTTPS address of the client's metadata document, which is its
    // OAuth client identifier.
    internal string ClientId { get; private set; } = string.Empty;

    // What the client calls itself. Nobody has checked it.
    internal string ClientName { get; private set; } = string.Empty;

    internal string[] Permissions { get; private set; } = [];

    // The account's stamp at consent; a password reset ends the connection.
    internal Guid SecurityStamp { get; private set; }

    internal DateTimeOffset CreatedAt { get; private set; }

    // Set once, when the one authorization code of this consent is issued.
    internal DateTimeOffset? ActivatedAt { get; private set; }

    internal DateTimeOffset ExpiresAt { get; private set; }

    internal DateTimeOffset? LastUsedAt { get; private set; }

    internal DateTimeOffset? RevokedAt { get; private set; }

    internal static AssistantConnection Create(
        Guid accountId,
        Guid securityStamp,
        string clientId,
        string clientName,
        IReadOnlyList<string> permissions,
        DateTimeOffset now,
        DateTimeOffset expiresAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientName);
        ArgumentNullException.ThrowIfNull(permissions);
        if (accountId == Guid.Empty ||
            securityStamp == Guid.Empty ||
            clientId.Length > MaximumClientIdLength ||
            clientName.Length > MaximumClientNameLength ||
            permissions.Count == 0 ||
            now.Offset != TimeSpan.Zero ||
            expiresAt.Offset != TimeSpan.Zero ||
            now >= expiresAt)
        {
            throw new ArgumentException("Assistant connection values are invalid.");
        }

        return new AssistantConnection
        {
            Id = Guid.CreateVersion7(),
            AccountId = accountId,
            SecurityStamp = securityStamp,
            ClientId = clientId,
            ClientName = clientName,
            Permissions = [.. permissions],
            CreatedAt = now,
            ExpiresAt = expiresAt,
        };
    }

    internal bool Revoke(DateTimeOffset now)
    {
        if (now.Offset != TimeSpan.Zero || now < CreatedAt)
        {
            throw new ArgumentException("Assistant connection revoke timestamp is invalid.", nameof(now));
        }
        if (RevokedAt is not null)
        {
            return false;
        }

        RevokedAt = now;
        return true;
    }
}
