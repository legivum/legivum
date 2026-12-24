import { expect, it } from "vitest";

import { canvasToJpeg } from "./canvasJpeg";

it("encodes a canvas at once", async () => {
  const canvas = document.createElement("canvas");
  canvas.width = 30;
  canvas.height = 20;
  canvas.getContext("2d")?.fillRect(0, 0, 30, 20);
  const photo = canvasToJpeg(canvas, 0.9);
  expect(photo.type).toBe("image/jpeg");
  const drawn = await createImageBitmap(photo);
  expect([drawn.width, drawn.height]).toEqual([30, 20]);
});

it("reports a canvas that cannot be drawn", () => {
  const empty = document.createElement("canvas");
  empty.width = 0;
  expect(() => canvasToJpeg(empty, 0.9)).toThrow("could not be drawn");
});
