import { createWorker } from "tesseract.js";
import { afterEach, describe, expect, it, vi } from "vitest";

import { createBookReader } from "../find/coverText";

vi.mock("tesseract.js", () => ({
  createWorker: vi.fn(),
  OEM: { LSTM_ONLY: 1 },
  PSM: { AUTO: "3", SPARSE_TEXT: "11" },
}));

const load = vi.mocked(createWorker);
const origin = "https://books.example";

function openedIn(platform: string) {
  vi.stubGlobal("window", {
    location: { origin },
    Capacitor: { getPlatform: () => platform },
  });
}

afterEach(() => {
  vi.unstubAllGlobals();
  load.mockReset();
});

describe("the text reader", () => {
  it.each([
    ["web", true],
    ["android", false],
  ])("asks for the language files as %s has them", async (platform, gzip) => {
    openedIn(platform);
    load.mockResolvedValue({} as Awaited<ReturnType<typeof createWorker>>);
    await createBookReader();
    expect(load.mock.calls[0]?.[2]).toMatchObject({
      gzip,
      langPath: `${origin}/ocr/lang`,
    });
  });

  it("fails instead of waiting for a file that cannot be loaded", async () => {
    openedIn("web");
    // What the engine does: it reports the error and never settles.
    load.mockImplementation((_languages, _mode, options) => {
      options?.errorHandler?.("404");
      return new Promise(() => undefined);
    });
    await expect(createBookReader()).rejects.toThrow("did not load: 404");
  });
});
