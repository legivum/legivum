// The server's BookText: turns text somebody typed, or the phone read off a
// cover, into words that can be compared, so "Kürk", "KURK" and "kurk" agree.
const MAXIMUM_WORDS = 14;
const MAXIMUM_COMPARED_WORDS = 80;

// Printed on many covers, so useless for finding one book. They still count
// when comparing: "Kitap Hırsızı" and "The Road" are titles.
const noise = new Set(
  (
    "yayinlari yayinevi yayincilik yayin yayinlar kitabevi kitap kitaplari " +
    "baski basim roman oyku siir ceviren ceviri cev yazar yazan " +
    "turkcesi edition novel bestseller translated isbn dizisi klasikleri " +
    "the and ve bir ile by of"
  ).split(" "),
);

/** Without code points that have no meaning in any text. */
export const normalize = (text: string, form: "NFC" | "NFD" = "NFC") =>
  text.replaceAll(/\p{Noncharacter_Code_Point}/gu, "").normalize(form);

export const words = (text: string): readonly string[] =>
  normalize(text).match(/[\p{L}\p{Nd}]+/gu) ?? [];

/** Small letters without accents. */
export function fold(word: string): string {
  let folded = "";
  for (const character of normalize(word, "NFD").split(""))
    if (!/\p{Mn}/u.test(character))
      folded += /[ıİ]/u.test(character) ? "i" : character.toLowerCase();
  return folded;
}

export function searchWords(text: string): readonly string[] {
  const all = words(text);
  const telling = all.filter(
    (word) =>
      word.length > 1 &&
      !noise.has(fold(word)) &&
      (word.length > 2 || !/^[0-9]+$/u.test(word)),
  );
  // A title made only of common words still has to be searched.
  return distinctBy(telling.length === 0 ? all : telling, fold).slice(
    0,
    MAXIMUM_WORDS,
  );
}

export const comparedWords = (text: string): readonly string[] =>
  [...new Set(words(text).map(fold))].slice(0, MAXIMUM_COMPARED_WORDS);

/**
 * How much of `candidate` the given words account for, from 0 to 1, forgiving
 * the letters a camera commonly misreads.
 */
export function coverage(seen: readonly string[], candidate: string): number {
  const parts = words(candidate).map(fold);
  const lengthOf = (some: readonly string[]) =>
    some.reduce((total, word) => total + word.length, 0);
  return parts.length === 0
    ? 0
    : lengthOf(
        parts.filter((word) => seen.some((input) => similar(input, word))),
      ) / lengthOf(parts);
}

export function similar(left: string, right: string): boolean {
  if (left === right) return true;
  const shorter = Math.min(left.length, right.length);
  const allowed = shorter >= 9 ? 2 : shorter >= 4 ? 1 : 0;
  return (
    allowed > 0 &&
    Math.abs(left.length - right.length) <= allowed &&
    distance(left, right) <= allowed
  );
}

function distance(left: string, right: string): number {
  let previous = Array.from({ length: right.length + 1 }, (_, index) => index);
  for (let row = 1; row <= left.length; row += 1) {
    const current = [row];
    for (let column = 1; column <= right.length; column += 1)
      current.push(
        Math.min(
          (current[column - 1] ?? 0) + 1,
          (previous[column] ?? 0) + 1,
          (previous[column - 1] ?? 0) +
            (left[row - 1] === right[column - 1] ? 0 : 1),
        ),
      );
    previous = current;
  }
  return previous[right.length] ?? 0;
}

/** The first of each key, in order. */
export function distinctBy<T>(
  items: readonly T[],
  keyOf: (item: T) => string,
): readonly T[] {
  const seen = new Set<string>();
  return items.filter((item) => {
    const key = keyOf(item);
    return !seen.has(key) && seen.add(key);
  });
}
