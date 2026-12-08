import { expect, it } from "vitest";

import { clampCrop, initialCrop, loadCropImage, renderCrop } from "./coverCrop";

// A wide photo: left half red, right half blue.
async function splitPhoto(): Promise<Blob> {
  const canvas = new OffscreenCanvas(200, 100);
  const context = canvas.getContext("2d");
  if (context === null) throw new Error("No canvas.");
  context.fillStyle = "#ff0000";
  context.fillRect(0, 0, 100, 100);
  context.fillStyle = "#0000ff";
  context.fillRect(100, 0, 100, 100);
  return canvas.convertToBlob({ type: "image/png" });
}

async function pixel(blob: Blob, x: number, y: number) {
  const bitmap = await createImageBitmap(blob);
  const canvas = new OffscreenCanvas(bitmap.width, bitmap.height);
  const context = canvas.getContext("2d");
  if (context === null) throw new Error("No canvas.");
  context.drawImage(bitmap, 0, 0);
  const [red = 0, , blue = 0] = context.getImageData(x, y, 1, 1).data;
  return { width: bitmap.width, height: bitmap.height, red, blue };
}

it("draws the same 2:3 frame the preview shows", async () => {
  const image = await loadCropImage(await splitPhoto());
  if (image === null) throw new Error("The photo did not load.");

  // Filling the frame and sliding fully right shows the photo's left (red) edge.
  const left = clampCrop(image, { ...initialCrop, x: 10 });
  expect(left.x).toBeGreaterThan(0);
  const shifted = await pixel(await renderCrop(image, left), 500, 750);
  expect(shifted).toMatchObject({ width: 1000, height: 1500 });
  expect(shifted.red).toBeGreaterThan(200);
  expect(shifted.blue).toBeLessThan(60);

  // Fitting the whole photo leaves bands filled with its average colour.
  const fitted = clampCrop(image, { ...initialCrop, fit: true });
  expect(fitted.y).toBe(0);
  const band = await pixel(await renderCrop(image, fitted), 500, 20);
  expect(band.red).toBeGreaterThan(90);
  expect(band.blue).toBeGreaterThan(90);

  // A quarter turn keeps the frame covered.
  const turned = clampCrop(image, { ...initialCrop, rotation: 90 });
  const corner = await pixel(await renderCrop(image, turned), 5, 5);
  expect(corner.red + corner.blue).toBeGreaterThan(200);
});
