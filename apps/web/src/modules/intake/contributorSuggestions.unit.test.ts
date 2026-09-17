import { describe, expect, it } from "vitest";

import {
  activeContributorSegment,
  applyContributorSuggestion,
} from "./contributorSuggestions";

describe("contributor suggestions", () => {
  it("uses only the contributor currently being typed", () => {
    expect(activeContributorSegment("Plato, Imm")).toBe("Imm");
  });

  it("preserves earlier contributors when a suggestion is selected", () => {
    expect(applyContributorSuggestion("Plato, Imm", "Immanuel Kant")).toBe(
      "Plato, Immanuel Kant",
    );
  });
});
