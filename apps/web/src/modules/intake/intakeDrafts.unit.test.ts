import { describe, expect, it, vi } from "vitest";

import type { IntakeDraftV1 } from "../../offline";
import { canonicalFormat, createReviewedDraft } from "./intakeDrafts";

describe("intake draft submission identity", () => {
  it("keeps the key for unchanged retries and rotates it for every manual request change", () => {
    vi.spyOn(crypto, "randomUUID").mockReturnValue(
      "01989d56-e1db-4d8f-8f38-4f4b5ec04dff",
    );
    const draft = manualDraft();
    expect(review(draft, {})).toMatchObject({
      idempotencyKey: draft.idempotencyKey,
    });
    for (const change of [
      { title: "Poetics II" },
      { authors: "Aristotle, Editor" },
      { isbn: "9780000000002" },
      { editionNumber: "2" },
      { editionStatement: "Revised second edition" },
      { format: "EBook" as const, copyMedium: "Digital" as const },
      { hideFromPublic: true },
    ]) {
      expect(review(draft, change)).toMatchObject({
        idempotencyKey: "01989d56-e1db-4d8f-8f38-4f4b5ec04dff",
      });
    }
  });

  it("rotates a shared retry key when medium or privacy changes", () => {
    const draft = sharedDraft();
    expect(review(draft, {})).toMatchObject({
      source: "SharedCatalog",
      idempotencyKey: draft.idempotencyKey,
    });
    expect(review(draft, { copyMedium: "Digital" })).not.toMatchObject({
      idempotencyKey: draft.idempotencyKey,
    });
    expect(review(draft, { hideFromPublic: true })).not.toMatchObject({
      idempotencyKey: draft.idempotencyKey,
    });
  });
});

function review(
  draft: IntakeDraftV1,
  change: Partial<Parameters<typeof createReviewedDraft>[1]>,
) {
  return createReviewedDraft(draft, {
    title: draft.book.title,
    subtitle: draft.book.subtitle ?? "",
    titleLanguage: draft.book.titleLanguage ?? "",
    editionLanguage: draft.book.editionLanguage ?? "",
    publisher: draft.book.publisher ?? "",
    publicationYear: draft.book.publicationYear?.toString() ?? "",
    editionNumber: draft.book.editionNumber?.toString() ?? "",
    editionStatement: draft.book.editionStatement ?? "",
    pageCount: draft.book.pageCount?.toString() ?? "",
    authors: draft.book.authors.join(", "),
    translators: (draft.book.translators ?? []).join(", "),
    isbn: draft.book.isbn ?? "",
    format: canonicalFormat(draft.book.format),
    copyMedium: "Physical",
    hideFromPublic: false,
    ...change,
  });
}

function manualDraft(): IntakeDraftV1 {
  return {
    id: "01989d56-e1db-4d8f-8f38-4f4b5ec04de7",
    version: 1,
    libraryId: "01989d56-e1db-4d8f-8f38-4f4b5ec04de8",
    idempotencyKey: "01989d56-e1db-4d8f-8f38-4f4b5ec04de9",
    source: "Manual",
    status: "Ready",
    failureKind: null,
    createdAt: 1,
    updatedAt: 1,
    book: {
      title: "Poetics",
      authors: ["Aristotle"],
      isbn: "9780000000001",
      format: "Print",
      copyMedium: "Physical",
      hideFromPublic: false,
    },
  };
}

function sharedDraft(): IntakeDraftV1 {
  return {
    ...manualDraft(),
    source: "SharedCatalog",
    book: {
      ...manualDraft().book,
      sharedEditionId: "01989d56-e1db-4d8f-8f38-4f4b5ec04dea",
      format: "Audiobook",
    },
  };
}
