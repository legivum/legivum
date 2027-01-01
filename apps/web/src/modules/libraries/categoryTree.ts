import type { LibraryCategory } from "./api/categoryApi";

/** As many as the server lets lie under each other. */
export const MOST_LEVELS = 4;

export type PlacedCategory = Readonly<{
  category: LibraryCategory;
  /** 0 at the top. */
  depth: number;
}>;

/**
 * The categories as they are shown: each right after the one it lies under, and
 * in the order given among its neighbours. One whose parent is not in the list
 * stands at the top, so that none gets lost.
 */
export function inTreeOrder(
  categories: readonly LibraryCategory[],
): readonly PlacedCategory[] {
  const ids = new Set(categories.map((category) => category.id));
  const placed: PlacedCategory[] = [];
  const add = (parentId: string | null, depth: number) => {
    for (const category of categories) {
      const above =
        category.parentId !== null && ids.has(category.parentId)
          ? category.parentId
          : null;
      if (above !== parentId) continue;
      placed.push({ category, depth });
      add(category.id, depth + 1);
    }
  };
  add(null, 0);
  return placed;
}

/** Where a category can go: not under itself, and not below the last level. */
export function possibleParents(
  categories: readonly LibraryCategory[],
  moving: string | null,
): readonly PlacedCategory[] {
  const placed = inTreeOrder(categories);
  const start = placed.findIndex(({ category }) => category.id === moving);
  const own = placed[start];
  let end = start + 1;
  if (own !== undefined) while ((placed[end]?.depth ?? 0) > own.depth) end += 1;
  const moved = own === undefined ? [] : placed.slice(start, end);
  const levels =
    own === undefined
      ? 1
      : Math.max(...moved.map(({ depth }) => depth)) - own.depth + 1;
  return placed.filter(
    (place) =>
      !moved.includes(place) && place.depth + 1 + levels <= MOST_LEVELS,
  );
}

/** Spaces a list of choices keeps, so that lower ones stand further in. */
export const indented = ({ category, depth }: PlacedCategory): string =>
  "\u2003".repeat(depth) + category.name;
