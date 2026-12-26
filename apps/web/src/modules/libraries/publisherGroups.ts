export type PublisherName = Readonly<{ name: string; bookCount: number }>;

export type PublisherGroup = Readonly<{
  // The name offered for all of them; the reader decides.
  suggestion: string;
  names: readonly PublisherName[];
}>;

// Words that say what kind of company it is, not which one. Catalogues add,
// shorten and leave them out as they like.
const commonWords = new Set(
  (
    "yayin yayini yayinlari yayinevi yayincilik yayimcilik yay yayin evi " +
    "kitap kitaplari kitabevi kitabi kitapcilik kultur kulturu sanat " +
    "basim basimevi basin dagitim matbaasi matbaacilik turkiye " +
    "as ltd sti san tic ve and the a s co inc " +
    "press publishing publishers publisher publications books verlag editions"
  ).split(" "),
);

// Catalogue records often lost their Turkish letters, so those do not count.
function lettersOf(name: string): string {
  return name
    .replaceAll("ı", "i")
    .replaceAll("İ", "i")
    .normalize("NFD")
    .replace(/\p{M}/gu, "")
    .toLowerCase();
}

type Key = Readonly<{
  words: readonly string[];
  joined: string;
  initials: string;
  whole: string;
}>;

function keyOf(name: string): Key {
  const all = lettersOf(name)
    .split(/[^\p{L}\p{N}]+/u)
    .filter((word) => word !== "");
  const telling = all.filter((word) => !commonWords.has(word));
  const words = telling.length === 0 ? all : telling;
  return {
    words,
    joined: words.join(""),
    initials: all.map((word) => word.charAt(0)).join(""),
    whole: all.join(""),
  };
}

function isOneLetterApart(left: string, right: string): boolean {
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

function mayBeSame(left: Key, right: Key): boolean {
  if (left.joined === right.joined) return left.joined !== "";
  // "YKY" for "Yapı Kredi Yayınları"; two letters would fit too much.
  if (left.whole.length >= 3 && left.whole === right.initials) return true;
  if (right.whole.length >= 3 && right.whole === left.initials) return true;
  const [fewer, more] =
    left.words.length <= right.words.length ? [left, right] : [right, left];
  // One shared word is too little: "Can" and "Can Çocuk" are two publishers.
  if (
    fewer.words.length >= 2 &&
    fewer.words.every((word) => more.words.includes(word))
  )
    return true;
  return (
    Math.min(left.joined.length, right.joined.length) >= 7 &&
    isOneLetterApart(left.joined, right.joined)
  );
}

/** Names that may belong to one publisher. Only a suggestion. */
export function groupPublishers(
  names: readonly PublisherName[],
): readonly PublisherGroup[] {
  const groups: { name: PublisherName; key: Key }[][] = [];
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

export function bookCountOf(group: PublisherGroup): number {
  return group.names.reduce((sum, name) => sum + name.bookCount, 0);
}

// The most used wording, in its spelling with the most accented letters: a
// record loses "ş" and "ı" far more often than it gains them.
function suggestName(members: readonly PublisherName[]): string {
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
