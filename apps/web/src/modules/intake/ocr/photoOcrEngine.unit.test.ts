import { describe, expect, it, vi } from "vitest";

import { createPhotoOcrEngine, ocrAssetPaths } from "./photoOcrEngine";

describe("photo OCR engine", () => {
  it("uses one worker and processes prepared photos sequentially", async () => {
    const order: string[] = [];
    const terminate = vi.fn(() => Promise.resolve());
    const recognize = vi.fn((source: string) => {
      order.push(`recognize:${source}`);
      return Promise.resolve({
        data: { text: `  ${source} Ç  `, confidence: 91 },
      });
    });
    const preparePhoto = vi.fn((photo: File) => {
      order.push(`prepare:${photo.name}`);
      return Promise.resolve({
        source: photo.name,
        dispose: () => {
          order.push(`dispose:${photo.name}`);
        },
      });
    });
    const loadWorker = vi.fn(() => Promise.resolve({ recognize, terminate }));
    const engine = createPhotoOcrEngine({ loadWorker, preparePhoto });

    const result = await engine(
      [image("cover.jpg"), image("copyright.jpg")],
      new AbortController().signal,
      vi.fn(),
    );

    expect(loadWorker).toHaveBeenCalledOnce();
    expect(order).toEqual([
      "prepare:cover.jpg",
      "recognize:cover.jpg",
      "dispose:cover.jpg",
      "prepare:copyright.jpg",
      "recognize:copyright.jpg",
      "dispose:copyright.jpg",
    ]);
    expect(result.map((page) => page.text)).toEqual([
      "  cover.jpg Ç  ",
      "  copyright.jpg Ç  ",
    ]);
    expect(terminate).toHaveBeenCalledOnce();
  });

  it("terminates its worker when cancelled", async () => {
    const controller = new AbortController();
    const terminate = vi.fn(() => Promise.resolve());
    const engine = createPhotoOcrEngine({
      loadWorker: () =>
        Promise.resolve({
          recognize: () => new Promise(() => undefined),
          terminate,
        }),
      preparePhoto: () =>
        Promise.resolve({ source: "photo", dispose: vi.fn() }),
    });
    const pending = engine([image("cover.jpg")], controller.signal, vi.fn());
    controller.abort();
    await expect(pending).rejects.toMatchObject({ name: "AbortError" });
    expect(terminate).toHaveBeenCalled();
  });

  it("builds every runtime path from the application origin", () => {
    expect(ocrAssetPaths("https://books.example.test/some/path")).toEqual({
      corePath: "https://books.example.test/ocr/core",
      langPath: "https://books.example.test/ocr/lang",
      workerPath: "https://books.example.test/ocr/worker.min.js",
    });
  });
});

function image(name: string) {
  return new File([new Uint8Array([1])], name, { type: "image/jpeg" });
}
