import { isNativeAndroidApp } from "../../../shared/platform/runtimePlatform";
import type { PageText } from "./pageDetails";
import { preparePagePhoto } from "./pagePhoto";

// Reads the words printed on a cover, on the device. Only their search value
// matters: the reader sees the text and the books it leads to.
export interface CoverWord {
  readonly text: string;
  /** 0 to 100. */
  readonly confidence: number;
  /** Height in pixels: titles and authors are set larger than blurbs. */
  readonly height: number;
}

export interface BookReader {
  /** Words worth searching for. */
  readonly readCover: (image: Blob) => Promise<string>;
  /** The page's lines, as printed. */
  readonly readPage: (image: Blob) => Promise<PageText>;
  readonly close: () => void;
}

const MINIMUM_CONFIDENCE = 50;
const MAXIMUM_WORDS = 14;
// Texture and pictures turn into tiny or very short "words".
const MINIMUM_RELATIVE_HEIGHT = 0.12;

export function searchTextFromWords(words: readonly CoverWord[]): string {
  const legible = joinHyphenated(words).filter(
    ({ confidence, text }) =>
      confidence >= MINIMUM_CONFIDENCE && lettersOf(text).length > 1,
  );
  const tallest = Math.max(0, ...legible.map(({ height }) => height));
  const usable = legible.filter(
    ({ confidence, height, text }) =>
      height >= tallest * MINIMUM_RELATIVE_HEIGHT &&
      (lettersOf(text).length > 2 || confidence >= 80),
  );
  const chosen = new Map<string, CoverWord>();
  for (const word of [...usable].sort((a, b) => b.height - a.height)) {
    const key = lettersOf(word.text).toLocaleLowerCase("tr");
    if (chosen.size < MAXIMUM_WORDS && !chosen.has(key)) chosen.set(key, word);
  }
  // Back in reading order, so the text makes sense in the search box.
  const kept = new Set(chosen.values());
  return usable
    .filter((word) => kept.has(word))
    .map(({ text }) => trimPunctuation(text))
    .join(" ");
}

// Long titles are often broken across lines: "Tutuna-" / "mayanlar".
function joinHyphenated(words: readonly CoverWord[]): readonly CoverWord[] {
  const joined: CoverWord[] = [];
  for (const word of words) {
    const previous = joined.at(-1);
    if (
      previous !== undefined &&
      /\p{L}[-‐]$/u.test(previous.text) &&
      /^\p{Ll}/u.test(word.text)
    )
      joined[joined.length - 1] = {
        text: previous.text.slice(0, -1) + word.text,
        confidence: Math.min(previous.confidence, word.confidence),
        height: Math.max(previous.height, word.height),
      };
    else joined.push(word);
  }
  return joined;
}

function lettersOf(text: string): string {
  return text.replace(/[^\p{L}\p{N}]/gu, "");
}

function trimPunctuation(text: string): string {
  return text.replace(/^[^\p{L}\p{N}]+|[^\p{L}\p{N}]+$/gu, "");
}

export async function createBookReader(): Promise<BookReader> {
  const { loadCoverWorker } = await import("../ocr/tesseractRuntime");
  const worker = await loadCoverWorker(
    window.location.origin,
    // Android packaging unpacks .gz files and drops the ending.
    !isNativeAndroidApp(),
  );
  return {
    readCover: async (image) => searchTextFromWords(await worker.words(image)),
    readPage: async (image) => worker.page(await preparePagePhoto(image)),
    close: () => void worker.terminate(),
  };
}
