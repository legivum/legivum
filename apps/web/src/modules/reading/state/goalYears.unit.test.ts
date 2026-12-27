import { describe, expect, it } from "vitest";

import { goalYears } from "./goalYears";

describe("the years with a reading goal", () => {
  it("offers the coming year from December on", () => {
    expect(goalYears(new Date(2026, 10, 30, 23, 59))).toEqual([2026]);
    expect(goalYears(new Date(2026, 11, 1))).toEqual([2026, 2027]);
    expect(goalYears(new Date(2026, 11, 31, 23, 59))).toEqual([2026, 2027]);
    expect(goalYears(new Date(2027, 0, 1))).toEqual([2027]);
  });
});
