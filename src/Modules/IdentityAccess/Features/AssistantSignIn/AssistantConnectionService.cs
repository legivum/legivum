using System.Security.Claims;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Domain;
using Legivum.Modules.IdentityAccess.Features.Authentication;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace Legivum.Modules.IdentityAccess.Features.AssistantSignIn;

internal sealed class AssistantConnectionService(
    LegivumDbContext database,
    PasswordConfirmation passwordConfirmation,
    AssistantConsentProtector protector,
    AssistantSignInPolicy policy,
    TimeProvider timeProvider)
{
    // Names the connection inside codes and tokens. The ordinary API looks for
    // a device session instead and finds none, so it refuses these tokens.
    internal const string ConnectionClaimType = "legivum:connection";
    internal const int MaximumActiveConnections = 20;
    private const int MaximumListed = 50;
    private static readonly int[] AllowedLifetimesInDays = [7, 30, 90, 365];
    private static readonly TimeSpan LastUsedPrecision = TimeSpan.FromMinutes(1);

    internal async Task<IReadOnlyList<AssistantConnectionResponse>> ListAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        List<ListedConnection> rows = await (
            from connection in database.Set<AssistantConnection>().AsNoTracking()
            join account in database.Set<Account>().AsNoTracking()
                on connection.AccountId equals account.Id
            // A consent whose code was never collected gave nobody access.
            where connection.AccountId == accountId && connection.ActivatedAt != null
            let active = connection.RevokedAt == null &&
                connection.SecurityStamp == account.SecurityStamp &&
                connection.ExpiresAt > now
            orderby active descending, connection.CreatedAt descending, connection.Id descending
            select new ListedConnection(connection, account.SecurityStamp))
            .Take(MaximumListed)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => new AssistantConnectionResponse(
            row.Connection.Id,
            row.Connection.ClientName,
            new Uri(row.Connection.ClientId).IdnHost,
            row.Connection.Permissions,
            row.Connection.RevokedAt is not null || row.Connection.SecurityStamp != row.SecurityStamp
                ? "Revoked"
                : row.Connection.ExpiresAt <= now ? "Expired" : "Active",
            row.Connection.CreatedAt,
            row.Connection.ExpiresAt,
            row.Connection.LastUsedAt))];
    }

    internal AssistantRequestResponse? Review(Guid accountId, string? sealedRequest)
    {
        PendingAssistantRequest? request = OpenRequest(accountId, sealedRequest);
        if (request is null)
        {
            return null;
        }

        var returnAddress = new Uri(request.ReturnAddress);
        return new AssistantRequestResponse(
            request.ClientName,
            request.ClientHost,
            returnAddress.IdnHost,
            returnAddress.IsLoopback,
            request.Permissions,
            AccessPermissions.Offer(request.Permissions));
    }

    internal async Task<AssistantAnswer> AnswerAsync(
        AuthenticatedSession session,
        AnswerAssistantRequest answer,
        string clientPartition,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(answer);
        PendingAssistantRequest? request = OpenRequest(session.AccountId, answer.Request);
        if (request is null)
        {
            return AssistantAnswer.Failed(AssistantAnswerStatus.RequestEnded);
        }
        if (!answer.Allow)
        {
            return Continue(request, session.AccountId, connectionId: null);
        }
        if (!AccessPermissions.TryNormalize(answer.Permissions, out IReadOnlyList<string> permissions) ||
            permissions.Except(request.Permissions, StringComparer.Ordinal).Any() ||
            answer.ExpiresInDays is not int days ||
            !AllowedLifetimesInDays.Contains(days))
        {
            return AssistantAnswer.Failed(AssistantAnswerStatus.Invalid);
        }

        PasswordConfirmationResult confirmed = await passwordConfirmation.ConfirmAsync(
            session,
            answer.Password,
            clientPartition,
            cancellationToken);
        if (confirmed != PasswordConfirmationResult.Confirmed)
        {
            return AssistantAnswer.Failed(
                confirmed == PasswordConfirmationResult.RateLimited
                    ? AssistantAnswerStatus.RateLimited
                    : AssistantAnswerStatus.WrongPassword);
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM identity.accounts WHERE id = {session.AccountId} FOR UPDATE",
            cancellationToken);
        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset abandonedBefore = now - AssistantConsentProtector.DecisionLifetime;
        await database.Set<AssistantConnection>()
            .Where(connection =>
                connection.AccountId == session.AccountId &&
                connection.ActivatedAt == null &&
                connection.CreatedAt < abandonedBefore)
            .ExecuteDeleteAsync(cancellationToken);
        int active = await database.Set<AssistantConnection>().CountAsync(
            connection => connection.AccountId == session.AccountId &&
                connection.RevokedAt == null &&
                connection.SecurityStamp == session.SecurityStamp &&
                connection.ExpiresAt > now,
            cancellationToken);
        if (active >= MaximumActiveConnections)
        {
            return AssistantAnswer.Failed(AssistantAnswerStatus.LimitReached);
        }

        AssistantConnection created = AssistantConnection.Create(
            session.AccountId,
            session.SecurityStamp,
            request.ClientId,
            request.ClientName,
            permissions,
            now,
            now.AddDays(days));
        database.Add(created);
        database.Add(SecurityAuditEvent.AssistantConnectionAllowed(
            session.AccountId,
            session.SessionId,
            created.Id,
            created.Permissions,
            now));
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Continue(request, session.AccountId, created.Id);
    }

    // Turns one approval into the one principal its code is issued for.
    internal async Task<ClaimsPrincipal?> ActivateAsync(
        AuthenticatedSession session,
        Guid connectionId,
        string clientId,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset oldest = now - AssistantConsentProtector.DecisionLifetime;
        int activated = await database.Set<AssistantConnection>()
            .Where(connection =>
                connection.Id == connectionId &&
                connection.AccountId == session.AccountId &&
                connection.ClientId == clientId &&
                connection.SecurityStamp == session.SecurityStamp &&
                connection.ActivatedAt == null &&
                connection.RevokedAt == null &&
                connection.CreatedAt >= oldest &&
                connection.CreatedAt <= now)
            .ExecuteUpdateAsync(
                update => update.SetProperty(connection => connection.ActivatedAt, now),
                cancellationToken);
        return activated == 1
            ? await CreatePrincipalAsync(connectionId, clientId, requestedScopes: null, cancellationToken)
            : null;
    }

    // The principal for new tokens, or null when the connection has ended.
    internal async Task<ClaimsPrincipal?> CreatePrincipalAsync(
        Guid connectionId,
        string? clientId,
        IReadOnlyCollection<string>? requestedScopes,
        CancellationToken cancellationToken)
    {
        ActiveConnection? connection = await FindActiveAsync(connectionId, cancellationToken);
        if (connection is null ||
            !string.Equals(connection.ClientId, clientId, StringComparison.Ordinal))
        {
            return null;
        }

        var identity = new ClaimsIdentity(
            authenticationType: OpenIddictConstants.TokenTypeHints.AccessToken,
            nameType: OpenIddictConstants.Claims.Subject,
            roleType: OpenIddictConstants.Claims.Role);
        identity.SetClaim(OpenIddictConstants.Claims.Subject, connection.AccountId.ToString());
        identity.SetClaim(ConnectionClaimType, connection.Id.ToString());
        var principal = new ClaimsPrincipal(identity);
        IEnumerable<string> permissions = requestedScopes is null
            ? connection.Permissions
            : connection.Permissions.Intersect(requestedScopes, StringComparer.Ordinal);
        // The refresh token is what the reader agreed to by choosing how long
        // the connection lasts, whether or not the client named the scope.
        principal.SetScopes([.. permissions, OpenIddictConstants.Scopes.OfflineAccess]);
        principal.SetResources(policy.Resource);
        principal.SetDestinations(static claim => claim.Type switch
        {
            OpenIddictConstants.Claims.Subject or ConnectionClaimType =>
                [OpenIddictConstants.Destinations.AccessToken],
            _ => [],
        });
        TimeSpan remaining = connection.ExpiresAt - timeProvider.GetUtcNow();
        principal.SetRefreshTokenLifetime(
            remaining < AssistantSignInPolicy.RefreshTokenIdleLifetime
                ? remaining
                : AssistantSignInPolicy.RefreshTokenIdleLifetime);
        return principal;
    }

    // The connection a token names, if the token is for the assistant endpoint.
    internal Guid? ReadConnection(ClaimsPrincipal principal) =>
        principal.HasAudience(policy.Resource) ? ReadConnectionId(principal) : null;

    internal async Task<AssistantActor?> AuthenticateAsync(
        ClaimsPrincipal principal,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (ReadConnection(principal) is not { } connectionId ||
            await FindActiveAsync(connectionId, cancellationToken) is not { } connection ||
            principal.FindFirst(OpenIddictConstants.Claims.Subject)?.Value != connection.AccountId.ToString())
        {
            return null;
        }

        await RecordUseAsync(connection, cancellationToken);
        return new AssistantActor(
            connection.AccountId,
            AssistantCredentialKind.Connection,
            connection.Id,
            [.. connection.Permissions.Where(principal.HasScope)]);
    }

    internal async Task<bool> DisconnectAsync(
        AuthenticatedSession session,
        Guid connectionId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        AssistantConnection? connection = await database.Set<AssistantConnection>().SingleOrDefaultAsync(
            candidate => candidate.Id == connectionId && candidate.AccountId == session.AccountId,
            cancellationToken);
        if (connection is null)
        {
            return false;
        }

        await EndAsync(connection, session.SessionId, "OwnerRequested", cancellationToken);
        return true;
    }

    // Ends a connection because of what its client did.
    internal async Task EndAsync(Guid connectionId, string reason, CancellationToken cancellationToken)
    {
        AssistantConnection? connection = await database.Set<AssistantConnection>().SingleOrDefaultAsync(
            candidate => candidate.Id == connectionId,
            cancellationToken);
        if (connection is not null)
        {
            await EndAsync(connection, sessionId: null, reason, cancellationToken);
        }
    }

    internal static Guid? ReadConnectionId(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirst(ConnectionClaimType)?.Value, out Guid id) ? id : null;

    private async Task EndAsync(
        AssistantConnection connection,
        Guid? sessionId,
        string reason,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (!connection.Revoke(now))
        {
            return;
        }

        database.Add(SecurityAuditEvent.AssistantConnectionEnded(
            connection.AccountId,
            sessionId,
            connection.Id,
            connection.Permissions,
            reason,
            now));
        await database.SaveChangesAsync(cancellationToken);
    }

    private PendingAssistantRequest? OpenRequest(Guid accountId, string? sealedRequest) =>
        policy.IsEnabled &&
        protector.OpenRequest(sealedRequest) is { } request &&
        request.AccountId == accountId
            ? request
            : null;

    private AssistantAnswer Continue(PendingAssistantRequest request, Guid accountId, Guid? connectionId)
    {
        string decision = protector.Seal(new AssistantDecision(
            accountId,
            AssistantConsentProtector.Hash(request.Query),
            connectionId));
        return new AssistantAnswer(
            AssistantAnswerStatus.Answered,
            $"/connect/authorize{request.Query}&{AssistantConsentProtector.DecisionParameter}=" +
                Uri.EscapeDataString(decision));
    }

    private Task<ActiveConnection?> FindActiveAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        return (
            from connection in database.Set<AssistantConnection>().AsNoTracking()
            join account in database.Set<Account>().AsNoTracking()
                on connection.AccountId equals account.Id
            where connection.Id == connectionId &&
                connection.ActivatedAt != null &&
                connection.RevokedAt == null &&
                connection.ExpiresAt > now &&
                connection.SecurityStamp == account.SecurityStamp &&
                account.Status == AccountStatus.Active
            select new ActiveConnection(
                connection.Id,
                connection.AccountId,
                connection.ClientId,
                connection.Permissions,
                connection.ExpiresAt,
                connection.LastUsedAt))
            .SingleOrDefaultAsync(cancellationToken);
    }

    private async Task RecordUseAsync(ActiveConnection connection, CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (connection.LastUsedAt is DateTimeOffset lastUsed && now - lastUsed < LastUsedPrecision)
        {
            return;
        }

        int updated = await database.Set<AssistantConnection>()
            .Where(row =>
                row.Id == connection.Id &&
                row.LastUsedAt == connection.LastUsedAt &&
                row.CreatedAt <= now)
            .ExecuteUpdateAsync(
                update => update.SetProperty(row => row.LastUsedAt, now),
                cancellationToken);
        if (updated == 1 && connection.LastUsedAt?.UtcDateTime.Date != now.UtcDateTime.Date)
        {
            database.Add(SecurityAuditEvent.AssistantConnectionUsed(
                connection.AccountId,
                connection.Id,
                connection.Permissions,
                now));
            await database.SaveChangesAsync(cancellationToken);
        }
    }

    private sealed record ListedConnection(AssistantConnection Connection, Guid SecurityStamp);

    private sealed record ActiveConnection(
        Guid Id,
        Guid AccountId,
        string ClientId,
        string[] Permissions,
        DateTimeOffset ExpiresAt,
        DateTimeOffset? LastUsedAt);
}

internal enum AssistantAnswerStatus
{
    Answered,
    RequestEnded,
    Invalid,
    WrongPassword,
    RateLimited,
    LimitReached,
}

internal sealed record AssistantAnswer(AssistantAnswerStatus Status, string? ContinueAt)
{
    internal static AssistantAnswer Failed(AssistantAnswerStatus status) => new(status, null);
}
