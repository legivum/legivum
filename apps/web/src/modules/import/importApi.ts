import type { LegivumApiClient } from "../../shared/api/apiClient";
import { inParts, type ImportOutcome, type ImportRow } from "./importRows";

/** What the server takes in one request. */
const MOST_COMPARED = 200;
/** Fewer than it takes, so that the progress moves on a slow server too. */
const ADDED_AT_ONCE = 25;

export type ImportFailure = "forbidden" | "not-found" | "signed-out" | "error";

export const csrf = { "X-CSRF-Token": "managed-by-auth-provider" } as const;

export interface ImportTarget {
  readonly client: LegivumApiClient;
  readonly libraryId: string;
  readonly source: string;
  readonly importId: string;
}

type Path =
  | "/api/v1/libraries/{libraryId}/book-imports/preview"
  | "/api/v1/libraries/{libraryId}/book-imports";

/** Says what adding the rows would do. Nothing is written. */
export function compareRows(
  target: ImportTarget,
  rows: readonly ImportRow[],
  onPart: (outcomes: readonly ImportOutcome[]) => void,
): Promise<ImportFailure | null> {
  return send(
    "/api/v1/libraries/{libraryId}/book-imports/preview",
    target,
    inParts(rows, MOST_COMPARED),
    onPart,
  );
}

/**
 * Adds the rows part by part and stops at the first part that fails. Sending
 * rows again is safe: the server knows them by their ID.
 */
export function addRows(
  target: ImportTarget,
  rows: readonly ImportRow[],
  onPart: (outcomes: readonly ImportOutcome[]) => void,
): Promise<ImportFailure | null> {
  return send(
    "/api/v1/libraries/{libraryId}/book-imports",
    target,
    inParts(rows, ADDED_AT_ONCE),
    onPart,
  );
}

async function send(
  path: Path,
  { client, libraryId, source, importId }: ImportTarget,
  parts: readonly (readonly ImportRow[])[],
  onPart: (outcomes: readonly ImportOutcome[]) => void,
): Promise<ImportFailure | null> {
  for (const part of parts) {
    try {
      const { data, response } = await client.POST(path, {
        body: { source, rows: [...part], importId },
        params: { path: { libraryId }, header: csrf },
      });
      if (data === undefined) return failureOf(response.status);
      onPart(data.items);
    } catch {
      return "error";
    }
  }
  return null;
}

export function failureOf(status: number): ImportFailure {
  if (status === 401) return "signed-out";
  if (status === 403) return "forbidden";
  return status === 404 ? "not-found" : "error";
}
