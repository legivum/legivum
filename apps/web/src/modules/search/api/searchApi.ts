import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { components } from "../../../shared/api/generated/schema";

export type BookSearchItem = components["schemas"]["BookSearchItemResponse"];

export type BookReadingStatus =
  "NotStarted" | "Reading" | "Paused" | "Completed" | "Abandoned";

// An empty query browses every accessible book through the filters alone.
export type BookSearchFilters = Readonly<{
  query: string;
  libraryId?: string;
  locationId?: string;
  state?: "Active" | "Archived";
  readingStatuses?: readonly BookReadingStatus[];
  cursor?: string;
}>;

export type BookSearchOutcome =
  | {
      readonly kind: "ok";
      readonly items: readonly BookSearchItem[];
      readonly nextCursor: string | null;
    }
  | { readonly kind: "invalid" | "unauthorized" | "error" };

export async function searchBooks(
  client: LegivumApiClient,
  filters: BookSearchFilters,
): Promise<BookSearchOutcome> {
  try {
    const { data, response } = await client.GET("/api/v1/search/books", {
      params: {
        query: {
          ...(filters.query === "" ? {} : { query: filters.query }),
          limit: 20,
          ...(filters.libraryId === undefined
            ? {}
            : { libraryId: filters.libraryId }),
          ...(filters.locationId === undefined
            ? {}
            : { locationId: filters.locationId }),
          ...(filters.state === undefined ? {} : { state: filters.state }),
          ...(filters.readingStatuses === undefined
            ? {}
            : { readingStatus: filters.readingStatuses.join(",") }),
          ...(filters.cursor === undefined ? {} : { cursor: filters.cursor }),
        },
      },
    });
    if (data !== undefined) {
      return { kind: "ok", items: data.items, nextCursor: data.nextCursor };
    }
    if (response.status === 400) return { kind: "invalid" };
    if (response.status === 401) return { kind: "unauthorized" };
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}
