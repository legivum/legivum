import type { LegivumApiClient } from "../../shared/api/apiClient";
import type { components } from "../../shared/api/generated/schema";
import { csrf, failureOf, type ImportFailure } from "./importApi";

export type PastImport = components["schemas"]["BookImportResponse"];
export type UndoPreview =
  components["schemas"]["BookImportUndoPreviewResponse"];

export interface UndoTarget {
  readonly client: LegivumApiClient;
  readonly libraryId: string;
  readonly importId: string;
}

/** Undone: another window was faster. Changed: what was shown is outdated. */
export type UndoFailure = ImportFailure | "changed" | "undone";

const path = "/api/v1/libraries/{libraryId}/book-imports/{importId}/undo";

/** The reader's imports into the library, or null when they did not arrive. */
export async function listImports(
  client: LegivumApiClient,
  libraryId: string,
): Promise<readonly PastImport[] | null> {
  try {
    const { data, response } = await client.GET(
      "/api/v1/libraries/{libraryId}/book-imports",
      { params: { path: { libraryId } } },
    );
    if (data !== undefined) return data.items;
    // A server from before this feature remembers no imports.
    return response.status === 404 || response.status === 405 ? [] : null;
  } catch {
    return null;
  }
}

/** Says what undoing would remove. Nothing changes. */
export async function previewUndo({
  client,
  libraryId,
  importId,
}: UndoTarget): Promise<UndoPreview | UndoFailure> {
  try {
    const { data, response } = await client.GET(path, {
      params: { path: { libraryId, importId } },
    });
    if (data !== undefined) return data;
    return response.status === 409 ? "undone" : failureOf(response.status);
  } catch {
    return "error";
  }
}

/** Removes what the token stands for. Sending it again is safe. */
export async function undoImport(
  { client, libraryId, importId }: UndoTarget,
  confirmationToken: string,
): Promise<PastImport | UndoFailure> {
  try {
    const { data, response } = await client.POST(path, {
      body: { confirmationToken },
      params: { path: { libraryId, importId }, header: csrf },
    });
    if (data !== undefined) return data;
    return response.status === 409 ? "changed" : failureOf(response.status);
  } catch {
    return "error";
  }
}
