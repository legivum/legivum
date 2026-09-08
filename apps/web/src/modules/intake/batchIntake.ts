import type { IntakeDraftV1 } from "../../offline";
import type { LegivumApiClient } from "../../shared/api/apiClient";
import { addLibraryBook, reuseSharedBook } from "../libraries";
import { canonicalizeIsbn } from "./isbnLookupApi";
import { toAddRequest } from "./intakeDrafts";

export interface BatchIntakeResult {
  readonly added: number;
  readonly failed: number;
}

export function hasQueuedIsbn(
  drafts: readonly IntakeDraftV1[],
  isbn: string,
): boolean {
  const canonical = canonicalizeIsbn(isbn);
  return (
    canonical !== null &&
    drafts.some(
      (draft) =>
        draft.book.isbn !== null &&
        canonicalizeIsbn(draft.book.isbn) === canonical,
    )
  );
}

export async function submitIntakeDraft(
  client: LegivumApiClient,
  draft: IntakeDraftV1,
): Promise<IntakeDraftV1> {
  const outcome =
    draft.source === "Manual"
      ? await addLibraryBook(
          client,
          draft.libraryId,
          draft.idempotencyKey,
          toAddRequest(draft.book),
        )
      : await reuseSharedBook(client, draft.libraryId, draft.idempotencyKey, {
          sharedEditionId: draft.book.sharedEditionId,
          copyMedium: draft.book.copyMedium,
          hideFromPublic: draft.book.hideFromPublic,
          locationId: draft.book.locationId,
        });
  const succeeded = outcome.kind === "created";
  return {
    ...draft,
    status: succeeded ? "Added" : "Ready",
    failureKind: succeeded ? null : outcome.kind,
    updatedAt: Date.now(),
  };
}

export async function addAllReadyDrafts(
  client: LegivumApiClient,
  drafts: readonly IntakeDraftV1[],
  save: (draft: IntakeDraftV1) => Promise<boolean>,
): Promise<BatchIntakeResult> {
  let added = 0;
  let failed = 0;
  for (const draft of drafts) {
    if (draft.status !== "Ready") continue;
    try {
      const result = await submitIntakeDraft(client, draft);
      const persisted = await save(result);
      if (result.status === "Added" && persisted) added += 1;
      else failed += 1;
    } catch {
      failed += 1;
    }
  }
  return { added, failed };
}
