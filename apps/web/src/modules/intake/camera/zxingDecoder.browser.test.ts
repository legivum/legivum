import { afterEach, expect, it, vi } from "vitest";

import { createIsbnCameraScanner } from "./isbnCameraScanner";

afterEach(() => {
  vi.restoreAllMocks();
});

const left = [
  "0001101",
  "0011001",
  "0010011",
  "0111101",
  "0100011",
  "0110001",
  "0101111",
  "0111011",
  "0110111",
  "0001011",
];
const parity = [
  "LLLLLL",
  "LLGLGG",
  "LLGGLG",
  "LLGGGL",
  "LGLLGG",
  "LGGLLG",
  "LGGGLL",
  "LGLGLG",
  "LGLGGL",
  "LGGLGL",
];

/** The stripes printed on the back of a book. */
function stripes(isbn: string): string {
  const digits = Array.from(isbn, Number);
  const flip = (code: string) =>
    code.replace(/[01]/gu, (bit) => (bit === "0" ? "1" : "0"));
  const right = (digit: number) => flip(left[digit] ?? "");
  const mirrored = (digit: number) =>
    Array.from(right(digit)).reverse().join("");
  const order = parity[digits[0] ?? 0] ?? "";
  return [
    "101",
    ...digits
      .slice(1, 7)
      .map((digit, index) =>
        order[index] === "L" ? (left[digit] ?? "") : mirrored(digit),
      ),
    "01010",
    ...digits.slice(7).map(right),
    "101",
  ].join("");
}

it("reads the barcode of a book from the camera", async () => {
  const canvas = document.createElement("canvas");
  canvas.width = 640;
  canvas.height = 480;
  const context = canvas.getContext("2d");
  if (context === null) throw new Error("No canvas.");
  const draw = () => {
    context.fillStyle = "#f4f1ea";
    context.fillRect(0, 0, 640, 480);
    context.fillStyle = "#111";
    Array.from(stripes("9789750726439")).forEach((bit, index) => {
      if (bit === "1") context.fillRect(130 + index * 4, 120, 4, 220);
    });
  };
  draw();
  const redraw = setInterval(draw, 50);
  vi.spyOn(navigator.mediaDevices, "getUserMedia").mockResolvedValue(
    canvas.captureStream(20),
  );
  const preview = document.createElement("video");
  preview.muted = true;
  document.body.append(preview);
  const onDetected = vi.fn();
  const result = await createIsbnCameraScanner({
    isNativeAndroid: () => false,
  }).start({ preview, onDetected });
  try {
    expect(result.kind).toBe("started");
    await expect
      .poll(() => onDetected.mock.calls[0], { timeout: 10_000 })
      .toEqual(["9789750726439"]);
  } finally {
    clearInterval(redraw);
    if (result.kind === "started") result.stop();
    preview.remove();
  }
});
