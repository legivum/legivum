using Legivum.BuildingBlocks.Persistence;

namespace Legivum.Modules.Reading.Domain;

/// <summary>
/// What one account wrote down about one work: a quote, its own words, or
/// both. It belongs to the account and not to a library, so nobody else sees it
/// and it stays when the copy goes.
/// </summary>
internal sealed class ReadingNote
{
    internal const int MaximumQuoteLength = 5_000;
    internal const int MaximumTextLength = 10_000;
    internal const int MaximumPage = 100_000;

    private ReadingNote()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid AccountId { get; private set; }
    internal Guid WorkId { get; private set; }

    /// <summary>Names the book once no library of the account holds it.</summary>
    internal string TitleSnapshot { get; private set; } = string.Empty;
    internal string? Quote { get; private set; }
    internal string? Text { get; private set; }
    internal int? Page { get; private set; }

    /// <summary>Both texts as <see cref="SearchKey"/> compares them.</summary>
    internal string SearchText { get; private set; } = string.Empty;
    internal long Revision { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }

    internal static ReadingNote Create(
        Guid id,
        Guid accountId,
        Guid workId,
        string titleSnapshot,
        ReadingNoteContent content,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (id == Guid.Empty || accountId == Guid.Empty || workId == Guid.Empty)
        {
            throw new ArgumentException("Note identity is invalid.");
        }
        EnsureUtc(now);
        var note = new ReadingNote
        {
            Id = id,
            AccountId = accountId,
            WorkId = workId,
            TitleSnapshot = ReadingText.RequiredSingleLine(titleSnapshot, 500, nameof(titleSnapshot)),
            Revision = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
        note.Apply(content);
        return note;
    }

    internal bool Says(ReadingNoteContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Quote == content.Quote && Text == content.Text && Page == content.Page;
    }

    internal void Change(ReadingNoteContent content, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(content);
        EnsureUtc(now);
        ArgumentOutOfRangeException.ThrowIfLessThan(now, UpdatedAt);
        if (Says(content))
        {
            return;
        }
        Apply(content);
        Revision = checked(Revision + 1);
        UpdatedAt = now;
    }

    private void Apply(ReadingNoteContent content)
    {
        Quote = content.Quote;
        Text = content.Text;
        Page = content.Page;
        SearchText = SearchKey.Fold($"{content.Quote}\n{content.Text}");
    }

    private static void EnsureUtc(DateTimeOffset value)
    {
        if (value.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Note timestamp must use UTC.", nameof(value));
        }
    }
}

/// <summary>What a note says, tidied and checked.</summary>
internal sealed record ReadingNoteContent
{
    private ReadingNoteContent(string? quote, string? text, int? page) =>
        (Quote, Text, Page) = (quote, text, page);

    internal string? Quote { get; }
    internal string? Text { get; }
    internal int? Page { get; }

    /// <summary>A page alone says nothing, so one of the texts is needed.</summary>
    internal static bool TryCreate(
        string? quote,
        string? text,
        int? page,
        out ReadingNoteContent? content)
    {
        content = null;
        if (page is < 1 or > ReadingNote.MaximumPage)
        {
            return false;
        }
        try
        {
            string? tidyQuote = ReadingText.OptionalPlainText(
                quote, ReadingNote.MaximumQuoteLength, nameof(quote));
            string? tidyText = ReadingText.OptionalPlainText(
                text, ReadingNote.MaximumTextLength, nameof(text));
            if (tidyQuote is null && tidyText is null)
            {
                return false;
            }
            content = new ReadingNoteContent(tidyQuote, tidyText, page);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
