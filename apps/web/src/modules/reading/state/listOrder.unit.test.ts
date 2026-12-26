import { describe, expect, it } from "vitest";

import { dropIndex, moveItem } from "./listOrder";

describe("moving an item in a list", () => {
  it.each([
    [0, 2, "bcad"],
    [3, 0, "dabc"],
    [1, 2, "acbd"],
    [2, 2, "abcd"],
    [9, 0, "abcd"],
  ])("moves %i to %i", (from, to, expected) => {
    expect(moveItem(["a", "b", "c", "d"], from, to).join("")).toBe(expected);
  });
});

describe("where a dragged row lands", () => {
  // The third row is taller: it carries a note.
  const rows = [
    { top: 0, height: 80 },
    { top: 80, height: 80 },
    { top: 160, height: 160 },
    { top: 320, height: 80 },
  ];

  it.each([
    ["stays while it moves less than half a row", 0, 39, 0],
    ["passes a neighbour at its middle", 0, 41, 1],
    ["needs half of a tall row to pass it", 1, 79, 1],
    ["passes a tall row", 1, 81, 2],
    ["goes to the very end", 0, 4000, 3],
    ["goes up", 3, -81, 2],
    ["goes to the very top", 3, -4000, 0],
  ])("%s", (_, from, distance, expected) => {
    expect(dropIndex(rows, from, distance)).toBe(expected);
  });
});
