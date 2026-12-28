import { afterEach, expect, it, vi } from "vitest";

import { canShareFile, saveFile, shareFile } from "./saveFile";

const native = vi.hoisted(() => ({ save: vi.fn(), share: vi.fn() }));
vi.mock("./nativeFileSave", () => ({ FileSave: native }));

const picture = new File([new Uint8Array([0, 255, 128])], "Söz.jpg", {
  type: "image/jpeg",
});
const sent = { name: "Söz.jpg", mimeType: "image/jpeg", base64: "AP+A" };
const asAndroid = () => {
  vi.stubGlobal("Capacitor", { getPlatform: () => "android" });
};
const withShare = (share: unknown, canShare: unknown) => {
  Object.defineProperty(navigator, "share", {
    configurable: true,
    value: share,
  });
  Object.defineProperty(navigator, "canShare", {
    configurable: true,
    value: canShare,
  });
};

afterEach(() => {
  vi.unstubAllGlobals();
  vi.clearAllMocks();
  Reflect.deleteProperty(navigator, "share");
  Reflect.deleteProperty(navigator, "canShare");
});

it("offers sharing only where the browser takes files", () => {
  withShare(undefined, undefined);
  expect(canShareFile(picture)).toBe(false);
  withShare(vi.fn(), () => false);
  expect(canShareFile(picture)).toBe(false);
  withShare(vi.fn(), () => true);
  expect(canShareFile(picture)).toBe(true);
});

it("takes a closed share window for an answer, but not a failure", async () => {
  withShare(() => Promise.reject(new DOMException("", "AbortError")), vi.fn());
  await expect(shareFile(picture)).resolves.toBeUndefined();
  withShare(
    () => Promise.reject(new DOMException("", "NotAllowedError")),
    vi.fn(),
  );
  await expect(shareFile(picture)).rejects.toThrow();
});

it("hands the bytes to the Android app", async () => {
  asAndroid();
  native.save.mockResolvedValue({ saved: false });
  expect(canShareFile(picture)).toBe(true);
  await shareFile(picture);
  expect(native.share).toHaveBeenCalledWith(sent);
  expect(await saveFile(picture)).toBe(false);
  expect(native.save).toHaveBeenCalledWith(sent);
});
