import {
  groupNames,
  isOneLetterApart,
  wordsOf,
  type BookName,
  type NameGroup,
} from "./nameGroups";

// Titles and particles that one catalogue writes and another leaves out.
const commonWords = new Set(
  "prof pr doc dr yrd ord sir de di da la le del van von der den the".split(
    " ",
  ),
);

function keyOf(name: string): readonly string[] {
  const all = wordsOf(name);
  const telling = all.filter((word) => !commonWords.has(word));
  return telling.length === 0 ? all : telling;
}

const isInitialOf = (short: string, word: string) =>
  short.length === 1 && word.startsWith(short);

function mayBeSame(left: readonly string[], right: readonly string[]): boolean {
  if (left.join("") === right.join("")) return left.length > 0;
  const [fewer, more] =
    left.length <= right.length ? [left, right] : [right, left];
  const surname = fewer.at(-1) ?? "";
  // "Balzac" for "Honoré de Balzac"; a short word would fit too many people.
  if (fewer.length === 1) return surname.length >= 4 && surname === more.at(-1);
  // "Nietzsche, Friedrich" and "Friedrich Wilhelm Nietzsche".
  if (fewer.every((word) => more.includes(word))) return true;
  // "H. G. Wells" for "Herbert George Wells", with the initials in order.
  if (surname === more.at(-1)) {
    let next = 0;
    const given = fewer.slice(0, -1);
    for (const word of more.slice(0, -1)) {
      const wanted = given[next];
      if (
        wanted !== undefined &&
        (wanted === word ||
          isInitialOf(wanted, word) ||
          isInitialOf(word, wanted))
      )
        next += 1;
    }
    if (next === given.length) return true;
  }
  // One letter in one long word: "Ali Kaya" and "Ali Kara" are two people.
  if (fewer.length !== more.length) return false;
  const different = fewer.flatMap((word, index) =>
    word === more[index] ? [] : [[word, more[index] ?? ""] as const],
  );
  const [pair] = different;
  return (
    different.length === 1 &&
    pair !== undefined &&
    Math.min(pair[0].length, pair[1].length) >= 6 &&
    isOneLetterApart(pair[0], pair[1])
  );
}

/** Names that may belong to one author. Only a suggestion. */
export function groupAuthors(names: readonly BookName[]): readonly NameGroup[] {
  return groupNames(names, keyOf, mayBeSame);
}
