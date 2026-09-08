import { describe, expect, it } from "vitest";

import type { LibraryLocation } from "../../libraries";
import { buildLocationOptions } from "./locationHierarchy";

function location(
  id: string,
  name: string,
  parentLocationId: string | null,
  depth: number,
): LibraryLocation {
  return {
    id,
    libraryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04de7",
    parentLocationId,
    name,
    type: null,
    description: null,
    depth,
    sortOrder: 0,
  };
}

describe("buildLocationOptions", () => {
  it("renders the full readable path for nested locations", () => {
    const options = buildLocationOptions([
      location("a", "Home", null, 0),
      location("b", "Study", "a", 1),
      location("c", "Bookcase", "b", 2),
      location("d", "Shelf 3", "c", 3),
    ]);

    expect(options.map((option) => option.path)).toEqual([
      "Home",
      "Home / Study",
      "Home / Study / Bookcase",
      "Home / Study / Bookcase / Shelf 3",
    ]);
  });

  it("returns an empty list without inventing a No location entry", () => {
    expect(buildLocationOptions([])).toEqual([]);
  });

  it("falls back to the location name when a parent is missing", () => {
    const options = buildLocationOptions([
      location("b", "Orphan", "missing", 1),
    ]);
    expect(options[0]?.path).toBe("Orphan");
  });
});
