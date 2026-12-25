import { describe, expect, it } from "vitest";

import { clothClass, spineStyle } from "./bookCloth";

function width(pages: number | null, seed = "book"): number {
  const value = spineStyle(seed, pages)[
    "--w" as keyof ReturnType<typeof spineStyle>
  ];
  return Number.parseFloat(String(value));
}

describe("book spines", () => {
  it("grow with the page count", () => {
    expect(width(150)).toBeLessThan(width(400));
    expect(width(400)).toBeLessThan(width(600));
  });

  it("stay within a readable range for very short and very long books", () => {
    expect(width(1)).toBe(1.125);
    expect(width(5_000)).toBe(3.25);
  });

  it("stand level when they are photographed", () => {
    const heights = ["a", "b", "Devlet", "Phaidros"].map(
      (seed) => (spineStyle(seed, 200, 0.1) as Record<string, string>)["--h"],
    );
    expect(new Set(heights).size).toBe(1);
  });

  it("keep the same size and colour for the same book", () => {
    const own = spineStyle("same", 900, 0.1) as Record<string, string>;
    expect(
      parseFloat(own["--w"] ?? "") / parseFloat(own["--h"] ?? ""),
    ).toBeCloseTo(0.1, 2);
    expect(spineStyle("same", null)).toEqual(spineStyle("same", null));
    expect(clothClass("İnce Memed")).toBe(clothClass("İnce Memed"));
    expect(clothClass("İnce Memed")).toMatch(/^cloth-\d$/u);
  });
});
