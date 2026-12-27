import { describe, expect, it } from "vitest";

import { commonSubjects, subjectNamed } from "./commonSubjects";
import { lettersOf } from "./nameGroups";

describe("common subjects", () => {
  it.each([
    ["Felsefe", "philosophy"],
    ["felsefe ", "philosophy"],
    ["Philosophy", "philosophy"],
    ["SIIR", "poetry"],
    ["Bilimkurgu", "science-fiction"],
  ])("knows %s", (name, subject) => {
    expect(subjectNamed(name)).toBe(subject);
  });

  it("knows nothing about a name of the reader's own", () => {
    expect(subjectNamed("Annemin kitapları")).toBeNull();
    expect(subjectNamed("Fel")).toBeNull();
  });

  it.each(["en", "tr"] as const)("has each name once in %s", (language) => {
    const labels = Object.values(commonSubjects).map((byLanguage) =>
      lettersOf(byLanguage[language]),
    );
    expect(new Set(labels).size).toBe(labels.length);
  });
});
