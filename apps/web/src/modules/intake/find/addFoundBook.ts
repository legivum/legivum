import type { IntakeDraftV1 } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { getBookCover, putBookCover, type BookSide } from "../../media";
import {
  candidateToDraft,
  type IntakeSessionDefaults,
} from "../candidateToDraft";
import { submitIntakeDraft } from "../batchIntake";
import type { BookCandidate } from "./bookSearchApi";
import { createRandomId } from "../../../shared/platform/randomId";

/** The reader's own photos of a book, kept until it is added. */
export interface BookPhotos {
  readonly front: Blob | null;
  readonly spine: Blob | null;
}

export const noPhotos: BookPhotos = { front: null, spine: null };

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

/** Stores the reader's photos of a book that was just added. */
export async function saveBookPhotos(
  client: LegivumApiClient,
  libraryId: string,
  catalogEntryId: string,
  photos: BookPhotos,
): Promise<boolean> {
  let saved = true;
  for (const side of ["front", "spine"] as const) {
    const photo = photos[side];
    if (photo !== null)
      saved =
        (await savePhoto(client, libraryId, catalogEntryId, side, photo)) &&
        saved;
  }
  return saved;
}

async function savePhoto(
  client: LegivumApiClient,
  libraryId: string,
  catalogEntryId: string,
  side: BookSide,
  photo: Blob,
): Promise<boolean> {
  const current = await getBookCover(client, libraryId, catalogEntryId);
  if (current.kind !== "ok") return false;
  const file = new File([photo], "cover.jpg", { type: "image/jpeg" });
  // The server handles a few images at a time and asks others to come back;
  // the same key makes repeating safe.
  const operationId = createRandomId();
  for (const delay of [0, ...BUSY_DELAYS_MS]) {
    await new Promise((resolve) => setTimeout(resolve, delay));
    const outcome = await putBookCover(
      client,
      libraryId,
      catalogEntryId,
      side,
      current.metadata.revision,
      file,
      operationId,
    );
    if (outcome !== "busy") return outcome === "ok";
  }
  return false;
}

export type AddFoundBookOutcome =
  /** `photos`: whether the photos, if any, were stored too. */
  | { readonly kind: "added"; readonly photos: boolean }
  /** Not added; the draft carries the reason and can be kept for later. */
  | { readonly kind: "failed"; readonly draft: IntakeDraftV1 };

export async function addFoundBook(
  client: LegivumApiClient,
  draft: IntakeDraftV1,
  photos: BookPhotos,
): Promise<AddFoundBookOutcome> {
  const result = await submitIntakeDraft(client, draft);
  if (result.catalogEntryId === null)
    return { kind: "failed", draft: result.draft };
  return {
    kind: "added",
    photos: await saveBookPhotos(
      client,
      draft.libraryId,
      result.catalogEntryId,
      photos,
    ),
  };
}
