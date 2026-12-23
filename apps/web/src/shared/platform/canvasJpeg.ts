/**
 * The canvas as a JPEG. Browsers postpone `toBlob` until they are idle, which
 * on a phone with its camera running takes 4 to 12 seconds. Encoding at once
 * takes less than a tenth of a second.
 */
export function canvasToJpeg(canvas: HTMLCanvasElement, quality: number): Blob {
  const [head, encoded] = canvas.toDataURL("image/jpeg", quality).split(",");
  if (head !== "data:image/jpeg;base64" || !encoded)
    throw new Error("The photo could not be drawn.");
  const bytes = Uint8Array.from(atob(encoded), (byte) => byte.charCodeAt(0));
  return new Blob([bytes], { type: "image/jpeg" });
}
