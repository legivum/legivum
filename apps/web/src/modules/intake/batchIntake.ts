import type { IntakeDraftV1 } from "../../offline";
import type { LegivumApiClient } from "../../shared/api/apiClient";
import {
  addLibraryBook,
  copyDetailFields,
  copyDetailValues,
  reuseSharedBook,
} from "../libraries";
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

/** `catalogEntryId` names the new book; `null` when it was not added. */
export async function submitIntakeDraft(
  client: LegivumApiClient,
  draft: IntakeDraftV1,
): Promise<Readonly<{ draft: IntakeDraftV1; catalogEntryId: string | null }>> {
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
          ...copyDetailValues(copyDetailFields(draft.book), draft.book.format),
        });
  const succeeded = outcome.kind === "created";
  return {
    draft: {
      ...draft,
      status: succeeded ? "Added" : "Ready",
      failureKind: succeeded ? null : outcome.kind,
      updatedAt: Date.now(),
    },
    catalogEntryId: succeeded ? outcome.catalogEntryId : null,
  };
}

export async function addAllReadyDrafts(
  client: LegivumApiClient,
  drafts: readonly IntakeDraftV1[],
  save: (draft: IntakeDraftV1) => Promise<boolean>,
  onAdded: (
    draft: IntakeDraftV1,
    catalogEntryId: string,
  ) => Promise<void> = () => Promise.resolve(),
): Promise<BatchIntakeResult> {
  let added = 0;
  let failed = 0;
  for (const draft of drafts) {
    if (draft.status !== "Ready") continue;
    try {
      const result = await submitIntakeDraft(client, draft);
      const persisted = await save(result.draft);
      if (result.catalogEntryId !== null)
        await onAdded(result.draft, result.catalogEntryId);
      if (result.catalogEntryId !== null && persisted) added += 1;
      else failed += 1;
    } catch {
      failed += 1;
    }
  }
  return { added, failed };
}
