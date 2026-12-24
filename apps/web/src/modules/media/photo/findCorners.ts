import {
  aspectOf,
  framedCorners,
  isConvex,
  openPhoto,
  straighten,
  toJpeg,
  type BookSide,
  type Corners,
  type Photo,
  type Point,
} from "./corners";
import {
  correctLight,
  daylight,
  lightOf,
  spineLight,
  type Light,
} from "./light";

export interface CornerPhoto {
  readonly side: BookSide;
  readonly photo: Photo;
  readonly corners: Corners;
  /** Found in the photo or set by the reader, not just the camera's frame. */
  readonly onBook: boolean;
  readonly light: Light;
  /** Whether the reader wants the lamp's colour and the shade taken out. */
  readonly corrected: boolean;
}

// The next photo is taken in the same light, so the last choice stands.
let lastCorrected = true;

// The light on the last cover, for the spine photographed right after it.
const SAME_LIGHT_MS = 5 * 60 * 1000;
let lastCover: Readonly<{ light: Light | null; at: number }> | null = null;

function lightOn(photo: Photo, side: BookSide): Light {
  const own = lightOf(photo.canvas);
  const now = Date.now();
  if (side === "front") {
    lastCover = { light: own, at: now };
    return own ?? daylight;
  }
  const recent = lastCover !== null && now - lastCover.at <= SAME_LIGHT_MS;
  return spineLight(own, recent ? (lastCover?.light ?? null) : null);
}

export function chooseLook(
  marked: CornerPhoto,
  corrected: boolean,
): CornerPhoto {
  lastCorrected = corrected;
  return { ...marked, corrected };
}

/** Opens a photo with the book's corners already marked. */
export async function markCorners(
  source: Blob | HTMLVideoElement,
  side: BookSide,
): Promise<CornerPhoto> {
  const photo = await openPhoto(source);
  return {
    side,
    photo,
    ...findCorners(photo, side),
    light: lightOn(photo, side),
    corrected: lastCorrected,
  };
}

/** The picture to keep, and the same one as it was taken. */
export interface FlatPhoto {
  readonly picture: Blob;
  readonly original: Blob;
}

export function flatPhoto(marked: CornerPhoto): FlatPhoto {
  const { photo, corners, side, onBook, light, corrected } = marked;
  const flat = straighten(photo, corners, side, onBook);
  const original = toJpeg(flat);
  return {
    original,
    picture: corrected ? toJpeg(correctLight(flat, light)) : original,
  };
}

/** Both small pictures to choose from. */
export function previewPhoto(
  { photo, corners, side, onBook, light }: Omit<CornerPhoto, "corrected">,
  tall: number,
) {
  const original = straighten(photo, corners, side, onBook, tall);
  return { original, corrected: correctLight(original, light) };
}

// Finds the book by its edges: every edge pixel votes for the straight lines
// it may lie on, and the two upright and two level lines whose sides are best
// covered by edges make the outline.
const SIZE = 240;
const DETAIL = 3;
const SLACK = 6;
const ANGLES = 90;
const LINES = 10;
const FAINT = 10;
const CLEAR = 40;

interface Line {
  readonly cos: number;
  readonly sin: number;
  readonly angle: number;
  readonly distance: number;
}

interface Edges {
  readonly width: number;
  readonly height: number;
  readonly x: Float32Array;
  readonly y: Float32Array;
  readonly strength: Float32Array;
}

/** The book's corners, or where the frame was when no book stands out. */
export function findCorners(
  photo: Photo,
  side: BookSide,
): Pick<CornerPhoto, "corners" | "onBook"> {
  const { canvas } = photo;
  const small = edgesAt(canvas, SIZE);
  const found = side === "front" ? coverIn(small) : spineIn(small);
  if (found === null || !isConvex(found))
    return { corners: framedCorners(photo, side), onBook: false };
  // Found on a small copy, a corner is a few photo pixels off, and a strip of
  // the table would show beside the book.
  const large = edgesAt(canvas, SIZE * DETAIL);
  const exact = settle(large, rescale(found, small, large));
  return { corners: rescale(exact, large, canvas), onBook: true };
}

type Size = Readonly<{ width: number; height: number }>;

function rescale(corners: Corners, from: Size, to: Size): Corners {
  return mapCorners(corners, ({ x, y }) => ({
    x: clamp(((x + 0.5) / from.width) * to.width - 0.5, to.width),
    y: clamp(((y + 0.5) / from.height) * to.height - 0.5, to.height),
  }));
}

