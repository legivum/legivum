import { describe, expect, it, vi } from "vitest";

import { extractBookMetadata } from "./bookMetadataExtraction";

describe("OCR book metadata extraction", () => {
  it("extracts labelled Turkish edition metadata without changing Unicode", () => {
    vi.setSystemTime(new Date("2026-09-06T00:00:00Z"));
    const result = extractBookMetadata([
      {
        text: "Başlık: Tanrısal Öngörü Üzerine\nYazar: Lucius Annaeus Seneca",
        confidence: 94,
      },
      {
        text: [
          "Çeviren: C. Cengiz Çevik",
          "Türkiye İş Bankası Kültür Yayınları",
          "1. Basım 2025",
          "144 sayfa",
          "ISBN 978-625-384-142-3",
        ].join("\n"),
        confidence: 91,
      },
    ]);

    expect(result.title).toMatchObject({
      value: "Tanrısal Öngörü Üzerine",
      confidence: "high",
      photoIndexes: [0],
    });
    expect(result.authors?.value).toEqual(["Lucius Annaeus Seneca"]);
    expect(result.translators?.value).toEqual(["C. Cengiz Çevik"]);
    expect(result.publisher?.value).toBe("Türkiye İş Bankası Kültür Yayınları");
    expect(result.publicationYear?.value).toBe(2025);
    expect(result.pageCount?.value).toBe(144);
    expect(result.isbn?.value).toBe("9786253841423");
  });

  it("keeps conflicting photo values as alternatives and lowers confidence", () => {
    const result = extractBookMetadata([
      { text: "Başlık: Devlet\nBasım 2024", confidence: 96 },
      { text: "Başlık: Politeia\nBasım 2023", confidence: 92 },
    ]);

    expect(result.title).toMatchObject({
      value: "Devlet",
      confidence: "medium",
      alternatives: ["Politeia"],
    });
    expect(result.publicationYear).toMatchObject({
      value: 2024,
      confidence: "medium",
      alternatives: [2023],
    });
  });

  it("uses only valid ISBN checksums and a low-confidence cover title fallback", () => {
    const result = extractBookMetadata([
      {
        text: "İlkçağ Felsefe Tarihi\n9786253841422\n9786253841423",
        confidence: 70,
      },
    ]);

    expect(result.title).toMatchObject({
      value: "İlkçağ Felsefe Tarihi",
      confidence: "low",
    });
    expect(result.isbn?.value).toBe("9786253841423");
  });

  it("suggests an edition number bound to a Turkish marker and keeps the year separate", () => {
    vi.setSystemTime(new Date("2026-09-06T00:00:00Z"));
    const result = extractBookMetadata([
      { text: "1. Basım 2025", confidence: 95 },
    ]);

    expect(result.editionNumber?.value).toBe(1);
    expect(result.publicationYear?.value).toBe(2025);
    expect(result.editionStatement?.value).toBe("1. Basım");
  });

  it("maps bounded Turkish and English ordinal edition markers", () => {
    const cases: readonly (readonly [string, number])[] = [
      ["3. Baskı", 3],
      ["2'nci Baskı", 2],
      ["Birinci baskı", 1],
      ["İkinci basım", 2],
      ["First edition", 1],
      ["2nd edition", 2],
      ["Third revised edition", 3],
      ["Revised third edition", 3],
    ];

    for (const [text, expected] of cases) {
      const result = extractBookMetadata([{ text, confidence: 90 }]);
      expect(result.editionNumber?.value, text).toBe(expected);
      expect(result.editionStatement?.value, text).toBeTruthy();
    }
  });

  it("preserves a revised Turkish edition statement verbatim without the year", () => {
    const result = extractBookMetadata([
      { text: "Gözden geçirilmiş 2. baskı 2025", confidence: 90 },
    ]);

    expect(result.editionNumber?.value).toBe(2);
    expect(result.editionStatement?.value).toBe("Gözden geçirilmiş 2. baskı");
    expect(result.publicationYear?.value).toBe(2025);
  });

  it("never treats a publication year or unmarked number as an edition", () => {
    const samples = [
      "Basım yılı 2025",
      "İlk kez 2025 yılında yayımlandı",
      "Copyright 2024",
      "144 sayfa",
      "9786253841423",
      "2. Cilt",
      "2025",
      "First published in 1998",
    ];

    for (const text of samples) {
      const result = extractBookMetadata([{ text, confidence: 90 }]);
      expect(result.editionNumber, text).toBeNull();
      expect(result.editionStatement, text).toBeNull();
    }
  });

  it("keeps conflicting edition numbers as alternatives and lowers confidence", () => {
    const result = extractBookMetadata([
      { text: "2. Baskı", confidence: 95 },
      { text: "3. Baskı", confidence: 92 },
    ]);

    expect(result.editionNumber).toMatchObject({
      value: 2,
      confidence: "medium",
      alternatives: [3],
    });
  });

  it("ignores an out-of-range edition ordinal entirely", () => {
    const result = extractBookMetadata([
      { text: "5000. Baskı", confidence: 95 },
    ]);

    expect(result.editionNumber).toBeNull();
    expect(result.editionStatement).toBeNull();
  });
});
