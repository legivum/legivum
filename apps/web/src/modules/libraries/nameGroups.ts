export type BookName = Readonly<{ name: string; bookCount: number }>;

export type NameGroup = Readonly<{
  // The name offered for all of them; the reader decides.
  suggestion: string;
  names: readonly BookName[];
}>;

// Catalogue records often lost their Turkish letters, so those do not count.
export function lettersOf(name: string): string {
  return name
    .replaceAll("ı", "i")
    .replaceAll("İ", "i")
    .normalize("NFD")
    .replace(/\p{M}/gu, "")
    .toLowerCase();
}

export function wordsOf(name: string): readonly string[] {
  return lettersOf(name)
    .split(/[^\p{L}\p{N}]+/u)
    .filter((word) => word !== "");
}

export function isOneLetterApart(left: string, right: string): boolean {
  if (Math.abs(left.length - right.length) > 1) return false;
  let start = 0;
  while (start < left.length && left[start] === right[start]) start += 1;
  let end = 0;
  while (
    end < Math.min(left.length, right.length) - start &&
    left[left.length - 1 - end] === right[right.length - 1 - end]
  )
    end += 1;
  return Math.max(left.length, right.length) - start - end <= 1;
}

/** Names that may mean the same by the rule. Only a suggestion. */
export function groupNames<Key>(
  names: readonly BookName[],
  keyOf: (name: string) => Key,
  mayBeSame: (left: Key, right: Key) => boolean,
): readonly NameGroup[] {
  const groups: { name: BookName; key: Key }[][] = [];
  for (const name of names) {
    const entry = { name, key: keyOf(name.name) };
    // The name can connect groups that had nothing in common so far.
    const related = groups.filter((group) =>
      group.some((other) => mayBeSame(entry.key, other.key)),
    );
    const rest = groups.filter((group) => !related.includes(group));
    groups.splice(0, groups.length, ...rest, [...related.flat(), entry]);
  }
  return groups
    .filter((group) => group.length > 1)
    .map((group) => {
      const members = group
        .map((entry) => entry.name)
        .sort(
          (left, right) =>
            right.bookCount - left.bookCount ||
            left.name.localeCompare(right.name, "tr"),
        );
      return { suggestion: suggestName(members), names: members };
    })
    .sort((left, right) => bookCountOf(right) - bookCountOf(left));
}

export function bookCountOf(group: NameGroup): number {
  return group.names.reduce((sum, name) => sum + name.bookCount, 0);
}

// The most used wording, in its spelling with the most accented letters: a
// record loses "ş" and "ı" far more often than it gains them.
function suggestName(members: readonly BookName[]): string {
  const books = new Map<string, number>();
  for (const { name, bookCount } of members) {
    const wording = lettersOf(name);
    books.set(wording, (books.get(wording) ?? 0) + bookCount);
  }
  const accents = (name: string) => name.replace(/[\x20-\x7e]/gu, "").length;
  const best = [...members].sort(
    (left, right) =>
      (books.get(lettersOf(right.name)) ?? 0) -
        (books.get(lettersOf(left.name)) ?? 0) ||
      accents(right.name) - accents(left.name) ||
      right.bookCount - left.bookCount,
  )[0];
  return best?.name ?? "";
}
