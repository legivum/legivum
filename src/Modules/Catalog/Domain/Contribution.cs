namespace Legivum.Modules.Catalog.Domain;

internal sealed class WorkContribution
{
    private WorkContribution()
    {
    }

    internal Guid WorkId { get; private set; }
    internal Guid ContributorId { get; private set; }
    internal Guid ScopeKey { get; private set; }
    internal ContributionRole Role { get; private set; }
    internal string CreditedAs { get; private set; } = string.Empty;
    internal int Position { get; private set; }

    internal static WorkContribution CreateAuthor(
        Guid workId,
        Guid contributorId,
        Guid scopeKey,
        string creditedAs,
        int position)
    {
        Validate(workId, contributorId, position);
        return new WorkContribution
        {
            WorkId = workId,
            ContributorId = contributorId,
            ScopeKey = scopeKey,
            Role = ContributionRole.Author,
            CreditedAs = CatalogText.RequiredSingleLine(creditedAs, 300, nameof(creditedAs)),
            Position = position,
        };
    }

    private static void Validate(Guid parentId, Guid contributorId, int position)
    {
        if (parentId == Guid.Empty || contributorId == Guid.Empty || position is < 0 or > 15)
        {
            throw new ArgumentException("Contribution identity or position is invalid.");
        }
    }
}

internal sealed class EditionContribution
{
    private EditionContribution()
    {
    }

    internal Guid EditionId { get; private set; }
    internal Guid ContributorId { get; private set; }
    internal Guid ScopeKey { get; private set; }
    internal ContributionRole Role { get; private set; }
    internal string CreditedAs { get; private set; } = string.Empty;
    internal int Position { get; private set; }

    internal static EditionContribution CreateTranslator(
        Guid editionId,
        Guid contributorId,
        Guid scopeKey,
        string creditedAs,
        int position)
    {
        if (editionId == Guid.Empty || contributorId == Guid.Empty || position is < 0 or > 15)
        {
            throw new ArgumentException("Contribution identity or position is invalid.");
        }

        return new EditionContribution
        {
            EditionId = editionId,
            ContributorId = contributorId,
            ScopeKey = scopeKey,
            Role = ContributionRole.Translator,
            CreditedAs = CatalogText.RequiredSingleLine(creditedAs, 300, nameof(creditedAs)),
            Position = position,
        };
    }
}

internal enum ContributionRole
{
    Author,
    Translator,
}
