import { describe, expect, it } from "vitest";

import type { IsbnIntakeCandidate } from "./isbnLookupApi";
import {
  candidateToDraft,
  locationForMedium,
  type IntakeSessionDefaults,
} from "./candidateToDraft";

const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
const locationId = "01989d56-e1db-7d8f-8f38-4f4b5ec04dfb";

function candidate(
  overrides: Partial<IsbnIntakeCandidate> = {},
): IsbnIntakeCandidate {
  return {
    title: "Poetics",
    subtitle: null,
    titleLanguage: null,
    editionLanguage: null,
    publisher: null,
    publicationYear: null,
    pageCount: null,
    authors: ["Aristotle"],
    translators: [],
    isbn: "9780000000001",
    format: "Print",
    sharedEditionId: null,
    ...overrides,
  } as IsbnIntakeCandidate;
}

function defaults(
  overrides: Partial<IntakeSessionDefaults> = {},
): IntakeSessionDefaults {
  return {
    copyMedium: "Physical",
    hideFromPublic: false,
    locationId,
    ...overrides,
  };
}

describe("locationForMedium", () => {
  it("keeps a location for a physical copy and drops it for digital", () => {
    expect(locationForMedium("Physical", locationId)).toBe(locationId);
    expect(locationForMedium("Digital", locationId)).toBeNull();
    expect(locationForMedium("Physical", null)).toBeNull();
  });
});

describe("candidateToDraft default location", () => {
  it("applies the default location to a physical ISBN/barcode draft", () => {
    const draft = candidateToDraft(candidate(), libraryId, defaults());
    expect(draft.source).toBe("Manual");
    expect(draft.book.locationId).toBe(locationId);
  });

  it("applies the default location to a shared catalog draft", () => {
    const draft = candidateToDraft(
      candidate({ sharedEditionId: "01989d56-e1db-7d8f-8f38-4f4b5ec04dea" }),
      libraryId,
      defaults(),
    );
    expect(draft.source).toBe("SharedCatalog");
    expect(draft.book.locationId).toBe(locationId);
  });

  it("drops the default location when the draft resolves to a digital medium", () => {
    const draft = candidateToDraft(
      candidate({ format: "EBook" }),
      libraryId,
      defaults({ copyMedium: "Digital" }),
    );
    expect(draft.book.copyMedium).toBe("Digital");
    expect(draft.book.locationId).toBeNull();
  });
});
