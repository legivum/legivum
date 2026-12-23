// The four corners of a book in a photo, and the flat picture inside them. A
// photo is never taken quite straight, so the corners need not form a
// rectangle: the picture is straightened when it is drawn.
export type Point = Readonly<{ x: number; y: number }>;

/** Top left, top right, bottom right, bottom left, in photo pixels. */
export type Corners = readonly [Point, Point, Point, Point];

/** Which side of the book a photo shows. */
export type BookSide = "front" | "spine";

export type Photo = Readonly<{
  canvas: HTMLCanvasElement;
  url: string;
}>;

const LONGEST_EDGE = 2_400;
const HEIGHT = 1_500;
const COVER_WIDTH = 1_000;
// Books this close to the cover's 2:3 fill it; others keep their own shape.
const COVER_TOLERANCE = 0.15;

function draw(
  source: CanvasImageSource,
  width: number,
  height: number,
  quarterTurn = false,
): Promise<Photo> {
  const scale = Math.min(1, LONGEST_EDGE / Math.max(width, height));
  const across = Math.round(width * scale);
  const down = Math.round(height * scale);
  const canvas = document.createElement("canvas");
  canvas.width = quarterTurn ? down : across;
  canvas.height = quarterTurn ? across : down;
  const context = contextOf(canvas);
  context.imageSmoothingQuality = "high";
  if (quarterTurn) {
    context.translate(down, 0);
    context.rotate(Math.PI / 2);
  }
  context.drawImage(source, 0, 0, across, down);
  return toJpeg(canvas).then((blob) => ({
    canvas,
    url: URL.createObjectURL(blob),
  }));
}

function contextOf(canvas: HTMLCanvasElement): CanvasRenderingContext2D {
  const context = canvas.getContext("2d", {
    alpha: false,
    willReadFrequently: true,
  });
  if (context === null) throw new Error("No canvas.");
  return context;
}

function toJpeg(canvas: HTMLCanvasElement): Promise<Blob> {
  return new Promise((resolve, reject) => {
    canvas.toBlob(
      (blob) => {
        if (blob === null) reject(new Error("The photo could not be drawn."));
        else resolve(blob);
      },
      "image/jpeg",
      0.9,
    );
  });
}

export async function openPhoto(
  source: Blob | HTMLVideoElement,
): Promise<Photo> {
  if (source instanceof HTMLVideoElement)
    return draw(source, source.videoWidth, source.videoHeight);
  const bitmap = await createImageBitmap(source);
  try {
    return await draw(bitmap, bitmap.width, bitmap.height);
  } finally {
    bitmap.close();
  }
}

export function turnPhoto({ canvas }: Photo): Promise<Photo> {
  return draw(canvas, canvas.width, canvas.height, true);
}

export function wholePhoto({ canvas }: Photo): Corners {
  const { width, height } = canvas;
  return [
    { x: 0, y: 0 },
    { x: width, y: 0 },
    { x: width, y: height },
    { x: 0, y: height },
  ];
}

/** Where the camera's frame asks the reader to hold the book. */
export function framedCorners({ canvas }: Photo, side: BookSide): Corners {
  const { width, height } = canvas;
  const aspect = side === "front" ? 2 / 3 : 1 / 6;
  const tall = Math.min(height * 0.88, (width * 0.94) / aspect);
  const left = (width - tall * aspect) / 2;
  const top = (height - tall) / 2;
  return [
    { x: left, y: top },
    { x: width - left, y: top },
    { x: width - left, y: height - top },
    { x: left, y: height - top },
  ];
}

/** Corners must go round the picture without crossing or folding inwards. */
export function isConvex(corners: Corners): boolean {
  return corners.every((corner, index) => {
    const next = at(corners, index + 1);
    const after = at(corners, index + 2);
    return (
      (next.x - corner.x) * (after.y - next.y) -
        (next.y - corner.y) * (after.x - next.x) >
      0
    );
  });
}

function at(corners: Corners, index: number): Point {
  return corners[(index % 4) as 0 | 1 | 2 | 3];
}

/** Width over height of the straightened picture. */
export function aspectOf([tl, tr, br, bl]: Corners): number {
  const length = (a: Point, b: Point) => Math.hypot(a.x - b.x, a.y - b.y);
  return (
    (length(tl, tr) + length(bl, br)) /
    Math.max(1, length(tl, bl) + length(tr, br))
  );
}

