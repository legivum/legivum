import { readFileSync } from "node:fs";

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

  it("has a name for every code of the server, and no other", () => {
    const server = readFileSync(
      new URL(
        "../../../../../src/Modules/Libraries/Domain/CommonSubjects.cs",
        import.meta.url,
      ),
      "utf8",
    );
    const codes = [...server.matchAll(/^ {8}"([a-z-]+)",$/gmu)].map(
      (match) => match[1],
    );
    expect(codes.length).toBeGreaterThan(40);
    expect([...commonSubjects.keys()].sort()).toEqual(codes.sort());
  });

  it("knows nothing about a name of the reader's own", () => {
    expect(subjectNamed("Annemin kitapları")).toBeNull();
    expect(subjectNamed("Fel")).toBeNull();
  });

  it.each(["en", "tr"] as const)("has each name once in %s", (language) => {
    const labels = [...commonSubjects.values()].map((byLanguage) =>
      lettersOf(byLanguage[language]),
    );
    expect(new Set(labels).size).toBe(labels.length);
  });
});
