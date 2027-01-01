import type { Schemas } from "../localData";
import { optionalIsbn } from "../rules";

export type BookCandidate = Schemas["IntakeBookCandidate"];

/** A record of one edition, found by its number. */
export interface EditionRecord {
  readonly title: string;
  readonly subtitle: string | null;
  readonly authors: readonly string[];
  readonly publisher: string | null;
  readonly publicationPlace: string | null;
  readonly publicationYear: number | null;
  readonly pageCount: number | null;
  readonly language: string | null;
}

/** What an outside service answered; anything but a lost connection. */
export interface SourceAnswer {
  readonly status: number;
  /** Where a redirect leads; it is never followed by itself. */
  readonly location: string | null;
  readonly body: string;
}

/** Puts one question to a source, in its turn. Throws when there is no answer. */
export type Ask = (path: string, signal: AbortSignal) => Promise<SourceAnswer>;

/**
 * An outside catalogue that a phone may ask by itself. Both questions end with
 * `"unavailable"` when it could not answer, and throw only when `signal` ended.
 */
export interface BookSource {
  readonly name: string;
  readonly byIsbn: (
    isbn: string,
    signal: AbortSignal,
  ) => Promise<
    | { readonly record: EditionRecord; readonly url: string }
    | "not-found"
    | "unavailable"
  >;
  /** Best first; tolerates words it does not know. */
  readonly byWords: (
    words: readonly string[],
    signal: AbortSignal,
  ) => Promise<readonly BookCandidate[] | "unavailable">;
}

/** The number without spaces and hyphens, or `null` when it is none. */
export function canonicalIsbn(value: unknown): string | null {
  try {
    return optionalIsbn(value);
  } catch {
    return null;
  }
}

/** The part that the ten- and thirteen-digit forms share. */
export const isbnKey = (isbn: string) =>
  isbn.length === 10 ? `978${isbn.slice(0, 9)}` : isbn.slice(0, 12);
