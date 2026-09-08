import type { LibraryLocation } from "../../libraries";

export interface LocationOption {
  readonly id: string;
  /** Full readable path, e.g. `Home / Study / Bookcase / Shelf 3`. */
  readonly path: string;
  readonly depth: number;
}

const PATH_SEPARATOR = " / ";
// Matches the backend Location.MaximumDepth guard; a cycle or corrupt parent
// chain can never expand past it.
const MAXIMUM_DEPTH = 16;

/**
 * Turns the flat, already-ordered location list into full-path options. The
 * backend orders by depth then parent, so every parent is seen before its
 * children and the path can be resolved in a single pass.
 */
export function buildLocationOptions(
  locations: readonly LibraryLocation[],
): readonly LocationOption[] {
  const byId = new Map<string, LibraryLocation>();
  for (const location of locations) {
    byId.set(location.id, location);
  }
  return locations.map((location) => ({
    id: location.id,
    path: resolvePath(location, byId),
    depth: Number(location.depth),
  }));
}

function resolvePath(
  location: LibraryLocation,
  byId: ReadonlyMap<string, LibraryLocation>,
): string {
  const segments: string[] = [location.name];
  let current = location.parentLocationId;
  let guard = 0;
  while (current !== null && guard < MAXIMUM_DEPTH) {
    const parent = byId.get(current);
    if (parent === undefined) break;
    segments.push(parent.name);
    current = parent.parentLocationId;
    guard += 1;
  }
  return segments.reverse().join(PATH_SEPARATOR);
}
