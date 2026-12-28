import { describe, expect, it } from "vitest";

import { setupCodeCredential } from "./setupCode";

describe("setupCodeCredential", () => {
  it("takes the code however it was typed", () => {
    const credential = "v2.ABCDE23456FGHJK789MN";
    for (const typed of [
      "ABCDE-23456-FGHJK-789MN",
      " abcde 23456 fghjk 789mn\n",
      "abcde23456fghjk789mn",
      "ABCDE–23456–FGHJK–789MN",
    ])
      expect(setupCodeCredential(typed)).toBe(credential);
  });

  it("refuses what cannot be a code", () => {
    for (const typed of [
      "",
      "ABCDE",
      "ABCDE-23456-FGHJK-789M0",
      "x".repeat(40),
    ])
      expect(setupCodeCredential(typed)).toBeNull();
  });
});
