namespace Legivum.Modules.Catalog.Domain;

internal sealed class Work
{
    private readonly List<WorkTitle> titles = [];

    private Work()
    {
    }

    internal Guid Id { get; private set; }
    internal CatalogScope Scope { get; private set; }
    internal Guid? OwnerLibraryId { get; private set; }
    internal Guid ScopeKey { get; private set; }
    internal CatalogProvenance Provenance { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }
    internal IReadOnlyCollection<WorkTitle> Titles => titles;

    internal static Work Create(
        CatalogOwnership ownership,
        string preferredTitle,
        string? language,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ownership);
        CatalogGuard.Utc(now);
        var work = new Work
        {
            Id = Guid.CreateVersion7(),
            Scope = ownership.Scope,
            OwnerLibraryId = ownership.OwnerLibraryId,
            ScopeKey = ownership.ScopeKey,
            Provenance = CatalogProvenance.Manual,
            CreatedAt = now,
            UpdatedAt = now,
        };
        work.titles.Add(WorkTitle.Create(
            work.Id,
            work.ScopeKey,
            WorkTitleKind.Preferred,
            preferredTitle,
            language,
            position: 0));
        return work;
    }

    internal WorkTitle AddTitle(
        WorkTitleKind kind,
        string value,
        string? language,
        int position)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        var title = WorkTitle.Create(Id, ScopeKey, kind, value, language, position);
        titles.Add(title);
        return title;
    }

    internal WorkTitle? AddOptionalOriginalTitle(
        string? value,
        string? language)
    {
        string? canonicalValue = CatalogText.OptionalSingleLine(
            value,
            500,
            nameof(value));
        string? canonicalLanguage = CatalogLanguage.Canonicalize(
            language,
            nameof(language));
        if (canonicalValue is null)
        {
            if (canonicalLanguage is not null)
            {
                throw new ArgumentException(
                    "Original title language requires an original title.",
                    nameof(language));
            }

            return null;
        }

        return AddTitle(
            WorkTitleKind.Original,
            canonicalValue,
            canonicalLanguage,
            position: 0);
    }

    internal void UpdateTitles(
        string preferredTitle,
        string? preferredLanguage,
        string? originalTitle,
        string? originalLanguage,
        DateTimeOffset now)
    {
        CatalogGuard.Utc(now);
        string canonicalPreferredTitle = CatalogText.RequiredSingleLine(
            preferredTitle,
            500,
            nameof(preferredTitle));
        string? canonicalPreferredLanguage = CatalogLanguage.Canonicalize(
            preferredLanguage,
            nameof(preferredLanguage));
        string? canonicalOriginalTitle = CatalogText.OptionalSingleLine(
            originalTitle,
            500,
            nameof(originalTitle));
        string? canonicalOriginalLanguage = CatalogLanguage.Canonicalize(
            originalLanguage,
            nameof(originalLanguage));
        if (canonicalOriginalTitle is null && canonicalOriginalLanguage is not null)
        {
            throw new ArgumentException(
                "Original title language requires an original title.",
                nameof(originalLanguage));
        }

        WorkTitle preferred = titles.Single(title =>
            title.Kind == WorkTitleKind.Preferred && title.Position == 0);
        preferred.Update(canonicalPreferredTitle, canonicalPreferredLanguage);

        WorkTitle? original = titles.SingleOrDefault(title =>
            title.Kind == WorkTitleKind.Original);
        if (canonicalOriginalTitle is null)
        {
            if (original is not null)
            {
                titles.Remove(original);
            }
        }
        else if (original is null)
        {
            titles.Add(WorkTitle.Create(
                Id,
                ScopeKey,
                WorkTitleKind.Original,
                canonicalOriginalTitle,
                canonicalOriginalLanguage,
                position: 0));
        }
        else
        {
            original.Update(canonicalOriginalTitle, canonicalOriginalLanguage);
        }

        UpdatedAt = now;
    }
}

internal sealed class WorkTitle
{
    private WorkTitle()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid WorkId { get; private set; }
    internal Guid ScopeKey { get; private set; }
    internal WorkTitleKind Kind { get; private set; }
    internal string Value { get; private set; } = string.Empty;
    internal string? Language { get; private set; }
    internal int Position { get; private set; }

    internal static WorkTitle Create(
        Guid workId,
        Guid scopeKey,
        WorkTitleKind kind,
        string value,
        string? language,
        int position)
    {
        if (workId == Guid.Empty || position is < 0 or > 15)
        {
            throw new ArgumentException("Work title identity or position is invalid.");
        }
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        return new WorkTitle
        {
            Id = Guid.CreateVersion7(),
            WorkId = workId,
            ScopeKey = scopeKey,
            Kind = kind,
            Value = CatalogText.RequiredSingleLine(value, 500, nameof(value)),
            Language = CatalogLanguage.Canonicalize(language, nameof(language)),
            Position = position,
        };
    }

    internal void Update(string value, string? language)
    {
        Value = CatalogText.RequiredSingleLine(value, 500, nameof(value));
        Language = CatalogLanguage.Canonicalize(language, nameof(language));
    }
}

internal enum WorkTitleKind
{
    Preferred,
    Original,
    Alternative,
}