function mapCorners(
  [tl, tr, br, bl]: Corners,
  change: (corner: Point, index: number) => Point,
): Corners {
  return [change(tl, 0), change(tr, 1), change(br, 2), change(bl, 3)];
}

// Moves the ends of each side a little in and out, keeps the position the edge
// follows best, and puts the corners where the settled sides meet.
function settle(edges: Edges, corners: Corners): Corners {
  const at = (index: number) => corners[(index % 4) as 0 | 1 | 2 | 3];
  const sides = [0, 1, 2, 3].map((index) => {
    const from = at(index);
    const to = at(index + 1);
    const length = Math.hypot(to.x - from.x, to.y - from.y);
    const nx = (from.y - to.y) / length;
    const ny = (to.x - from.x) / length;
    const moved = ({ x, y }: Point, by: number) => ({
      x: x + nx * by,
      y: y + ny * by,
    });
    let best: readonly [Point, Point] = [from, to];
    let highest = 0;
    for (let start = -SLACK; start <= SLACK; start++)
      for (let end = -SLACK; end <= SLACK; end++) {
        const a = moved(from, start);
        const b = moved(to, end);
        const score = coverage(edges, a, b, 1);
        if (score > highest) {
          highest = score;
          best = [a, b];
        }
      }
    return lineThrough(...best);
  });
  const settled = mapCorners(corners, (corner, index) => {
    const before = sides[(index + 3) % 4];
    const after = sides[index];
    if (before === undefined || after === undefined) return corner;
    const point = cross(before, after);
    const far = Math.hypot(point.x - corner.x, point.y - corner.y);
    return far <= SLACK * 2 ? point : corner;
  });
  return isConvex(settled) ? settled : corners;
}

function lineThrough(from: Point, to: Point) {
  const length = Math.hypot(to.x - from.x, to.y - from.y);
  const cos = (from.y - to.y) / length;
  const sin = (to.x - from.x) / length;
  return { cos, sin, distance: from.x * cos + from.y * sin };
}

function clamp(value: number, maximum: number): number {
  return Math.min(maximum, Math.max(0, value));
}

function edgesAt(source: HTMLCanvasElement, longest: number): Edges {
  const scale = longest / Math.max(source.width, source.height);
  const width = Math.max(8, Math.round(source.width * scale));
  const height = Math.max(8, Math.round(source.height * scale));
  const canvas = document.createElement("canvas");
  canvas.width = width;
  canvas.height = height;
  const context = canvas.getContext("2d", { willReadFrequently: true });
  const x = new Float32Array(width * height);
  const y = new Float32Array(width * height);
  const strength = new Float32Array(width * height);
  if (context === null) return { width, height, x, y, strength };
  context.imageSmoothingQuality = "high";
  context.drawImage(source, 0, 0, width, height);
  const { data } = context.getImageData(0, 0, width, height);
  const raw = new Float32Array(width * height);
  for (let row = 1; row < height - 1; row++)
    for (let column = 1; column < width - 1; column++) {
      const index = row * width + column;
      for (let channel = 0; channel < 3; channel++) {
        const value = (offset: number) =>
          data[(index + offset) * 4 + channel] ?? 0;
        const dx = value(1) - value(-1);
        const dy = value(width) - value(-width);
        const size = Math.hypot(dx, dy);
        if (size > (raw[index] ?? 0)) {
          raw[index] = size;
          x[index] = dx / size;
          y[index] = dy / size;
        }
      }
    }
  // Keep the crest of each edge, so a soft edge is one line and not a band.
  for (let index = width; index < raw.length - width; index++) {
    const step = Math.abs(x[index] ?? 0) > Math.abs(y[index] ?? 0) ? 1 : width;
    const size = raw[index] ?? 0;
    if (
      size >= FAINT &&
      size >= (raw[index - step] ?? 0) &&
      size > (raw[index + step] ?? 0)
    )
      strength[index] = Math.min(size, CLEAR);
  }
  return { width, height, x, y, strength };
}

// Angles run from -45° to 135° so that neither upright lines (around 0°) nor
// level ones (around 90°) are cut in two.
function angleAt(index: number): number {
  return (index / ANGLES) * Math.PI - Math.PI / 4;
}

