import { fold, normalize, words } from "./bookText";
import { isbnKey, type BookCandidate } from "./bookSource";

// The server's BookSpelling: many records of Turkish books lost their letters
// on the way ("Toplum Sozlesmesi"). When another record found with them has the
// same words with accents, they are put back. Nothing is guessed without one.

/** Gives the books found together the best spelling any of them has. */
export function shareSpelling(
  books: readonly BookCandidate[],
): readonly BookCandidate[] {
  // Names mean the same in every record.
  const names = [
    ...new Set(
      books
        .flatMap((book) => [
          ...book.authors,
          ...book.translators,
          book.publisher ?? "",
        ])
        .filter((name) => countAccents(name) > 0),
    ),
  ];
  const fromNames = (name: string) => names.reduce(fillAccents, name);
  return books.map((book) => {
    const same = books.filter((other) => isSameBook(book, other));
    return {
      ...book,
      title: same.reduce(
        (title, other) => fillAccents(title, other.title),
        book.title,
      ),
      subtitle:
        book.subtitle === null
          ? null
          : same.reduce(
              (subtitle, other) => fillAccents(subtitle, other.subtitle),
              book.subtitle,
            ),
      publisher: book.publisher === null ? null : fromNames(book.publisher),
      authors: book.authors.map(fromNames),
      translators: book.translators.map(fromNames),
    };
  });
}

/**
 * `text` with the accents of `better` when both are the same words. Capitals
 * and punctuation stay as they are.
 */
function fillAccents(text: string, better: string | null): string {
  // The record with fewer accents is the damaged one, also where it has an
  // accent the other lacks: a wrong "ı" is a common damage.
  if (better === null || countAccents(better) <= countAccents(text))
    return text;
  const own = normalize(text).split("");
  const letters = normalize(better).split("").filter(isLetterOrDigit);
  const places = own.flatMap((letter, index) =>
    isLetterOrDigit(letter) ? [index] : [],
  );
  if (
    places.length !== letters.length ||
    words(text).map(fold).join(" ") !== words(better).map(fold).join(" ")
  )
    return text;

  const turkish = /[ığşİĞŞ]/u.test(better.normalize("NFC"));
  for (const [index, place] of places.entries()) {
    const mine = own[place] ?? "";
    const theirs = letters[index] ?? "";
    if (!isAscii(mine)) continue;
    if (!isAscii(theirs))
      own[place] = /\p{Lu}/u.test(mine) ? upper(theirs) : lower(theirs);
    // A capital of the dotted "i" that lost its dot.
    else if (turkish && mine === "I" && theirs === "i") own[place] = "İ";
  }
  return own.join("");
}

// The same number, or the same words by an author of the same surname: "Kar"
// and "Kâr" are different books.
function isSameBook(left: BookCandidate, right: BookCandidate): boolean {
  if (
    left.isbn !== null &&
    right.isbn !== null &&
    isbnKey(left.isbn) === isbnKey(right.isbn)
  )
    return true;
  const surname = surnameOf(left);
  return surname !== undefined && surname === surnameOf(right);
}

function surnameOf({ authors }: BookCandidate): string | undefined {
  const surname = words(authors[0] ?? "").at(-1);
  return surname === undefined ? undefined : fold(surname);
}

const isAscii = (letter: string) => letter <= "\u007f";
// One UTF-16 unit at a time, as the server compares them.
const isLetterOrDigit = (letter: string) => /[\p{L}\p{Nd}]/u.test(letter);
const countAccents = (text: string) =>
  text.split("").filter((letter) => !isAscii(letter) && /\p{L}/u.test(letter))
    .length;

// The rules of Turkish, whatever the language of the phone. A letter without a
// capital of its own ("ß") stays.
const upper = (letter: string) => {
  const capital = letter === "ı" ? "I" : letter.toUpperCase();
  return capital.length === 1 ? capital : letter;
};
const lower = (letter: string) => (letter === "İ" ? "i" : letter.toLowerCase());
