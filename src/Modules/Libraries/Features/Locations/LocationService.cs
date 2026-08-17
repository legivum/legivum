using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Books;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Libraries.Features.Locations;

internal sealed class LocationService(
    LegivumDbContext database,
    TimeProvider timeProvider)
{
    private const int MaximumListCount = 500;
    private const string CreationRequestConstraint = "ux_locations_creator_request";

    internal async Task<CreateLocationResult> CreateAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid requestId,
        CreateLocationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(request);
        if (libraryId == Guid.Empty || requestId == Guid.Empty)
        {
            return CreateLocationResult.Invalid;
        }

        LocationAccessStatus access = await ReadAccessAsync(
            actor.AccountId,
            libraryId,
            requireEdit: true,
            cancellationToken);
        if (access != LocationAccessStatus.Allowed)
        {
            return access == LocationAccessStatus.NotFound
                ? CreateLocationResult.NotFound
                : CreateLocationResult.Forbidden;
        }

        int depth = 0;
        if (request.ParentLocationId is Guid parentLocationId)
        {
            int? parentDepth = await database.Set<Location>()
                .AsNoTracking()
                .Where(location =>
                    location.Id == parentLocationId &&
                    location.LibraryId == libraryId)
                .Select(location => (int?)location.Depth)
                .SingleOrDefaultAsync(cancellationToken);
            if (parentDepth is null)
            {
                return CreateLocationResult.ParentNotFound;
            }
            depth = checked(parentDepth.Value + 1);
        }

        Location requested;
        try
        {
            requested = Location.Create(
                libraryId,
                request.ParentLocationId,
                request.Name,
                request.Type,
                request.Description,
                depth,
                request.SortOrder,
                actor.AccountId,
                requestId,
                timeProvider.GetUtcNow());
        }
        catch (ArgumentException)
        {
            return CreateLocationResult.Invalid;
        }

        Location? existing = await FindExistingAsync(
            actor.AccountId,
            requestId,
            cancellationToken);
        if (existing is not null)
        {
            return Replay(existing, requested);
        }

        database.Add(requested);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            return CreateLocationResult.Created(ToResponse(requested));
        }
        catch (DbUpdateException exception) when (IsCreationRequestConflict(exception))
        {
            database.ChangeTracker.Clear();
            Location? raced = await FindExistingAsync(
                actor.AccountId,
                requestId,
                cancellationToken);
            if (raced is null)
            {
                throw;
            }
            return Replay(raced, requested);
        }
    }

    internal async Task<ListLocationsResult> ListAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        LocationAccessStatus access = await ReadAccessAsync(
            accountId,
            libraryId,
            requireEdit: false,
            cancellationToken);
        if (access != LocationAccessStatus.Allowed)
        {
            return ListLocationsResult.NotFound;
        }

        List<LocationResponse> items = await database.Set<Location>()
            .AsNoTracking()
            .Where(location => location.LibraryId == libraryId)
            .OrderBy(location => location.Depth)
            .ThenBy(location => location.ParentLocationId)
            .ThenBy(location => location.SortOrder)
            .ThenBy(location => location.Name)
            .ThenBy(location => location.Id)
            .Select(location => new LocationResponse(
                location.Id,
                location.LibraryId,
                location.ParentLocationId,
                location.Name,
                location.Type,
                location.Description,
                location.Depth,
                location.SortOrder))
            .Take(MaximumListCount + 1)
            .ToListAsync(cancellationToken);
        bool isTruncated = items.Count > MaximumListCount;
        if (isTruncated)
        {
            items.RemoveAt(MaximumListCount);
        }
        return ListLocationsResult.Found(new LocationListResponse(items, isTruncated));
    }

    private async Task<LocationAccessStatus> ReadAccessAsync(
        Guid accountId,
        Guid libraryId,
        bool requireEdit,
        CancellationToken cancellationToken)
    {
        LibraryRole? role = await database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership =>
                membership.AccountId == accountId &&
                membership.LibraryId == libraryId)
            .Select(membership => (LibraryRole?)membership.Role)
            .SingleOrDefaultAsync(cancellationToken);
        if (role is null)
        {
            return LocationAccessStatus.NotFound;
        }
        if (requireEdit && !LibraryBookAccessPolicy.CanAdd(role.Value))
        {
            return LocationAccessStatus.Forbidden;
        }
        return LocationAccessStatus.Allowed;
    }

    private Task<Location?> FindExistingAsync(
        Guid accountId,
        Guid requestId,
        CancellationToken cancellationToken) =>
        database.Set<Location>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                location =>
                    location.CreatedByAccountId == accountId &&
                    location.CreationRequestId == requestId,
                cancellationToken);

    private static CreateLocationResult Replay(Location existing, Location requested) =>
        existing.LibraryId == requested.LibraryId &&
        CryptographicOperations.FixedTimeEquals(
            existing.RequestFingerprint,
            requested.RequestFingerprint)
            ? CreateLocationResult.Replayed(ToResponse(existing))
            : CreateLocationResult.Conflict;

    private static bool IsCreationRequestConflict(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                return postgres.SqlState == PostgresErrorCodes.UniqueViolation &&
                    string.Equals(
                        postgres.ConstraintName,
                        CreationRequestConstraint,
                        StringComparison.Ordinal);
            }
        }
        return false;
    }

    private static LocationResponse ToResponse(Location location) =>
        new(
            location.Id,
            location.LibraryId,
            location.ParentLocationId,
            location.Name,
            location.Type,
            location.Description,
            location.Depth,
            location.SortOrder);
}

internal sealed record CreateLocationResult(
    CreateLocationStatus Status,
    LocationResponse? Location)
{
    internal static CreateLocationResult Invalid { get; } =
        new(CreateLocationStatus.Invalid, null);
    internal static CreateLocationResult NotFound { get; } =
        new(CreateLocationStatus.NotFound, null);
    internal static CreateLocationResult ParentNotFound { get; } =
        new(CreateLocationStatus.ParentNotFound, null);
    internal static CreateLocationResult Forbidden { get; } =
        new(CreateLocationStatus.Forbidden, null);
    internal static CreateLocationResult Conflict { get; } =
        new(CreateLocationStatus.Conflict, null);
    internal static CreateLocationResult Created(LocationResponse location) =>
        new(CreateLocationStatus.Created, location);
    internal static CreateLocationResult Replayed(LocationResponse location) =>
        new(CreateLocationStatus.Replayed, location);
}

internal enum CreateLocationStatus
{
    Created,
    Replayed,
    Invalid,
    NotFound,
    ParentNotFound,
    Forbidden,
    Conflict,
}

internal sealed record ListLocationsResult(
    ListLocationsStatus Status,
    LocationListResponse? Response)
{
    internal static ListLocationsResult NotFound { get; } =
        new(ListLocationsStatus.NotFound, null);
    internal static ListLocationsResult Found(LocationListResponse response) =>
        new(ListLocationsStatus.Found, response);
}

internal enum ListLocationsStatus
{
    Found,
    NotFound,
}

internal enum LocationAccessStatus
{
    Allowed,
    NotFound,
    Forbidden,
}
