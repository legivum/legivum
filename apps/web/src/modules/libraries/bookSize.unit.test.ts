import { describe, expect, it } from "vitest";

import { heightText, parseHeight, seriesText } from "./bookSize";

describe("the height of a book", () => {
  it.each([
    ["", null],
    ["  ", null],
    ["21", 210],
    ["19,5", 195],
    ["19.5 cm", 195],
    ["2", 20],
    ["200", 2000],
  ])("reads %j", (text, height) => {
    expect(parseHeight(text)).toBe(height);
  });

  it.each(["1", "0", "201", "-3", "19,55", "13x20", "tall"])(
    "refuses %j",
    (text) => {
      expect(parseHeight(text)).toBeUndefined();
    },
  );

  it("writes what it reads back", () => {
    expect(heightText(195, "tr")).toBe("19,5");
    expect(heightText(210, "en")).toBe("21");
    expect(heightText(null, "tr")).toBe("");
    expect(parseHeight(heightText(1_005, "tr"))).toBe(1_005);
  });
});

it("names a series with its number", () => {
  expect(seriesText("Modern Klasikler", "45")).toBe("Modern Klasikler, 45");
  expect(seriesText("Modern Klasikler", null)).toBe("Modern Klasikler");
  expect(seriesText(null, null)).toBeNull();
});
