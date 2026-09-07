import type { OcrTextPage } from "./bookMetadataExtraction";

const OCR_MAX_EDGE = 2048;

export type PhotoOcrProgress = Readonly<{
  photoIndex: number;
  photoCount: number;
  recognitionProgress: number;
  status: string;
}>;

export type PhotoOcrEngine = (
  photos: readonly File[],
  signal: AbortSignal,
  onProgress: (progress: PhotoOcrProgress) => void,
) => Promise<readonly OcrTextPage[]>;

export type OcrWorker = Readonly<{
  recognize: (
    image: string,
    options: Readonly<{ rotateAuto: boolean }>,
  ) => Promise<Readonly<{ data: OcrTextPage }>>;
  terminate: () => Promise<unknown>;
}>;

type PreparedPhoto = Readonly<{
  source: string;
  dispose: () => void;
}>;

type OcrRuntime = Readonly<{
  loadWorker: (
    onProgress: (
      progress: Readonly<{ progress: number; status: string }>,
    ) => void,
  ) => Promise<OcrWorker>;
  preparePhoto: (photo: File, signal: AbortSignal) => Promise<PreparedPhoto>;
}>;

export const recognizeBookPhotos: PhotoOcrEngine = createPhotoOcrEngine({
  loadWorker: loadTesseractWorker,
  preparePhoto: downscaleForOcr,
});

export function createPhotoOcrEngine(runtime: OcrRuntime): PhotoOcrEngine {
  return async (photos, signal, onProgress) => {
    throwIfAborted(signal);
    let currentPhotoIndex = 0;
    const worker = await runtime.loadWorker(({ progress, status }) => {
      onProgress({
        photoIndex: currentPhotoIndex,
        photoCount: photos.length,
        recognitionProgress: progress,
        status,
      });
    });
    const abort = () => {
      void worker.terminate();
    };
    signal.addEventListener("abort", abort, { once: true });

    try {
      throwIfAborted(signal);
      const pages: OcrTextPage[] = [];
      for (let index = 0; index < photos.length; index += 1) {
        throwIfAborted(signal);
        currentPhotoIndex = index;
        onProgress({
          photoIndex: index,
          photoCount: photos.length,
          recognitionProgress: 0,
          status: "preparing image",
        });
        const photo = photos[index];
        if (photo === undefined) throw new Error("OCR photo index is invalid.");
        const image = await runtime.preparePhoto(photo, signal);
        try {
          const result = await withAbort(
            worker.recognize(image.source, { rotateAuto: true }),
            signal,
          );
          throwIfAborted(signal);
          pages.push({
            text: result.data.text.normalize("NFC"),
            confidence: result.data.confidence,
          });
        } finally {
          image.dispose();
        }
      }
      return pages;
    } finally {
      signal.removeEventListener("abort", abort);
      await worker.terminate().catch(() => undefined);
    }
  };
}

export function ocrAssetPaths(origin: string) {
  const canonicalOrigin = new URL(origin).origin;
  return {
    corePath: `${canonicalOrigin}/ocr/core`,
    langPath: `${canonicalOrigin}/ocr/lang`,
    workerPath: `${canonicalOrigin}/ocr/worker.min.js`,
  } as const;
}

async function loadTesseractWorker(
  onProgress: (
    progress: Readonly<{ progress: number; status: string }>,
  ) => void,
): Promise<OcrWorker> {
  const { loadTesseractWorker: load } = await import("./tesseractRuntime");
  return load(ocrAssetPaths(window.location.origin), onProgress);
}

async function downscaleForOcr(
  file: File,
  signal: AbortSignal,
): Promise<PreparedPhoto> {
  const bitmap = await createImageBitmap(file, {
    imageOrientation: "from-image",
  });
  try {
    throwIfAborted(signal);
    const scale = Math.min(
      1,
      OCR_MAX_EDGE / Math.max(bitmap.width, bitmap.height),
    );
    const width = Math.max(1, Math.round(bitmap.width * scale));
    const height = Math.max(1, Math.round(bitmap.height * scale));
    const canvas = document.createElement("canvas");
    canvas.width = width;
    canvas.height = height;
    const context = canvas.getContext("2d", { alpha: false });
    if (context === null)
      throw new Error("OCR image preparation is unavailable.");
    context.drawImage(bitmap, 0, 0, width, height);
    const blob = await canvasToBlob(canvas);
    throwIfAborted(signal);
    const source = URL.createObjectURL(blob);
    return {
      source,
      dispose: () => {
        URL.revokeObjectURL(source);
      },
    };
  } finally {
    bitmap.close();
  }
}

function canvasToBlob(canvas: HTMLCanvasElement): Promise<Blob> {
  return new Promise((resolve, reject) => {
    canvas.toBlob(
      (blob) => {
        if (blob === null) reject(new Error("OCR image preparation failed."));
        else resolve(blob);
      },
      "image/jpeg",
      0.9,
    );
  });
}

function throwIfAborted(signal: AbortSignal): void {
  if (signal.aborted)
    throw new DOMException("OCR was cancelled.", "AbortError");
}

function withAbort<T>(promise: Promise<T>, signal: AbortSignal): Promise<T> {
  if (signal.aborted) {
    return Promise.reject(new DOMException("OCR was cancelled.", "AbortError"));
  }
  return new Promise<T>((resolve, reject) => {
    const abort = () => {
      reject(new DOMException("OCR was cancelled.", "AbortError"));
    };
    signal.addEventListener("abort", abort, { once: true });
    promise.then(
      (value) => {
        signal.removeEventListener("abort", abort);
        resolve(value);
      },
      (error: unknown) => {
        signal.removeEventListener("abort", abort);
        reject(
          error instanceof Error ? error : new Error("OCR worker failed."),
        );
      },
    );
  });
}
