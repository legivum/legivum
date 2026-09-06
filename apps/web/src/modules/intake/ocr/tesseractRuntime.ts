import { createWorker, OEM } from "tesseract.js";

import type { OcrWorker } from "./photoOcrEngine";

export async function loadTesseractWorker(
  paths: Readonly<{
    corePath: string;
    langPath: string;
    workerPath: string;
  }>,
  onProgress: (
    progress: Readonly<{ progress: number; status: string }>,
  ) => void,
): Promise<OcrWorker> {
  return createWorker(["tur", "eng"], OEM.LSTM_ONLY, {
    ...paths,
    logger: onProgress,
  });
}
