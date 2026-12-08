// Crops a photo to the 2:3 cover shape on the device. Positions are measured
// in frame widths from the frame centre, so the preview (CSS) and the saved
// image (canvas) share one geometry.
export type Crop = Readonly<{
  rotation: 0 | 90 | 180 | 270;
  fit: boolean;
  zoom: number;
  x: number;
  y: number;
}>;

export type CropImage = Readonly<{
  bitmap: CanvasImageSource;
  width: number;
  height: number;
  url: string;
  background: string;
}>;

export const initialCrop: Crop = {
  rotation: 0,
  fit: false,
  zoom: 1,
  x: 0,
  y: 0,
};

const aspect = 1.5;
const outputWidth = 1000;
export const maximumZoom = 4;

export function geometry(image: CropImage, crop: Crop) {
  const turned = crop.rotation % 180 !== 0;
  const width = turned ? image.height : image.width;
  const height = turned ? image.width : image.height;
  const base = crop.fit
    ? Math.min(1 / width, aspect / height)
    : Math.max(1 / width, aspect / height);
  const scale = base * crop.zoom;
  return {
    scale,
    maxX: Math.abs(width * scale - 1) / 2,
    maxY: Math.abs(height * scale - aspect) / 2,
  };
}

function clamp(value: number, limit: number): number {
  return Math.min(limit, Math.max(-limit, value));
}

export function clampCrop(image: CropImage, crop: Crop): Crop {
  const zoom = Math.min(maximumZoom, Math.max(1, crop.zoom));
  const { maxX, maxY } = geometry(image, { ...crop, zoom });
  return { ...crop, zoom, x: clamp(crop.x, maxX), y: clamp(crop.y, maxY) };
}

export async function loadCropImage(file: Blob): Promise<CropImage | null> {
  try {
    const bitmap = await createImageBitmap(file);
    let background = "#ffffff";
    const probe = document.createElement("canvas");
    probe.width = 1;
    probe.height = 1;
    const context = probe.getContext("2d", { willReadFrequently: true });
    if (context !== null) {
      context.drawImage(bitmap, 0, 0, 1, 1);
      const [red, green, blue] = context.getImageData(0, 0, 1, 1).data;
      background = `rgb(${String(red)} ${String(green)} ${String(blue)})`;
    }
    return {
      bitmap,
      width: bitmap.width,
      height: bitmap.height,
      url: URL.createObjectURL(file),
      background,
    };
  } catch {
    return null;
  }
}

export function renderCrop(image: CropImage, crop: Crop): Promise<Blob> {
  const canvas = document.createElement("canvas");
  canvas.width = outputWidth;
  canvas.height = outputWidth * aspect;
  const context = canvas.getContext("2d");
  if (context === null) return Promise.reject(new Error("No canvas."));
  context.fillStyle = image.background;
  context.fillRect(0, 0, canvas.width, canvas.height);
  const { scale } = geometry(image, crop);
  context.translate(
    outputWidth * (0.5 + crop.x),
    outputWidth * (aspect / 2 + crop.y),
  );
  context.rotate((crop.rotation * Math.PI) / 180);
  const width = image.width * scale * outputWidth;
  const height = image.height * scale * outputWidth;
  context.imageSmoothingQuality = "high";
  context.drawImage(image.bitmap, -width / 2, -height / 2, width, height);
  return new Promise((resolve, reject) => {
    canvas.toBlob(
      (blob) => {
        if (blob === null) reject(new Error("The cover could not be drawn."));
        else resolve(blob);
      },
      "image/jpeg",
      0.9,
    );
  });
}
