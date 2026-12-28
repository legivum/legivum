import { describe, expect, it, vi } from "vitest";

import type { IntakeDraftV1 } from "../../offline";
import { copyDetailFields } from "../libraries";
import {
  canonicalFormat,
  createReviewedDraft,
  isDraftReviewEdited,
  fieldsOf,
  toAddRequest,
  withCopyDetails,
} from "./intakeDrafts";

describe("intake draft submission identity", () => {
  it("keeps the key for unchanged retries and rotates it for every manual request change", () => {
    const nextKey = "01989d56-e1db-4d8f-8f38-4f4b5ec04dff";
    vi.spyOn(crypto, "getRandomValues").mockImplementation((bytes) => {
      const digits = nextKey.replaceAll("-", "").match(/../gu) ?? [];
      (bytes as Uint8Array).set(digits.map((pair) => parseInt(pair, 16)));
      return bytes;
    });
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
      { binding: "Hardcover" },
      { condition: "Good" },
      { acquiredOn: "2026-08-01" },
      { acquisitionSource: "Used bookshop" },
      { note: "Signed." },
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

describe("what a draft says about the copy", () => {
  const details = {
    binding: "Hardcover",
    condition: " Good ",
    acquiredOn: "2026-08-01",
    acquisitionSource: "Used bookshop",
    note: "Signed.\nSecond line.",
  };
  const kept = { ...details, condition: "Good" };

  it("is kept, sent with the book, and not an edit of a shared book", () => {
    const manual = review(manualDraft(), details);
    if (manual?.source !== "Manual") throw new Error("Not reviewed.");
    expect(manual.book).toMatchObject(kept);
    expect(toAddRequest(manual.book)).toMatchObject(kept);

    const shared = review(sharedDraft(), details);
    expect(shared?.source).toBe("SharedCatalog");
    // This one is an audiobook.
    expect(shared?.book).toMatchObject({ ...kept, binding: null });
    expect(shared?.idempotencyKey).not.toBe(sharedDraft().idempotencyKey);
  });

  it("counts as unsaved until it is saved", () => {
    const draft = manualDraft();
    expect(isDraftReviewEdited(draft, fieldsOf(draft))).toBe(false);
    const fields = { ...fieldsOf(draft), ...details };
    expect(isDraftReviewEdited(draft, fields)).toBe(true);
    const saved = withCopyDetails(draft, fields);
    expect(isDraftReviewEdited(saved, fieldsOf(saved))).toBe(false);
  });

  it("has no binding when the book is not printed", () => {
    const draft = review(manualDraft(), {
      ...details,
      format: "EBook",
      copyMedium: "Digital",
    });
    expect(draft?.book.binding).toBeNull();
    expect(draft?.book.condition).toBe("Good");
  });
});

describe("the series and height of a draft", () => {
  it("are saved, and refused where they make no sense", () => {
    const reviewed = review(manualDraft(), {
      seriesTitle: " Modern Klasikler ",
      seriesNumber: "45",
      height: "19,5",
    });
    expect(reviewed?.book).toMatchObject({
      seriesTitle: "Modern Klasikler",
      seriesNumber: "45",
      heightMillimetres: 195,
    });
    expect(review(manualDraft(), { seriesNumber: "45" })).toBeNull();
    expect(review(manualDraft(), { height: "tall" })).toBeNull();
  });
});

describe("intake draft default location", () => {
  const location = "01989d56-e1db-4d8f-8f38-4f4b5ec04dfb";

  it("saves a changed location and rotates the idempotency key", () => {
    const draft = manualDraft();
    const reviewed = review(draft, { locationId: location });
    expect(reviewed?.book.locationId).toBe(location);
    expect(reviewed?.idempotencyKey).not.toBe(draft.idempotencyKey);
  });

  it("keeps a shared draft shared when only the location changes", () => {
    const draft = sharedDraft();
    const reviewed = review(draft, { locationId: location });
    expect(reviewed?.source).toBe("SharedCatalog");
    expect(reviewed?.book.locationId).toBe(location);
    expect(reviewed?.idempotencyKey).not.toBe(draft.idempotencyKey);
  });

  it("drops the location when the reviewed medium becomes digital", () => {
    const draft: IntakeDraftV1 = {
      id: "01989d56-e1db-4d8f-8f38-4f4b5ec04de7",
      version: 1,
      libraryId: "01989d56-e1db-4d8f-8f38-4f4b5ec04de8",
      idempotencyKey: "01989d56-e1db-4d8f-8f38-4f4b5ec04de9",
      source: "SharedCatalog",
      status: "Ready",
      failureKind: null,
      createdAt: 1,
      updatedAt: 1,
      book: {
        sharedEditionId: "01989d56-e1db-4d8f-8f38-4f4b5ec04dea",
        title: "Poetics",
        authors: ["Aristotle"],
        isbn: "9780000000001",
        format: "Audiobook",
        copyMedium: "Physical",
        hideFromPublic: false,
        locationId: location,
      },
    };
    const reviewed = review(draft, {
      copyMedium: "Digital",
      locationId: location,
    });
    expect(reviewed?.book.locationId).toBeNull();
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
    publicationPlace: draft.book.publicationPlace ?? "",
    publicationYear: draft.book.publicationYear?.toString() ?? "",
    editionNumber: draft.book.editionNumber?.toString() ?? "",
    editionStatement: draft.book.editionStatement ?? "",
    pageCount: draft.book.pageCount?.toString() ?? "",
    seriesTitle: draft.book.seriesTitle ?? "",
    seriesNumber: draft.book.seriesNumber ?? "",
    height: "",
    authors: draft.book.authors.join(", "),
    translators: (draft.book.translators ?? []).join(", "),
    isbn: draft.book.isbn ?? "",
    format: canonicalFormat(draft.book.format),
    copyMedium: "Physical",
    hideFromPublic: false,
    locationId: draft.book.locationId,
    ...copyDetailFields(draft.book),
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
      locationId: null,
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
