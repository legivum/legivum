using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Domain;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Reading.Contracts;

namespace Legivum.Modules.Intake.Features.Imports;

internal enum ImportAddition
{
    Book,
    ToRead,
    Reading,
    Rating,
    Notes,
}

/// <summary>What will happen to one row. The preview and the import share it.</summary>
internal sealed class RowPlan
{
    private readonly SortedSet<ImportAddition> adds = [];
    private string status;

    private RowPlan(ImportRow row, string status, BookImportMatch? match) =>
        (Row, this.status, Match) = (row, status, match);

    internal ImportRow Row { get; }
    internal BookImportMatch? Match { get; }
    internal IReadOnlySet<ImportAddition> Adds => adds;

    /// <summary>The book as readings and lists know it, for one that is here.</summary>
    internal CatalogReadingTarget? Target { get; set; }
    internal Guid? WorkId { get; set; }

    /// <summary>What was added, once the row is carried out.</summary>
    internal ImportedBook? Created { get; set; }
    internal StagedReadingImport? Staged { get; set; }

    private bool IsHere => status == "Existing" && Row.Place != ImportPlace.None;

    // An entry that was imported before is finished: what the reader changed or
    // removed since must not come back.
    internal bool MayComplete => IsHere && Match?.Kind != BookImportMatchKind.Imported;
    internal bool MayBeListed => Row.IsToRead &&
        (Row.Place == ImportPlace.None || status == "New" || MayComplete);
    internal bool NeedsTarget => MayComplete ||
        Row.Place == ImportPlace.None && Match is { Kind: not BookImportMatchKind.SameTitle };

    internal static RowPlan Create(ImportRow row, BookImportMatch? match)
    {
        if (row.Place == ImportPlace.None)
        {
            // The list itself offers a book with the same title later.
            return new(row, "New", match is { Kind: BookImportMatchKind.SameTitle } ? null : match);
        }
        if (match is null || row.IsAnotherBook && match.Kind != BookImportMatchKind.Imported)
        {
            return new RowPlan(row, "New", null).With(ImportAddition.Book).WithReading();
        }
        bool isSame = match.Kind != BookImportMatchKind.SameTitle ||
            row.SameAsCatalogEntryId == match.CatalogEntryId;
        return new(row, isSame ? "Existing" : "Doubtful", match);
    }

    internal void Add(ReadingImportParts parts)
    {
        AddIf(parts.HasFlag(ReadingImportParts.Reading), ImportAddition.Reading);
        AddIf(parts.HasFlag(ReadingImportParts.Rating), ImportAddition.Rating);
        AddIf(parts.HasFlag(ReadingImportParts.Notes), ImportAddition.Notes);
    }

    internal void List(bool isMissing)
    {
        AddIf(isMissing, ImportAddition.ToRead);
        if (!isMissing && Row.Place == ImportPlace.None)
        {
            status = "Existing";
        }
    }

    internal ImportRowResponse ToResponse() => new(
        Row.SourceId,
        status,
        [.. adds.Select(addition => addition.ToString())],
        Match is null
            ? null
            : new ImportMatchResponse(
                Match.LibraryId,
                Match.LibraryName,
                Match.CopyId,
                Match.CatalogEntryId,
                Match.Title,
                Match.Authors,
                Match.Isbn,
                Match.Kind == BookImportMatchKind.Imported));

    internal BookImportRow ToRecord(Guid importId, Guid? listEntryId)
    {
        var record = BookImportRow.Create(
            importId,
            Created?.Title ?? Target?.Title ?? Row.Book.Book.Title.Trim(),
            WorkId);
        if (Created is not null)
        {
            record.WithBook(
                Created.EditionId,
                Created.CatalogEntryId,
                Created.CopyId,
                Created.CategoryIds,
                Created.NewCategoryIds);
        }
        if (Staged is not null)
        {
            record.WithReading(Staged.ReadingId, Staged.RatingId, Staged.NoteIds);
        }
        return record.WithListEntry(listEntryId);
    }

    private RowPlan With(ImportAddition addition)
    {
        adds.Add(addition);
        return this;
    }

    private RowPlan WithReading()
    {
        AddIf(Row.Reading.Reading is not null, ImportAddition.Reading);
        AddIf(Row.Reading.Stars is not null, ImportAddition.Rating);
        AddIf(Row.Reading.Notes.Count > 0, ImportAddition.Notes);
        return this;
    }

    private void AddIf(bool condition, ImportAddition addition)
    {
        if (condition)
        {
            adds.Add(addition);
        }
    }
}
