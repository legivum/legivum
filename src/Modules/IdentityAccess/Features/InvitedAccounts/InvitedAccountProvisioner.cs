using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Domain;
using Legivum.Modules.IdentityAccess.Features.Sessions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.IdentityAccess.Features.InvitedAccounts;

internal sealed class InvitedAccountProvisioner(
    LegivumDbContext database,
    IPasswordHasher<Account> passwordHasher,
    TimeProvider timeProvider) : IInvitedAccountProvisioner
{
    private const string UsernameConstraint = "ux_accounts_normalized_username";

    public async Task<InvitedAccountProvisioningResult> ProvisionAsync(
        InvitedAccountProvisioningRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "Invited account provisioning requires an ambient transaction.");
        }
        if (request.Password is null || request.Password.Length is < 12 or > 128 ||
            request.LibraryId == Guid.Empty || request.InvitationId == Guid.Empty ||
            request.Role is not ("Admin" or "Editor" or "Viewer"))
        {
            return InvitedAccountProvisioningResult.Invalid;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Account account;
        try
        {
            account = Account.CreateMember(request.Username, now);
        }
        catch (ArgumentException)
        {
            return InvitedAccountProvisioningResult.Invalid;
        }

        string passwordHash = passwordHasher.HashPassword(account, request.Password);
        LocalCredential credential = LocalCredential.Create(
            account.Id,
            passwordHash,
            now);
        IssuedSession issuedSession = SessionTokenIssuer.Issue(account.Id, account.SecurityStamp, now);
        database.AddRange(
            account,
            credential,
            issuedSession.Session,
            SecurityAuditEvent.InvitedAccountCreated(
                account.Id,
                request.LibraryId,
                request.InvitationId,
                request.Role,
                now));
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            return InvitedAccountProvisioningResult.Success(
                account.Id,
                account.Username,
                issuedSession.Session.Id,
                issuedSession.Token,
                issuedSession.Session.AbsoluteExpiresAt);
        }
        catch (DbUpdateException exception) when (IsUsernameConflict(exception))
        {
            return InvitedAccountProvisioningResult.UsernameUnavailable;
        }
    }

    private static bool IsUsernameConflict(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                return postgres.SqlState == PostgresErrorCodes.UniqueViolation &&
                    string.Equals(
                        postgres.ConstraintName,
                        UsernameConstraint,
                        StringComparison.Ordinal);
            }
        }

        return false;
    }
}
