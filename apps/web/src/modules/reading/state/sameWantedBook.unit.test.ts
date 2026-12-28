import { expect, it } from "vitest";

import { findSameBook } from "./sameWantedBook";

const listed = [
  { title: "İnce Memed 1", author: "Yaşar Kemal" },
  { title: "Dune", author: null },
];

it.each([
  ["ince memed 1", "yasar kemal", "İnce Memed 1"],
  ["Ince Memed, 1", "", "İnce Memed 1"],
  ["İnce Memed 1", "Kemal", "İnce Memed 1"],
  ["dune", "Frank Herbert", "Dune"],
])("knows %s by %s", (title, author, found) => {
  expect(findSameBook(listed, { title, author })?.title).toBe(found);
});

it.each([
  ["İnce Memed 2", "Yaşar Kemal"],
  ["İnce Memed 1", "Orhan Kemal Yaşar"],
  ["Dune Messiah", ""],
])("leaves %s by %s alone", (title, author) => {
  expect(findSameBook(listed, { title, author })).toBeNull();
});
