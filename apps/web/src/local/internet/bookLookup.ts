import type { Schemas } from "../localData";
import { createAsk } from "./askOpenLibrary";
import { orderByMatch, withoutRepeats } from "./bookMatch";
import type { Ask, BookSource, EditionRecord } from "./bookSource";
import { shareSpelling } from "./bookSpelling";
import { comparedWords, searchWords } from "./bookText";
import { openLibrary } from "./openLibrary";

const MAXIMUM_CANDIDATES = 12;

/** The catalogues a phone may ask by itself; `null` where it may not. */
interface PhoneSources {
  readonly openLibrary: BookSource;
  /**
   * The union catalogue of Turkish libraries allowed lookups from Legivum
   * servers, not from everybody's phone. When its operator agrees, its source
   * goes here, is asked last as on the server, and is compared with it.
   */
  readonly turkishUnionCatalog: null;
}

/**
 * Looks books up without a server, by the rules of the server's
 * IsbnIntakeLookupService and BookTextSearchService as far as one source needs
 * them. Everything here is loaded with the first lookup.
 */
export function createBookLookup(ask: Ask = createAsk()) {
  const sources: PhoneSources = {
    openLibrary: openLibrary(ask),
    turkishUnionCatalog: null,
  };

  return {
    byIsbn: async (
      isbn: string,
      signal: AbortSignal,
    ): Promise<Schemas["IsbnIntakeLookupResponse"]> => {
      const { name, byIsbn } = sources.openLibrary;
      const found = await byIsbn(isbn, signal);
      if (found === "not-found") return { status: "NotFound", candidate: null };
      if (found === "unavailable")
        return { status: "Unavailable", candidate: null };
      return {
        status: "Found",
        candidate: editionCandidate(isbn, found.record, name, found.url),
      };
    },

    byWords: async (
      text: string,
      signal: AbortSignal,
    ): Promise<Schemas["BookTextSearchResponse"]> => {
      const words = searchWords(text);
      if (words.length === 0) return { status: "NotFound", candidates: [] };
      const seen = comparedWords(text);
      const { byWords } = sources.openLibrary;

      let answer = await byWords(words, signal);
      let found = answer === "unavailable" ? [] : orderByMatch(seen, answer);
      // A decorated title is often lost and leaves scraps beside the author's
      // name: "COELHO 164 can". Ask once more without them.
      const clear = words.filter((word) => /^\p{L}{4,}$/u.test(word));
      if (
        answer !== "unavailable" &&
        found.length === 0 &&
        clear.length > 0 &&
        clear.length < words.length
      ) {
        answer = await byWords(clear, signal);
        if (answer !== "unavailable") found = orderByMatch(seen, answer);
      }
      const candidates = withoutRepeats(
        orderByMatch(seen, shareSpelling(found)),
      ).slice(0, MAXIMUM_CANDIDATES);
      return {
        status:
          candidates.length > 0
            ? "Found"
            : answer === "unavailable"
              ? "Unavailable"
              : "NotFound",
        candidates: [...candidates],
      };
    },
  };
}

function editionCandidate(
  isbn: string,
  record: EditionRecord,
  provider: string,
  sourceUrl: string,
): Schemas["IsbnIntakeCandidate"] {
  const known: readonly (readonly [string, unknown])[] = [
    ["isbn", isbn],
    ["title", record.title],
    ["subtitle", record.subtitle],
    ["titleLanguage", record.language],
    ["editionLanguage", record.language],
    ["publisher", record.publisher],
    ["publicationPlace", record.publicationPlace],
    ["publicationYear", record.publicationYear],
    ["pageCount", record.pageCount],
    ["authors", record.authors[0] ?? null],
    ["format", "Print"],
  ];
  return {
    isbn,
    title: record.title,
    subtitle: record.subtitle,
    titleLanguage: record.language,
    editionLanguage: record.language,
    publisher: record.publisher,
    publicationPlace: record.publicationPlace,
    publicationYear: record.publicationYear,
    pageCount: record.pageCount,
    authors: [...record.authors],
    translators: [],
    format: "Print",
    sharedEditionId: null,
    provider,
    sources: known
      .filter(([, value]) => value !== null)
      .map(([field]) => ({ field, provider, sourceUrl })),
    seriesTitle: null,
    seriesNumber: null,
    heightMillimetres: null,
  };
}
