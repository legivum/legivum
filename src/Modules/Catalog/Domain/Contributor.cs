namespace Legivum.Modules.Catalog.Domain;

internal sealed class Contributor
{
    private readonly List<ContributorName> names = [];

    private Contributor()
    {
    }

    internal Guid Id { get; private set; }
    internal CatalogScope Scope { get; private set; }
    internal Guid? OwnerLibraryId { get; private set; }
    internal Guid ScopeKey { get; private set; }
    internal CatalogProvenance Provenance { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }
    internal IReadOnlyCollection<ContributorName> Names => names;

    internal static Contributor Create(
        CatalogOwnership ownership,
        string displayName,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ownership);
        CatalogGuard.Utc(now);
        var contributor = new Contributor
        {
            Id = Guid.CreateVersion7(),
            Scope = ownership.Scope,
            OwnerLibraryId = ownership.OwnerLibraryId,
            ScopeKey = ownership.ScopeKey,
            Provenance = CatalogProvenance.Manual,
            CreatedAt = now,
            UpdatedAt = now,
        };
        contributor.names.Add(ContributorName.Create(
            contributor.Id,
            contributor.ScopeKey,
            displayName,
            preferred: true,
            position: 0));
        return contributor;
    }
}

internal sealed class ContributorName
{
    private ContributorName()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid ContributorId { get; private set; }
    internal Guid ScopeKey { get; private set; }
    internal string DisplayName { get; private set; } = string.Empty;
    internal string? Language { get; private set; }
    internal string? Script { get; private set; }
    internal bool IsPreferred { get; private set; }
    internal int Position { get; private set; }

    internal static ContributorName Create(
        Guid contributorId,
        Guid scopeKey,
        string displayName,
        bool preferred,
        int position)
    {
        if (contributorId == Guid.Empty || position is < 0 or > 15)
        {
            throw new ArgumentException("Contributor name identity or position is invalid.");
        }

        return new ContributorName
        {
            Id = Guid.CreateVersion7(),
            ContributorId = contributorId,
            ScopeKey = scopeKey,
            DisplayName = CatalogText.RequiredSingleLine(displayName, 300, nameof(displayName)),
            IsPreferred = preferred,
            Position = position,
        };
    }
}
