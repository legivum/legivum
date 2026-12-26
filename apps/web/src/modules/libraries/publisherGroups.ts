import {
  groupNames,
  isOneLetterApart,
  wordsOf,
  type BookName,
  type NameGroup,
} from "./nameGroups";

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

type Key = Readonly<{
  words: readonly string[];
  joined: string;
  initials: string;
  whole: string;
}>;

function keyOf(name: string): Key {
  const all = wordsOf(name);
  const telling = all.filter((word) => !commonWords.has(word));
  const words = telling.length === 0 ? all : telling;
  return {
    words,
    joined: words.join(""),
    initials: all.map((word) => word.charAt(0)).join(""),
    whole: all.join(""),
  };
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
  names: readonly BookName[],
): readonly NameGroup[] {
  return groupNames(names, keyOf, mayBeSame);
}
