import { expect, it } from "vitest";

import type { LibraryCategory } from "./api/categoryApi";
import { indented, inTreeOrder, possibleParents } from "./categoryTree";

const category = (
  name: string,
  parentId: string | null = null,
): LibraryCategory => ({
  id: name,
  name,
  parentId,
  subject: null,
  bookCount: 0,
  totalBookCount: 0,
});
// By name, as the server gives them.
const library = [
  category("Antiquity", "History of philosophy"),
  category("Ethics", "Philosophy"),
  category("History of philosophy", "Philosophy"),
  category("Novel"),
  category("Philosophy"),
];
const names = (placed: ReturnType<typeof inTreeOrder>) =>
  placed.map(({ category: { name }, depth }) => `${String(depth)} ${name}`);

it("shows each category right after the one it lies under", () => {
  expect(names(inTreeOrder(library))).toEqual([
    "0 Novel",
    "0 Philosophy",
    "1 Ethics",
    "1 History of philosophy",
    "2 Antiquity",
  ]);
  expect(inTreeOrder(library).map(indented)[4]).toBe("\u2003\u2003Antiquity");
});

it("keeps a category whose parent is not in the list", () => {
  expect(names(inTreeOrder([category("Lost", "gone")]))).toEqual(["0 Lost"]);
});

it("offers only places where a category and those below it fit", () => {
  expect(names(possibleParents(library, "Philosophy"))).toEqual(["0 Novel"]);
  expect(names(possibleParents(library, "Novel"))).toEqual([
    "0 Philosophy",
    "1 Ethics",
    "1 History of philosophy",
    "2 Antiquity",
  ]);
  const deep = [...library, category("Stoa", "Antiquity")];
  expect(names(possibleParents(deep, "Philosophy"))).toEqual([]);
  expect(names(possibleParents(deep, null))).not.toContain("3 Stoa");
});
