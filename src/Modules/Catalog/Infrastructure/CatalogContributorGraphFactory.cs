using System.Collections.Immutable;
using Legivum.Modules.Catalog.Domain;

namespace Legivum.Modules.Catalog.Infrastructure;

internal static class CatalogContributorGraphFactory
{
    internal static void AddAuthors(
        ImmutableArray<string> names,
        CatalogOwnership ownership,
        Work work,
        DateTimeOffset now,
        List<Contributor> contributors,
        List<WorkContribution> contributions)
    {
        for (int position = 0; position < names.Length; position++)
        {
            Contributor contributor = Contributor.Create(
                ownership,
                names[position],
                now);
            contributors.Add(contributor);
            contributions.Add(WorkContribution.CreateAuthor(
                work.Id,
                contributor.Id,
                work.ScopeKey,
                names[position],
                position));
        }
    }

    internal static void AddTranslators(
        ImmutableArray<string> names,
        CatalogOwnership ownership,
        Edition edition,
        DateTimeOffset now,
        List<Contributor> contributors,
        List<EditionContribution> contributions)
    {
        for (int position = 0; position < names.Length; position++)
        {
            Contributor contributor = Contributor.Create(
                ownership,
                names[position],
                now);
            contributors.Add(contributor);
            contributions.Add(EditionContribution.CreateTranslator(
                edition.Id,
                contributor.Id,
                edition.ScopeKey,
                names[position],
                position));
        }
    }
}
