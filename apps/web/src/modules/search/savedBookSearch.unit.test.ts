import { describe, expect, it } from "vitest";

import type { OfflineBookProjection } from "../../offline";
import { matchesSavedBook } from "./savedBookSearch";

const book = {
  title: "Kırmızı Saçlı Kadın",
  subtitle: "Bir roman",
  authors: ["Orhan Pamuk"],
  translators: ["Ekin Oklap"],
  isbn: "9789750835605",
} as unknown as OfflineBookProjection;

describe("searching saved books", () => {
  it.each([
    "",
    "KIRMIZI",
    "kirmizi sacli",
    "pamuk kadın",
    "oklap",
    "roman",
    "978-975-08-3560-5",
  ])("finds the book by %j", (query) => {
    expect(matchesSavedBook(book, query)).toBe(true);
  });

  it.each(["mavi", "kırmızı ev", "978975083560"])(
    "does not find it by %j",
    (query) => {
      expect(matchesSavedBook(book, query)).toBe(false);
    },
  );
});
