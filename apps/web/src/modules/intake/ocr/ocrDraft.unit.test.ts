import { describe, expect, it, vi } from "vitest";

import { createOcrDraft, fieldsFromOcrSuggestions } from "./ocrDraft";

describe("OCR intake draft", () => {
  it("maps reviewed OCR fields into the existing manual draft contract", () => {
    vi.spyOn(crypto, "randomUUID")
      .mockReturnValueOnce("01989d56-e1db-4d8f-8f38-4f4b5ec04de7")
      .mockReturnValueOnce("01989d56-e1db-4d8f-8f38-4f4b5ec04de8");
    const draft = createOcrDraft(
      "01989d56-e1db-4d8f-8f38-4f4b5ec04de9",
      { copyMedium: "Physical", hideFromPublic: true, locationId: null },
      {
        title: "Tanrısal Öngörü Üzerine",
        authors: "Seneca",
        translators: "C. Cengiz Çevik",
        isbn: "978-625-384-142-3",
        publisher: "Türkiye İş Bankası Kültür Yayınları",
        publicationYear: "2025",
        editionNumber: "3",
        editionStatement: "Gözden geçirilmiş üçüncü baskı",
        pageCount: "144",
      },
    );

    expect(draft).toMatchObject({
      source: "Manual",
      book: {
        title: "Tanrısal Öngörü Üzerine",
        translators: ["C. Cengiz Çevik"],
        isbn: "9786253841423",
        publicationYear: 2025,
        editionNumber: 3,
        editionStatement: "Gözden geçirilmiş üçüncü baskı",
        pageCount: 144,
        hideFromPublic: true,
      },
    });
  });

  it("rejects missing title, invalid ISBN, multiline, and invalid numeric fields", () => {
    const base = {
      title: "Book",
      authors: "",
      translators: "",
      isbn: "",
      publisher: "",
      publicationYear: "",
      editionNumber: "",
      editionStatement: "",
      pageCount: "",
    };
    const defaults = {
      copyMedium: "Physical" as const,
      hideFromPublic: false,
      locationId: null,
    };
    const libraryId = "01989d56-e1db-4d8f-8f38-4f4b5ec04de9";
    expect(
      createOcrDraft(libraryId, defaults, { ...base, title: "" }),
    ).toBeNull();
    expect(
      createOcrDraft(libraryId, defaults, { ...base, isbn: "123" }),
    ).toBeNull();
    expect(
      createOcrDraft(libraryId, defaults, { ...base, publisher: "A\nB" }),
    ).toBeNull();
    expect(
      createOcrDraft(libraryId, defaults, { ...base, pageCount: "1.5" }),
    ).toBeNull();
    expect(
      createOcrDraft(libraryId, defaults, { ...base, editionNumber: "0" }),
    ).toBeNull();
    expect(
      createOcrDraft(libraryId, defaults, {
        ...base,
        editionStatement: "First\nprinting",
      }),
    ).toBeNull();
    expect(
      createOcrDraft(libraryId, defaults, {
        ...base,
        editionStatement: "x".repeat(121),
      }),
    ).toBeNull();
  });

  it("turns field suggestions into editable strings including edition fields", () => {
    expect(
      fieldsFromOcrSuggestions({
        title: {
          value: "Book",
          confidence: "high",
          photoIndexes: [0],
          alternatives: [],
        },
        authors: null,
        translators: null,
        isbn: null,
        publisher: null,
        publicationYear: {
          value: 2025,
          confidence: "medium",
          photoIndexes: [1],
          alternatives: [],
        },
        pageCount: null,
        editionNumber: {
          value: 3,
          confidence: "medium",
          photoIndexes: [0],
          alternatives: [2],
        },
        editionStatement: {
          value: "Gözden geçirilmiş 3. baskı",
          confidence: "medium",
          photoIndexes: [0],
          alternatives: [],
        },
      }),
    ).toMatchObject({
      title: "Book",
      publicationYear: "2025",
      editionNumber: "3",
      editionStatement: "Gözden geçirilmiş 3. baskı",
    });
  });

  it("carries the default physical location and drops it for digital", () => {
    const fields = {
      title: "Located book",
      authors: "",
      translators: "",
      isbn: "",
      publisher: "",
      publicationYear: "",
      editionNumber: "",
      editionStatement: "",
      pageCount: "",
    };
    const physical = createOcrDraft(
      "01989d56-e1db-4d8f-8f38-4f4b5ec04de9",
      {
        copyMedium: "Physical",
        hideFromPublic: false,
        locationId: "01989d56-e1db-7d8f-8f38-4f4b5ec04dfb",
      },
      fields,
    );
    expect(physical?.book.locationId).toBe(
      "01989d56-e1db-7d8f-8f38-4f4b5ec04dfb",
    );
    const digital = createOcrDraft(
      "01989d56-e1db-4d8f-8f38-4f4b5ec04de9",
      {
        copyMedium: "Digital",
        hideFromPublic: false,
        locationId: "01989d56-e1db-7d8f-8f38-4f4b5ec04dfb",
      },
      fields,
    );
    expect(digital?.book.locationId).toBeNull();
  });

  it("leaves edition fields empty when no suggestion is present", () => {
    expect(
      fieldsFromOcrSuggestions({
        title: null,
        authors: null,
        translators: null,
        isbn: null,
        publisher: null,
        publicationYear: null,
        pageCount: null,
        editionNumber: null,
        editionStatement: null,
      }),
    ).toMatchObject({ editionNumber: "", editionStatement: "" });
  });
});