function strongestLines(edges: Edges): [Line[], Line[]] {
  const { width, height } = edges;
  const reach = Math.ceil(Math.hypot(width, height));
  const distances = reach * 2 + 1;
  const votes = new Float32Array(ANGLES * distances);
  const cos = Array.from({ length: ANGLES }, (_, i) => Math.cos(angleAt(i)));
  const sin = Array.from({ length: ANGLES }, (_, i) => Math.sin(angleAt(i)));
  edges.strength.forEach((size, index) => {
    if (size === 0) return;
    const angle = Math.atan2(edges.y[index] ?? 0, edges.x[index] ?? 0);
    const turns = (angle + Math.PI / 4) / Math.PI;
    const centre = Math.floor((turns - Math.floor(turns)) * ANGLES);
    const column = index % width;
    const row = Math.floor(index / width);
    for (let near = centre - 3; near <= centre + 3; near++) {
      const bin = (near + ANGLES) % ANGLES;
      const distance = Math.round(
        column * (cos[bin] ?? 0) + row * (sin[bin] ?? 0),
      );
      const slot = bin * distances + distance + reach;
      votes[slot] = (votes[slot] ?? 0) + size;
    }
  });
  const pick = (first: number): Line[] => {
    const lines: Line[] = [];
    const start = first * distances;
    const group = votes.subarray(start, start + (ANGLES / 2) * distances);
    while (lines.length < LINES) {
      let best = 0;
      let slot = -1;
      group.forEach((value, index) => {
        if (value > best) {
          best = value;
          slot = index;
        }
      });
      if (slot < 0) break;
      const angle = first + Math.floor(slot / distances);
      const place = slot % distances;
      lines.push({
        cos: cos[angle] ?? 0,
        sin: sin[angle] ?? 0,
        angle,
        distance: place - reach,
      });
      // The same edge also collects votes at neighbouring angles and places.
      for (let a = angle - 4; a <= angle + 4; a++)
        if (a >= first && a < first + ANGLES / 2)
          group.fill(
            0,
            (a - first) * distances + Math.max(0, place - 4),
            (a - first) * distances + Math.min(distances, place + 5),
          );
    }
    return lines;
  };
  return [pick(0), pick(ANGLES / 2)];
}

type Straight = Pick<Line, "cos" | "sin" | "distance">;

function cross(a: Straight, b: Straight): Point {
  const divisor = a.cos * b.sin - b.cos * a.sin;
  return {
    x: (a.distance * b.sin - b.distance * a.sin) / divisor,
    y: (b.distance * a.cos - a.distance * b.cos) / divisor,
  };
}

// How much of a side has an edge running along it, from 0 to 1.
function coverage(edges: Edges, from: Point, to: Point, reach = 2): number {
  const length = Math.hypot(to.x - from.x, to.y - from.y);
  const nx = (from.y - to.y) / length;
  const ny = (to.x - from.x) / length;
  const steps = Math.max(8, Math.round(length / 3));
  let total = 0;
  for (let step = 0; step < steps; step++) {
    const along = (step + 0.5) / steps;
    total += edgeNear(
      edges,
      from.x + (to.x - from.x) * along,
      from.y + (to.y - from.y) * along,
      nx,
      ny,
      reach,
    );
  }
  return total / steps;
}

// The clearest edge across the given direction, within a few pixels.
function edgeNear(
  edges: Edges,
  x: number,
  y: number,
  nx: number,
  ny: number,
  reach: number,
): number {
  let best = 0;
  for (let off = -reach; off <= reach; off++) {
    const column = Math.round(x + nx * off);
    const row = Math.round(y + ny * off);
    if (column < 0 || row < 0 || column >= edges.width || row >= edges.height)
      continue;
    const index = row * edges.width + column;
    const aligned = Math.abs(
      (edges.x[index] ?? 0) * nx + (edges.y[index] ?? 0) * ny,
    );
    if (aligned > 0.85) best = Math.max(best, edges.strength[index] ?? 0);
  }
  return best / CLEAR;
}

// Opposite sides stay nearly parallel unless the photo is taken very askew.
const PARALLEL = Math.round((14 / 180) * ANGLES);

