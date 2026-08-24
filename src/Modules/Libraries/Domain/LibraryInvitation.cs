namespace Legivum.Modules.Libraries.Domain;

internal sealed class LibraryInvitation
{
    private const int CredentialHashLength = 32;

    private LibraryInvitation()
    {
    }

    internal Guid Id { get; private set; }

    internal Guid LibraryId { get; private set; }

    internal Guid IssuerAccountId { get; private set; }

    internal LibraryRole Role { get; private set; }

    internal bool AllowsAccountCreation { get; private set; }

    internal byte[] CredentialHash { get; private set; } = [];

    internal short CredentialVersion { get; private set; }

    internal Guid CreationRequestId { get; private set; }

    internal DateTimeOffset ExpiresAt { get; private set; }

    internal DateTimeOffset? ConsumedAt { get; private set; }

    internal DateTimeOffset? RevokedAt { get; private set; }

    internal long Revision { get; private set; }

    internal DateTimeOffset CreatedAt { get; private set; }

    internal DateTimeOffset UpdatedAt { get; private set; }

    internal static LibraryInvitation Create(
        Guid libraryId,
        Guid issuerAccountId,
        LibraryRole role,
        bool allowsAccountCreation,
        byte[] credentialHash,
        short credentialVersion,
        Guid creationRequestId,
        DateTimeOffset now,
        DateTimeOffset expiresAt)
    {
        ArgumentNullException.ThrowIfNull(credentialHash);
        if (libraryId == Guid.Empty ||
            issuerAccountId == Guid.Empty ||
            creationRequestId == Guid.Empty)
        {
            throw new ArgumentException("Invitation identity is invalid.");
        }
        if (role is LibraryRole.Owner ||
            !Enum.IsDefined(role))
        {
            throw new ArgumentException("Invitation role is invalid.", nameof(role));
        }
        if (credentialHash.Length != CredentialHashLength)
        {
            throw new ArgumentException(
                "Invitation credential hash is invalid.",
                nameof(credentialHash));
        }
        if (credentialVersion <= 0)
        {
            throw new ArgumentException(
                "Invitation credential version is invalid.",
                nameof(credentialVersion));
        }
        if (now.Offset != TimeSpan.Zero ||
            expiresAt.Offset != TimeSpan.Zero ||
            expiresAt <= now)
        {
            throw new ArgumentException("Invitation expiry is invalid.", nameof(expiresAt));
        }

        return new LibraryInvitation
        {
            Id = Guid.CreateVersion7(),
            LibraryId = libraryId,
            IssuerAccountId = issuerAccountId,
            Role = role,
            AllowsAccountCreation = allowsAccountCreation,
            CredentialHash = [.. credentialHash],
            CredentialVersion = credentialVersion,
            CreationRequestId = creationRequestId,
            ExpiresAt = expiresAt,
            Revision = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    internal bool IsPendingAt(DateTimeOffset now)
    {
        ValidateMutationTimestamp(now);
        return ConsumedAt is null &&
            RevokedAt is null &&
            now < ExpiresAt;
    }

    internal InvitationTransitionResult Consume(
        long expectedRevision,
        DateTimeOffset now) =>
        Transition(expectedRevision, now, consumed: true);

    internal InvitationTransitionResult Revoke(
        long expectedRevision,
        DateTimeOffset now) =>
        Transition(expectedRevision, now, consumed: false);

    private InvitationTransitionResult Transition(
        long expectedRevision,
        DateTimeOffset now,
        bool consumed)
    {
        ValidateMutationTimestamp(now);
        if (expectedRevision != Revision)
        {
            return InvitationTransitionResult.RevisionConflict;
        }
        if (!IsPendingAt(now))
        {
            return InvitationTransitionResult.NotPending;
        }

        if (consumed)
        {
            ConsumedAt = now;
        }
        else
        {
            RevokedAt = now;
        }
        UpdatedAt = now;
        Revision++;
        return InvitationTransitionResult.Applied;
    }

    private void ValidateMutationTimestamp(DateTimeOffset now)
    {
        if (now.Offset != TimeSpan.Zero || now < UpdatedAt)
        {
            throw new ArgumentException(
                "Invitation mutation timestamp is invalid.",
                nameof(now));
        }
    }
}

internal enum InvitationTransitionResult
{
    Applied,
    RevisionConflict,
    NotPending,
}
