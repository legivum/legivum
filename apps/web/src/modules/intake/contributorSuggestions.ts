import type { LegivumApiClient } from "../../shared/api/apiClient";

export type ContributorKind = "authors" | "translators" | "publishers";

export async function findContributorSuggestions(
  client: LegivumApiClient,
  query: string,
  kind: ContributorKind,
): Promise<readonly string[]> {
  const canonicalQuery = query.trim();
  if (Array.from(canonicalQuery).length < 2) return [];

  try {
    const { data } = await client.GET("/api/v1/search/metadata-suggestions", {
      params: { query: { query: canonicalQuery, kind } },
    });
    if (data === undefined) return [];
    return data.items;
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
