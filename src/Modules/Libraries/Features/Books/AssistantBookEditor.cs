using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Copies;
using Legivum.Modules.Libraries.Features.Locations;

namespace Legivum.Modules.Libraries.Features.Books;

internal sealed class AssistantBookEditor(
    LegivumDbContext database,
    IAccountBookReader books,
    LibraryBookMetadataService metadata,
    CopyManagementService copies,
    LocationService locations,
    IAssistantAuditRecorder audit) : IAssistantBookEditor
{
    public async Task<AssistantBookAnswer> CorrectAsync(
        AssistantActor actor,
        Guid copyId,
        BookCorrection correction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(correction);
        CopyDetailResponse? before = await books.FindAsync(actor.AccountId, copyId, cancellationToken);
        if (before?.Edition is not { } edition)
        {
            return new(AssistantBookOutcome.NotFound);
        }
        HashSet<BookDetail> clear = [.. correction.Clear ?? []];
        var wanted = new UpdateBookMetadataRequest(
            edition.Revision,
            correction.Title ?? edition.Title,
            edition.TitleLanguage,
            Or(BookDetail.OriginalTitle, correction.OriginalTitle, edition.OriginalTitle),
            clear.Contains(BookDetail.OriginalTitle) ? null : edition.OriginalTitleLanguage,
            Or(BookDetail.Subtitle, correction.Subtitle, edition.Subtitle),
            Or(BookDetail.Language, correction.Language, edition.EditionLanguage),
            Or(BookDetail.Publisher, correction.Publisher, edition.Publisher),
            edition.PublicationPlace,
            clear.Contains(BookDetail.PublicationYear) ? null : correction.PublicationYear ?? edition.PublicationYear,
            edition.EditionNumber,
            edition.EditionStatement,
            Or(BookDetail.Isbn, correction.Isbn, edition.Isbn),
            clear.Contains(BookDetail.PageCount) ? null : correction.PageCount ?? edition.PageCount,
            edition.DurationSeconds,
            clear.Contains(BookDetail.Authors) ? [] : correction.Authors ?? edition.Authors,
            clear.Contains(BookDetail.Translators) ? [] : correction.Translators ?? edition.Translators,
            Or(BookDetail.Series, correction.SeriesTitle, edition.SeriesTitle),
            Or(BookDetail.Series, correction.SeriesNumber, edition.SeriesNumber),
            edition.HeightMillimetres);
        if (wanted with { Authors = edition.Authors, Translators = edition.Translators } == Same(edition) &&
            wanted.Authors!.SequenceEqual(edition.Authors) &&
            wanted.Translators!.SequenceEqual(edition.Translators))
        {
            return new(AssistantBookOutcome.Unchanged, before, before);
        }

        LibraryBookMetadataResult result = await RecordedAsync(actor, AssistantDataChange.BookCorrected, () =>
            metadata.UpdateAsync(actor.AccountId, before.LibraryId, before.CatalogEntryId, wanted, cancellationToken));
        return result.Status switch
        {
            LibraryBookMetadataStatus.Updated => new(
                AssistantBookOutcome.Done,
                before,
                await books.FindAsync(actor.AccountId, copyId, cancellationToken)),
            LibraryBookMetadataStatus.Invalid => new(AssistantBookOutcome.Invalid),
            LibraryBookMetadataStatus.NotFound => new(AssistantBookOutcome.NotFound),
            LibraryBookMetadataStatus.Forbidden => new(AssistantBookOutcome.Forbidden),
            _ => new(AssistantBookOutcome.Outdated),
        };

        string? Or(BookDetail detail, string? given, string? present) =>
            clear.Contains(detail) ? null : given ?? present;
    }

    private static UpdateBookMetadataRequest Same(BookMetadataResponse edition) => new(
        edition.Revision,
        edition.Title,
        edition.TitleLanguage,
        edition.OriginalTitle,
        edition.OriginalTitleLanguage,
        edition.Subtitle,
        edition.EditionLanguage,
        edition.Publisher,
        edition.PublicationPlace,
        edition.PublicationYear,
        edition.EditionNumber,
        edition.EditionStatement,
        edition.Isbn,
        edition.PageCount,
        edition.DurationSeconds,
        edition.Authors,
        edition.Translators,
        edition.SeriesTitle,
        edition.SeriesNumber,
        edition.HeightMillimetres);

    public async Task<AssistantBookAnswer> MoveAsync(
        AssistantActor actor,
        Guid copyId,
        Guid? locationId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        CopyDetailResponse? before = await books.FindAsync(actor.AccountId, copyId, cancellationToken);
        if (before is null)
        {
            return new(AssistantBookOutcome.NotFound);
        }
        if (before.Location?.Id == locationId)
        {
            return new(AssistantBookOutcome.Unchanged, before, before);
        }
        // Everything else of the copy is handed back as it is.
        return Answer(before, await RecordedAsync(actor, AssistantDataChange.CopyMoved, () => copies.UpdateAsync(
            AsReader(actor),
            before.LibraryId,
            copyId,
            new UpdateCopyRequest(
                before.Revision,
                locationId,
                before.Condition,
                before.AcquiredOn,
                before.AcquisitionSource,
                before.Note),
            cancellationToken)));
    }

    public async Task<AssistantBookAnswer> SetArchivedAsync(
        AssistantActor actor,
        Guid copyId,
        bool archived,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        CopyDetailResponse? before = await books.FindAsync(actor.AccountId, copyId, cancellationToken);
        if (before is null)
        {
            return new(AssistantBookOutcome.NotFound);
        }
        if (before.State == nameof(CopyState.Archived) == archived)
        {
            return new(AssistantBookOutcome.Unchanged, before, before);
        }
        return Answer(before, await RecordedAsync(
            actor,
            archived ? AssistantDataChange.CopyArchived : AssistantDataChange.CopyRestored,
            () => archived
                ? copies.ArchiveAsync(AsReader(actor), before.LibraryId, copyId, before.Revision, cancellationToken)
                : copies.RestoreAsync(AsReader(actor), before.LibraryId, copyId, before.Revision, cancellationToken)));
    }

    public async Task<IReadOnlyList<LocationResponse>> ListPlacesAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken) =>
        (await locations.ListAsync(accountId, libraryId, cancellationToken)).Response?.Items ?? [];

    // The entry of the log is stored by the same save as the change, or not at all.
    private async Task<T> RecordedAsync<T>(AssistantActor actor, AssistantDataChange change, Func<Task<T>> run)
    {
        audit.RecordDataChange(actor, change);
        try
        {
            return await run();
        }
        finally
        {
            database.ChangeTracker.Clear();
        }
    }

    // The copy only asks whose change it is; there is no session behind it.
    private static AuthenticatedRequestActor AsReader(AssistantActor actor) =>
        new(actor.AccountId, Guid.Empty, IsInstanceAdmin: false);

    private static AssistantBookAnswer Answer(CopyDetailResponse before, CopyManagementResult result) =>
        result.Status switch
        {
            CopyManagementStatus.Updated => new(AssistantBookOutcome.Done, before, result.Copy),
            CopyManagementStatus.NotFound => new(AssistantBookOutcome.NotFound),
            CopyManagementStatus.Forbidden => new(AssistantBookOutcome.Forbidden),
            CopyManagementStatus.LocationNotFound => new(AssistantBookOutcome.PlaceNotFound),
            CopyManagementStatus.StateConflict => new(AssistantBookOutcome.Archived),
            CopyManagementStatus.Invalid => new(AssistantBookOutcome.Invalid),
            _ => new(AssistantBookOutcome.Outdated),
        };
}
