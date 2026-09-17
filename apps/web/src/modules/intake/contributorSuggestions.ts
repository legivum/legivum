import type { LegivumApiClient } from "../../shared/api/apiClient";

export type ContributorKind = "authors" | "translators";

export async function findContributorSuggestions(
  client: LegivumApiClient,
  query: string,
  kind: ContributorKind,
): Promise<readonly string[]> {
  const canonicalQuery = query.trim();
  if (Array.from(canonicalQuery).length < 2) return [];

  try {
    const { data } = await client.GET("/api/v1/search/books", {
      params: { query: { query: canonicalQuery, limit: 20 } },
    });
    if (data === undefined) return [];

    const normalizedQuery = canonicalQuery.toLocaleLowerCase();
    return [...new Set(data.items.flatMap((item) => item[kind]))]
      .filter((name) => name.toLocaleLowerCase().includes(normalizedQuery))
      .sort((left, right) => {
        const leftStarts = left.toLocaleLowerCase().startsWith(normalizedQuery);
        const rightStarts = right
          .toLocaleLowerCase()
          .startsWith(normalizedQuery);
        if (leftStarts !== rightStarts) return leftStarts ? -1 : 1;
        return left.localeCompare(right);
      })
      .slice(0, 8);
  } catch {
    return [];
  }
}

export function activeContributorSegment(value: string): string {
  return value.slice(value.lastIndexOf(",") + 1).trim();
}

export function applyContributorSuggestion(
  value: string,
  suggestion: string,
): string {
  const separator = value.lastIndexOf(",");
  const prefix = separator < 0 ? "" : `${value.slice(0, separator).trim()}, `;
  return `${prefix}${suggestion}`;
}