/** Maps the unit square onto the corners as a camera would see it. */
export function perspective([p0, p1, p2, p3]: Corners) {
  const dx1 = p1.x - p2.x;
  const dx2 = p3.x - p2.x;
  const dy1 = p1.y - p2.y;
  const dy2 = p3.y - p2.y;
  const sx = p0.x - p1.x + p2.x - p3.x;
  const sy = p0.y - p1.y + p2.y - p3.y;
  const divisor = dx1 * dy2 - dx2 * dy1;
  const g = (sx * dy2 - dx2 * sy) / divisor;
  const h = (dx1 * sy - sx * dy1) / divisor;
  const a = p1.x - p0.x + g * p1.x;
  const b = p3.x - p0.x + h * p3.x;
  const d = p1.y - p0.y + g * p1.y;
  const e = p3.y - p0.y + h * p3.y;
  return (u: number, v: number): Point => {
    const w = g * u + h * v + 1;
    return { x: (a * u + b * v + p0.x) / w, y: (d * u + e * v + p0.y) / w };
  };
}

/** Draws what lies inside the corners as a flat, upright picture. */
export function straighten(
  photo: Photo,
  marked: Corners,
  side: BookSide,
): Promise<Blob> {
  // A spine photographed lying down is stood up, so its title reads downwards.
  const [tl, tr, br, bl] = marked;
  const corners: Corners =
    side === "spine" && aspectOf(marked) > 1 ? [bl, tl, tr, br] : marked;
  const aspect = aspectOf(corners);
  const cover = COVER_WIDTH / HEIGHT;
  const fills =
    side === "front" && Math.abs(aspect / cover - 1) <= COVER_TOLERANCE;
  // Stay within the cover's box; a spine is never wider than tall by now.
  const scale = Math.min(
    1,
    (side === "front" ? COVER_WIDTH : HEIGHT) / (HEIGHT * aspect),
  );
  const flat = fills
    ? warp(photo.canvas, corners, COVER_WIDTH, HEIGHT)
    : warp(
        photo.canvas,
        corners,
        Math.max(1, Math.round(HEIGHT * aspect * scale)),
        Math.max(1, Math.round(HEIGHT * scale)),
      );
  if (side === "spine" || fills) return toJpeg(flat);
  const canvas = document.createElement("canvas");
  canvas.width = COVER_WIDTH;
  canvas.height = HEIGHT;
  const context = contextOf(canvas);
  // Its own average colour fills what the book leaves free.
  context.drawImage(flat, 0, 0, 1, 1);
  const [red, green, blue] = context.getImageData(0, 0, 1, 1).data;
  context.fillStyle = `rgb(${String(red)} ${String(green)} ${String(blue)})`;
  context.fillRect(0, 0, COVER_WIDTH, HEIGHT);
  context.drawImage(
    flat,
    (COVER_WIDTH - flat.width) / 2,
    (HEIGHT - flat.height) / 2,
  );
  return toJpeg(canvas);
}

function warp(
  source: HTMLCanvasElement,
  corners: Corners,
  width: number,
  height: number,
): HTMLCanvasElement {
  const canvas = document.createElement("canvas");
  canvas.width = width;
  canvas.height = height;
  const target = contextOf(canvas);
  const output = target.createImageData(width, height);
  const input = contextOf(source).getImageData(
    0,
    0,
    source.width,
    source.height,
  );
  const from = input.data;
  const to = output.data;
  const map = perspective(corners);
  const maxX = source.width - 1.001;
  const maxY = source.height - 1.001;
  for (let row = 0, index = 0; row < height; row++) {
    for (let column = 0; column < width; column++, index += 4) {
      const point = map((column + 0.5) / width, (row + 0.5) / height);
      const x = Math.min(maxX, Math.max(0, point.x - 0.5));
      const y = Math.min(maxY, Math.max(0, point.y - 0.5));
      const left = Math.floor(x);
      const top = Math.floor(y);
      const fx = x - left;
      const fy = y - top;
      const start = (top * source.width + left) * 4;
      const below = start + source.width * 4;
      for (let channel = 0; channel < 3; channel++) {
        to[index + channel] =
          ((from[start + channel] ?? 0) * (1 - fx) +
            (from[start + 4 + channel] ?? 0) * fx) *
            (1 - fy) +
          ((from[below + channel] ?? 0) * (1 - fx) +
            (from[below + 4 + channel] ?? 0) * fx) *
            fy;
      }
      to[index + 3] = 255;
    }
  }
  target.putImageData(output, 0, 0);
  return canvas;
}
