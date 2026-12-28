import { describe, expect, it } from "vitest";

import { clampText, fitText, wrapLine } from "./textLayout";

// Every letter is half as wide as the type is high.
const measure = (text: string, size: number) => (text.length * size) / 2;
const box = {
  width: 400,
  height: 400,
  largest: 40,
  smallest: 20,
  lineHeight: () => 1.5,
};
const words = (text: string) => text.split(/\s+/u).filter(Boolean);

describe("fitText", () => {
  it("keeps every word, also where the size had to shrink", () => {
    const quote = "Kapısını henüz açmadığım odalar da benim evimdir. ".repeat(
      6,
    );
    const block = fitText(quote, box, measure);
    expect(block?.size).toBeLessThan(40);
    expect(block?.height).toBeLessThanOrEqual(400);
    expect(words(block?.lines.map(({ text }) => text).join(" ") ?? "")).toEqual(
      words(quote),
    );
  });

  it("refuses what would be too small to read instead of cutting it", () => {
    expect(fitText("uzun bir söz ".repeat(200), box, measure)).toBeNull();
  });

  it("sets the lines of a poem close and paragraphs apart", () => {
    const gap = (text: string) => {
      const block = fitText(text, { ...box, largest: 20 }, measure);
      const [first, second] = block?.lines ?? [];
      return (second?.top ?? 0) - (first?.top ?? 0) - (block?.lineHeight ?? 0);
    };
    expect(gap("Bir dize\nbir dize daha")).toBe(0);
    expect(gap("Bir dize\r\n\r\nyeni kıta")).toBe(10);
  });

  it("rather sets a poem smaller than break its lines", () => {
    const block = fitText("bir dize burada biter\nöteki de", box, measure);
    expect(block?.lines.map(({ text }) => text)).toEqual([
      "bir dize burada biter",
      "öteki de",
    ]);
    expect(block?.size).toBe(38);
  });

  it("makes few lines about equally long", () => {
    const block = fitText(
      "bir iki üç dört beş altı yedi",
      { ...box, smallest: 40 },
      measure,
    );
    const lengths = block?.lines.map(({ text }) => text.length) ?? [];
    expect(lengths).toHaveLength(2);
    expect(Math.min(...lengths)).toBeGreaterThan(10);
  });
});

describe("wrapLine", () => {
  const letters = (text: string) => text.length;
  it("breaks scripts without spaces between letters", () => {
    const text = "本".repeat(45);
    expect(wrapLine(text, 20, letters)).toEqual([
      "本".repeat(20),
      "本".repeat(20),
      "本".repeat(5),
    ]);
  });
  it("does not break a word", () => {
    expect(wrapLine("Çekoslovakyalı", 5, letters)).toBeNull();
  });
});

it("shows where a long title goes on", () => {
  const letters = (text: string) => text.length;
  expect(clampText("bir iki üç", 20, 2, letters)).toEqual(["bir iki üç"]);
  expect(clampText("bir iki üç dört beş altı", 8, 2, letters)).toEqual([
    "bir iki",
    "üç dört…",
  ]);
  expect(clampText("", 8, 2, letters)).toEqual([]);
});
