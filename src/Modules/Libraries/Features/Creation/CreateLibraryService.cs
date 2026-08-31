using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Sync;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Libraries.Features.Creation;

internal sealed class CreateLibraryService(
    LegivumDbContext database,
    LibrarySyncMutationWriter syncWriter,
    ILibraryMembershipAuditRecorder auditRecorder,
    TimeProvider timeProvider)
{
    private const string CreationRequestConstraint =
        "ux_libraries_creator_request";

    internal async Task<CreateLibraryResult> CreateAsync(
        AuthenticatedRequestActor actor,
        Guid requestId,
        string name,
        string? description,
        bool isVisibleOnProfile,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        Library library;
        try
        {
            library = Library.Create(
                name,
                description,
                actor.AccountId,
                requestId,
                timeProvider.GetUtcNow(),
                isVisibleOnProfile);
        }
        catch (ArgumentException)
        {
            return CreateLibraryResult.Invalid;
        }

        await using var transaction = await database.Database
            .BeginTransactionAsync(cancellationToken);
        database.Add(library);
        try
        {
            // The journal upsert issues raw SQL referencing this library
            // row, so the pending insert must be flushed before the writer
            // runs; a duplicate creation request conflicts here.
            await database.SaveChangesAsync(cancellationToken);
            await syncWriter.CreateOwnerAsync(
                library.Id,
                actor.AccountId,
                library.CreatedAt,
                library.CreatedAt,
                cancellationToken);
            auditRecorder.RecordCreatorOwnerAssigned(actor, library.Id);

            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return CreateLibraryResult.Created(ToResponse(library));
        }
        catch (DbUpdateException exception) when (
            IsCreationRequestConflict(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            database.ChangeTracker.Clear();

            Library? existing = await database.Set<Library>()
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    candidate =>
                        candidate.CreatedByAccountId == actor.AccountId &&
                        candidate.CreationRequestId == requestId,
                    cancellationToken);
            if (existing is null)
            {
                throw;
            }

            return PayloadMatches(existing, library)
                ? CreateLibraryResult.Replayed(ToResponse(existing))
                : CreateLibraryResult.Conflict;
        }
    }

    private static bool IsCreationRequestConflict(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgresException)
            {
                return postgresException.SqlState == PostgresErrorCodes.UniqueViolation &&
                    string.Equals(
                        postgresException.ConstraintName,
                        CreationRequestConstraint,
                        StringComparison.Ordinal);
            }
        }

        return false;
    }

    private static bool PayloadMatches(Library existing, Library requested) =>
        string.Equals(existing.Name, requested.Name, StringComparison.Ordinal) &&
        string.Equals(
            existing.Description,
            requested.Description,
            StringComparison.Ordinal) &&
        existing.IsVisibleOnProfile == requested.IsVisibleOnProfile;

    private static LibraryResponse ToResponse(Library library) =>
        new(
            library.Id,
            library.Name,
            library.Description,
            library.IsVisibleOnProfile,
            LibraryRole.Owner.ToString(),
            library.CreatedAt);
}

internal sealed record CreateLibraryResult(
    CreateLibraryStatus Status,
    LibraryResponse? Library)
{
    internal static CreateLibraryResult Invalid { get; } =
        new(CreateLibraryStatus.Invalid, null);

    internal static CreateLibraryResult Conflict { get; } =
        new(CreateLibraryStatus.Conflict, null);

    internal static CreateLibraryResult Created(LibraryResponse library) =>
        new(CreateLibraryStatus.Created, library);

    internal static CreateLibraryResult Replayed(LibraryResponse library) =>
        new(CreateLibraryStatus.Replayed, library);
}

internal enum CreateLibraryStatus
{
    Created,
    Replayed,
    Conflict,
    Invalid,
}
