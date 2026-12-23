import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { components } from "../../../shared/api/generated/schema";

export type BookCandidate = components["schemas"]["IntakeBookCandidate"];

export type BookSearchOutcome =
  | { readonly kind: "found"; readonly candidates: readonly BookCandidate[] }
  | { readonly kind: "not-found" | "unavailable" | "network" };

/** The server refuses longer text; the first words matter most. */
export const MAX_SEARCH_TEXT = 400;

export async function searchBooksByText(
  client: LegivumApiClient,
  text: string,
  signal: AbortSignal,
): Promise<BookSearchOutcome> {
  try {
    const { data } = await client.GET("/api/v1/intake/books", {
      params: { query: { text: text.trim().slice(0, MAX_SEARCH_TEXT) } },
      signal,
    });
    if (data === undefined) return { kind: "network" };
    if (data.candidates.length > 0)
      return { kind: "found", candidates: data.candidates };
    return {
      kind: data.status === "Unavailable" ? "unavailable" : "not-found",
    };
  } catch {
    return { kind: "network" };
  }
}
