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
});
