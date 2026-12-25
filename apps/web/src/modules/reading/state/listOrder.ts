export type RowBox = Readonly<{ top: number; height: number }>;

/** The list with one item taken from its place and put at another. */
export function moveItem<T>(
  items: readonly T[],
  from: number,
  to: number,
): readonly T[] {
  const item = items[from];
  if (item === undefined || from === to) return items;
  const rest = items.filter((_, index) => index !== from);
  return [...rest.slice(0, to), item, ...rest.slice(to)];
}

/**
 * Where a dragged row lands: it takes a neighbour's place once its leading edge
 * passes that neighbour's middle, so rows of different heights behave alike.
 */
export function dropIndex(
  rows: readonly RowBox[],
  from: number,
  distance: number,
): number {
  const dragged = rows[from];
  if (dragged === undefined) return from;
  const top = dragged.top + distance;
  const bottom = top + dragged.height;
  let to = from;
  rows.forEach((row, index) => {
    const middle = row.top + row.height / 2;
    if (index < from && top < middle) to = Math.min(to, index);
    if (index > from && bottom > middle) to = index;
  });
  return to;
}
