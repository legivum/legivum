import { describe, expect, it } from "vitest";

import { searchTextFromWords } from "./coverText";

const word = (text: string, height = 40, confidence = 90) => ({
  text,
  height,
  confidence,
});

describe("text read off a cover", () => {
  it("joins a title broken across lines and keeps reading order", () => {
    expect(
      searchTextFromWords([
        word("Oğuz", 50),
        word("Atay", 50),
        word("Tutuna-", 120),
        word("mayanlar", 120),
        word("iletişim", 20),
      ]),
    ).toBe("Oğuz Atay Tutunamayanlar iletişim");
  });

  it("drops noise, unsure words and what both passes found", () => {
    expect(
      searchTextFromWords([
        word("|"),
        word("KÖRLÜK,", 90),
        word("xq", 30, 20),
        word("Körlük", 80),
        word("“SARAMAGO”", 60),
      ]),
    ).toBe("KÖRLÜK SARAMAGO");
  });

  it("prefers large print when a cover is full of text", () => {
    const blurb = Array.from({ length: 30 }, (_, index) =>
      word(`övgü${String(index)}`, 10),
    );
    const title = word("Simyacı", 60);
    const text = searchTextFromWords([...blurb, title]);
    expect(text.split(" ")).toHaveLength(14);
    expect(text).toContain("Simyacı");
    // Against a large title, specks are not text at all.
    expect(searchTextFromWords([...blurb, word("Simyacı", 200)])).toBe(
      "Simyacı",
    );
  });
});
