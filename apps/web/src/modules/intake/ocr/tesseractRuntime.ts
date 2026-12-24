import { createWorker, OEM, PSM, type Page, type Worker } from "tesseract.js";

import type { CoverWord } from "../find/coverText";
import type { PageText } from "../find/pageDetails";

export interface CoverWorker {
  readonly words: (image: Blob) => Promise<readonly CoverWord[]>;
  readonly page: (image: Blob) => Promise<PageText>;
  readonly terminate: () => Promise<unknown>;
}

// Everything the reader needs is served by the instance itself.
function ownAssets(origin: string, packed: boolean) {
  const base = new URL(origin).origin;
  return {
    corePath: `${base}/ocr/core`,
    langPath: `${base}/ocr/lang`,
    workerPath: `${base}/ocr/worker.min.js`,
    gzip: packed,
  } as const;
}

/** `packed`: whether the language files are still compressed. */
export async function loadCoverWorker(
  origin: string,
  packed: boolean,
): Promise<CoverWorker> {
  // Without its error handler the engine waits forever for a language file
  // that cannot be loaded.
  const worker = await new Promise<Worker>((resolve, reject) => {
    createWorker(["tur", "eng"], OEM.LSTM_ONLY, {
      ...ownAssets(origin, packed),
      errorHandler: (error: unknown) => {
        reject(new Error(`The text reader did not load: ${String(error)}`));
      },
    }).then(resolve, reject);
  });
  const read = async (image: Blob, mode: PSM) => {
    await worker.setParameters({ tessedit_pageseg_mode: mode });
    const { data } = await worker.recognize(image, {}, { blocks: true });
    return wordsOf(data);
  };
  return {
    // Covers scatter their text. Looking for loose words and for blocks of
    // text finds different ones, and each pass takes well under a second.
    words: async (image) => [
      ...(await read(image, PSM.SPARSE_TEXT)),
      ...(await read(image, PSM.AUTO)),
    ],
    page: async (image) => {
      await worker.setParameters({ tessedit_pageseg_mode: PSM.AUTO });
      const { data } = await worker.recognize(image);
      return { text: data.text };
    },
    terminate: () => worker.terminate(),
  };
}

function wordsOf(page: Page): readonly CoverWord[] {
  return (page.blocks ?? [])
    .flatMap((block) => block.paragraphs)
    .flatMap((paragraph) => paragraph.lines)
    .flatMap((line) => line.words)
    .map(({ bbox, confidence, text }) => ({
      text,
      confidence,
      height: bbox.y1 - bbox.y0,
    }));
}
