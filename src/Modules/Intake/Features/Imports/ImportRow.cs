using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Reading.Contracts;

namespace Legivum.Modules.Intake.Features.Imports;

internal enum ImportPlace
{
    None,
    Shelf,
    Archive,
}

/// <summary>One row, split into what each module is asked to keep.</summary>
internal sealed record ImportRow(
    string SourceId,
    BookImportQuery Book,
    ImportPlace Place,
    bool IsToRead,
    ReadingImport Reading,
    IReadOnlyList<string> Categories,
    Guid? SameAsCatalogEntryId,
    bool IsAnotherBook)
{
    internal const int MaximumSourceIdLength = 100;
    internal const int MaximumNotes = 10;

    // The list of books to read has room for a short note only.
    private const int MaximumListNoteLength = 500;

    internal static ImportRow? Read(string source, ImportBookRow row)
    {
        if (row.Book is null ||
            !Enum.TryParse(row.Place, out ImportPlace place) ||
            !string.Equals(place.ToString(), row.Place, StringComparison.Ordinal) ||
            row.Status is not (null or "ToRead" or "Reading" or "Finished" or "Abandoned") ||
            place == ImportPlace.None && row.Status != "ToRead" ||
            row.Status is not ("Finished" or "Abandoned") && (row.FinishedOn is not null || row.FinishedYear is not null) ||
            row.Notes is { Count: > MaximumNotes } ||
            row.Notes?.Any(note => note is null) == true ||
            row.Categories?.Any(category => category is null) == true)
        {
            return null;
        }
        string key = $"{source}:{row.SourceId}";
        return new ImportRow(
            row.SourceId,
            new BookImportQuery(key, row.Book),
            place,
            row.Status == "ToRead",
            new ReadingImport(
                key,
                row.Status is null or "ToRead"
                    ? null
                    : new ImportedReading(
                        Enum.Parse<ImportedReadingStatus>(row.Status),
                        row.FinishedOn,
                        row.FinishedYear),
                row.Stars,
                row.Notes ?? []),
            row.Categories ?? [],
            row.SameAsCatalogEntryId,
            row.IsAnotherBook);
    }

    internal ToReadImport ToRead(Guid? workId) => new(
        Book.Key,
        Book.Book.Title,
        Book.Book.Authors ?? [],
        // A book of a library keeps its notes itself.
        Place == ImportPlace.None ? ListNote(Reading.Notes) : null,
        workId);

    private static string? ListNote(IReadOnlyList<string> notes)
    {
        string text = string.Join("\n\n", notes).Trim();
        if (text.EnumerateRunes().Count() <= MaximumListNoteLength)
        {
            return text.Length == 0 ? null : text;
        }
        return string.Concat(text.EnumerateRunes().Take(MaximumListNoteLength - 1)).TrimEnd() + "…";
    }
}
