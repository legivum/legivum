import { describe, expect, it } from "vitest";

import { canonicalizeIsbn, sameIsbn } from "./isbnLookupApi";

describe("ISBN intake validation", () => {
  it.each([
    ["978-0-14-044914-3", "9780140449143"],
    ["0-306-40615-2", "0306406152"],
  ])("canonicalizes valid ISBN values", (value, expected) => {
    expect(canonicalizeIsbn(value)).toBe(expected);
  });

  it.each(["", "9780140449142", "030640615X", "hello"])(
    "rejects invalid ISBN %s",
    (value) => {
      expect(canonicalizeIsbn(value)).toBeNull();
    },
  );
});

describe("sameIsbn", () => {
  it("recognises the older form of a number", () => {
    expect(sameIsbn("0-14-044914-X", "9780140449143")).toBe(false);
    expect(sameIsbn("0140449140", "978-0-14-044914-3")).toBe(true);
    expect(sameIsbn("9786050212419", "9789750726439")).toBe(false);
    expect(sameIsbn(null, null)).toBe(false);
  });
});
