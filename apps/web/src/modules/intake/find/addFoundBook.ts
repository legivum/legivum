import type { IntakeDraftV1 } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { getBookCover, putBookCover } from "../../media";
import {
  candidateToDraft,
  type IntakeSessionDefaults,
} from "../candidateToDraft";
import { submitIntakeDraft } from "../batchIntake";
import type { BookCandidate } from "./bookSearchApi";

const BUSY_DELAYS_MS = [700, 2_000, 4_000];

export function foundBookToDraft(
  candidate: BookCandidate,
  libraryId: string,
  defaults: IntakeSessionDefaults,
): IntakeDraftV1 {
  return candidateToDraft(
    { ...candidate, titleLanguage: null },
    libraryId,
    defaults,
  );
}

/** Stores the reader's photo as the cover of a book that was just added. */
export async function saveCoverPhoto(
  client: LegivumApiClient,
  libraryId: string,
  catalogEntryId: string,
  photo: Blob,
): Promise<boolean> {
  const current = await getBookCover(client, libraryId, catalogEntryId);
  if (current.kind !== "ok") return false;
  const file = new File([photo], "cover.jpg", { type: "image/jpeg" });
  // The server handles a few images at a time and asks others to come back;
  // the same key makes repeating safe.
  const operationId = crypto.randomUUID();
  for (const delay of [0, ...BUSY_DELAYS_MS]) {
    await new Promise((resolve) => setTimeout(resolve, delay));
    const outcome = await putBookCover(
      client,
      libraryId,
      catalogEntryId,
      current.metadata.revision,
      file,
      operationId,
    );
    if (outcome !== "busy") return outcome === "ok";
  }
  return false;
}

export type AddFoundBookOutcome =
  /** `cover`: whether the photo was stored too; `null` without a photo. */
  | { readonly kind: "added"; readonly cover: boolean | null }
  /** Not added; the draft carries the reason and can be kept for later. */
  | { readonly kind: "failed"; readonly draft: IntakeDraftV1 };

export async function addFoundBook(
  client: LegivumApiClient,
  draft: IntakeDraftV1,
  photo: Blob | null,
): Promise<AddFoundBookOutcome> {
  const result = await submitIntakeDraft(client, draft);
  if (result.catalogEntryId === null)
    return { kind: "failed", draft: result.draft };
  return {
    kind: "added",
    cover:
      photo === null
        ? null
        : await saveCoverPhoto(
            client,
            draft.libraryId,
            result.catalogEntryId,
            photo,
          ),
  };
}
