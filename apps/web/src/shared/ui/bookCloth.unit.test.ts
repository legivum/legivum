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

  it("stand as tall as the book is, within what a shelf can show", () => {
    const height = (millimetres: number, aspect: number | null = null) =>
      Number.parseFloat(
        (
          spineStyle("book", 200, aspect, millimetres) as Record<string, string>
        )["--h"] ?? "",
      );
    expect(height(195)).toBeLessThan(height(210));
    expect(height(210)).toBeLessThan(height(235));
    expect(height(210, 0.1)).toBe(height(210));
    expect(height(50)).toBe(8);
    expect(height(900)).toBe(15);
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