// Ends of a spine are too short to win votes. Its long sides are clear, so the
// ends are where edges along both sides begin and stop.
function spineIn(edges: Edges): Corners | null {
  const { width, height } = edges;
  const [upright] = strongestLines(edges);
  let best: Corners | null = null;
  let highest = 0;
  for (const left of upright)
    for (const right of upright) {
      const xAt = (line: Line, y: number) =>
        (line.distance - y * line.sin) / line.cos;
      const wide = (xAt(right, height / 2) - xAt(left, height / 2)) * left.cos;
      if (
        wide < height * 0.02 ||
        wide > height * 0.35 ||
        Math.abs(left.angle - right.angle) > PARALLEL / 2
      )
        continue;
      const point = (line: Line, y: number) => ({ x: xAt(line, y), y });
      // The end is square to the sides, give or take the camera's angle.
      const lean = (left.sin / left.cos) * wide;
      const sides = [0];
      const ends: Readonly<{ y: number; to: number; edge: number }>[] = [];
      for (let y = 0; y < height; y++) {
        const along =
          edgeNear(edges, xAt(left, y), y, left.cos, left.sin, 1) +
          edgeNear(edges, xAt(right, y), y, right.cos, right.sin, 1);
        sides.push((sides[y] ?? 0) + along / 2 - 0.45);
        let end = { y, to: y, edge: 0 };
        for (let skew = -2; skew <= 2; skew++) {
          const to = y + lean + (skew * wide) / 20;
          if (to < 0 || to >= height) continue;
          const edge = coverage(edges, point(left, y), point(right, to));
          if (edge > end.edge) end = { y, to, edge };
        }
        if (end.edge > 0.35) ends.push(end);
      }
      for (const top of ends)
        for (const bottom of ends) {
          const tall = bottom.y - top.y;
          if (tall < height * 0.35 || wide > tall * 0.4) continue;
          const inside = (sides[bottom.y] ?? 0) - (sides[top.y] ?? 0);
          const middle =
            (xAt(left, height / 2) + xAt(right, height / 2)) / 2 / width;
          const score =
            (inside + (top.edge + bottom.edge) * height * 0.08) *
            (1 - Math.abs(middle - 0.5));
          if (score > highest) {
            highest = score;
            best = [
              point(left, top.y),
              point(right, top.to),
              point(right, bottom.to),
              point(left, bottom.y),
            ];
          }
        }
    }
  return best;
}

function coverIn(edges: Edges): Corners | null {
  const { width, height } = edges;
  const [upright, level] = strongestLines(edges);
  const middle = { x: width / 2, y: height / 2 };
  // The lines cross on the picture, or just beyond a book that is cut off.
  const inside = ({ x, y }: Point) =>
    x > -width * 0.04 &&
    x < width * 1.04 &&
    y > -height * 0.04 &&
    y < height * 1.04;
  const known = new Map<string, number>();
  const covered = (key: string, from: Point, to: Point) => {
    const existing = known.get(key);
    if (existing !== undefined) return existing;
    const value = coverage(edges, from, to);
    known.set(key, value);
    return value;
  };
  let best: Corners | null = null;
  let highest = 0;
  upright.forEach((left, l) => {
    upright.forEach((right, r) => {
      if (l === r || Math.abs(left.angle - right.angle) > PARALLEL) return;
      level.forEach((top, t) => {
        const tl = cross(left, top);
        const tr = cross(right, top);
        if (tr.x <= tl.x || !inside(tl) || !inside(tr)) return;
        level.forEach((bottom, b) => {
          if (t === b || Math.abs(top.angle - bottom.angle) > PARALLEL) return;
          const corners: Corners = [
            tl,
            tr,
            cross(right, bottom),
            cross(left, bottom),
          ];
          if (!corners.every(inside) || !isConvex(corners)) return;
          const aspect = aspectOf(corners);
          const area = areaOf(corners) / (width * height);
          if (aspect < 0.45 || aspect > 1.2 || area < 0.1) return;
          const tall = (corners[3].y - tl.y + corners[2].y - tr.y) / 2 / height;
          if (tall < 0.35) return;
          const [, , br, bl] = corners;
          const sides = [
            covered(`t${[t, l, r].join()}`, tl, tr),
            covered(`r${[r, t, b].join()}`, tr, br),
            covered(`b${[b, l, r].join()}`, bl, br),
            covered(`l${[l, t, b].join()}`, tl, bl),
          ];
          const weakest = Math.min(...sides);
          if (weakest < 0.25) return;
          const mean = sides.reduce((sum, value) => sum + value, 0) / 4;
          const away = Math.hypot(
            corners.reduce((sum, { x }) => sum + x, 0) / 4 - middle.x,
            corners.reduce((sum, { y }) => sum + y, 0) / 4 - middle.y,
          );
          // Pictures on a cover have outlines too; the book is the larger one,
          // and readers put it in the middle.
          const score =
            (mean * 2 + weakest) *
            (0.5 + tall / 2) *
            (0.5 + Math.sqrt(area) / 2) *
            (1 - away / Math.hypot(width, height));
          if (score > highest) {
            highest = score;
            best = corners;
          }
        });
      });
    });
  });
  return best;
}

function areaOf(corners: Corners): number {
  let sum = 0;
  corners.forEach((corner, index) => {
    const next = corners[((index + 1) % 4) as 0 | 1 | 2 | 3];
    sum += corner.x * next.y - next.x * corner.y;
  });
  return Math.abs(sum) / 2;
}
