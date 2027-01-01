export interface EncodedPicture {
  readonly blob: Blob;
  readonly width: number;
  readonly height: number;
}

const LONGEST_SIDE = 1600;
const MAXIMUM_BYTES = 1024 * 1024;

/**
 * A photo as the server would keep it: upright, at most 1600 pixels on its
 * longer side, a JPEG below 1 MB, and without the place it was taken at.
 */
export async function encodePicture(
  input: Blob,
): Promise<EncodedPicture | null> {
  const source = await createImageBitmap(input).catch(() => null);
  if (source === null) return null;
  const factor = Math.min(
    1,
    LONGEST_SIDE / Math.max(source.width, source.height),
  );
  const width = Math.max(1, Math.round(source.width * factor));
  const height = Math.max(1, Math.round(source.height * factor));
  const canvas = new OffscreenCanvas(width, height);
  const context = canvas.getContext("2d");
  if (context === null) return null;
  context.fillStyle = "#fff";
  context.fillRect(0, 0, width, height);
  context.drawImage(source, 0, 0, width, height);
  source.close();
  for (const quality of [0.85, 0.7, 0.55]) {
    const blob = await canvas.convertToBlob({ type: "image/jpeg", quality });
    if (blob.size <= MAXIMUM_BYTES) return { blob, width, height };
  }
  return null;
}
