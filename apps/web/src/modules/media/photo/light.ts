// Takes the colour of a lamp and part of the shade out of a photographed book.
// The aim is the book as it looks in daylight, not a prettier picture, so each
// step holds back when it is not sure.

/** How far each step goes, from 0 to 1. Chosen on real covers in lamplight. */
const COLOUR = 0.8;
const SHADE = 0.5;
const VIVID = 1.12;
const BRIGHTEST = 0.8;
const MOST_BRIGHTENING = 1.45;

/** Red and blue of the light against its green; 1 and 1 for daylight. */
export type Light = Readonly<{ red: number; blue: number }>;

export const daylight: Light = { red: 1, blue: 1 };

const linear = Float32Array.from({ length: 256 }, (_, value) => {
  const part = value / 255;
  return part <= 0.04045 ? part / 12.92 : ((part + 0.055) / 1.055) ** 2.4;
});
const STEPS = 4_096;
const encoded = Uint8ClampedArray.from({ length: STEPS + 1 }, (_, step) => {
  const part = step / STEPS;
  return Math.round(
    255 *
      (part <= 0.0031308 ? part * 12.92 : 1.055 * part ** (1 / 2.4) - 0.055),
  );
});

function brightness(red: number, green: number, blue: number): number {
  return 0.2126 * red + 0.7152 * green + 0.0722 * blue;
}

function pixelsOf(source: HTMLCanvasElement, width: number, height: number) {
  const canvas = document.createElement("canvas");
  canvas.width = width;
  canvas.height = height;
  const context = canvas.getContext("2d", {
    alpha: false,
    willReadFrequently: true,
  });
  if (context === null) throw new Error("No canvas.");
  context.imageSmoothingQuality = "high";
  context.drawImage(source, 0, 0, width, height);
  return { canvas, context, image: context.getImageData(0, 0, width, height) };
}

function quantile(values: readonly number[], part: number): number {
  const sorted = [...values].sort((a, b) => a - b);
  return sorted[Math.floor((sorted.length - 1) * part)] ?? 0;
}

/**
 * The colour of the light, from the most neutral of the bright spots anywhere
 * in the photo: paper, a white cable, white letters. The book's own colours
 * cannot tell, because an orange cover looks like a white one in lamplight.
 * Nothing when no spot is neutral enough to tell.
 */
export function lightOf(photo: HTMLCanvasElement): Light | null {
  const { data } = pixelsOf(photo, 225, 300).image;
  const spots: { red: number; blue: number; bright: number }[] = [];
  for (let index = 0; index < data.length; index += 4) {
    const [r = 0, g = 0, b = 0] = data.subarray(index, index + 3);
    const green = linear[g] ?? 0;
    spots.push({
      // Clipped spots have lost their colour.
      bright:
        Math.max(r, g, b) > 251
          ? 0
          : brightness(linear[r] ?? 0, green, linear[b] ?? 0),
      red: (linear[r] ?? 0) / Math.max(green, 0.001),
      blue: (linear[b] ?? 0) / Math.max(green, 0.001),
    });
  }
  const bright = Math.max(
    0.12,
    quantile(
      spots.map((spot) => spot.bright),
      0.6,
    ),
  );
  const lamplit = spots.filter(
    (spot) =>
      spot.bright >= bright &&
      spot.red >= 0.95 &&
      spot.red < 1.9 &&
      spot.blue > 0.25 &&
      spot.blue <= 1.08,
  );
  if (lamplit.length < 200) return null;
  const limit = quantile(
    lamplit.map(({ red, blue }) => red - blue),
    0.15,
  );
  const neutral = lamplit.filter(({ red, blue }) => red - blue <= limit);
  const red = quantile(
    neutral.map((spot) => spot.red),
    0.5,
  );
  const blue = quantile(
    neutral.map((spot) => spot.blue),
    0.5,
  );
  // Phones already correct most of a lamp's colour. More than this is the
  // colour of a thing, such as a wooden table.
  return red > 1.33 || blue < 0.58 ? null : { red, blue };
}

/**
 * The light on a spine photographed right after its cover. A spine often has
 * nothing white on it, so the cover tells. Its own photo may still show that
 * the light is weaker: no light is yellower than the whitest thing under it.
 */
export function spineLight(own: Light | null, cover: Light | null): Light {
  if (own === null || cover === null) return own ?? cover ?? daylight;
  return {
    red: Math.min(own.red, cover.red),
    blue: Math.max(own.blue, cover.blue),
  };
}

/** The flat picture of a book as it would look in even daylight. */
export function correctLight(
  picture: HTMLCanvasElement,
  light: Light,
): HTMLCanvasElement {
  const { width, height } = picture;
  const { canvas, context, image } = pixelsOf(picture, width, height);
  const { data } = image;
  const red = light.red ** -COLOUR;
  const blue = light.blue ** -COLOUR;
  const same = brightness(red, 1, blue);
  const gains = [red / same, 1 / same, blue / same] as const;
  const shade = shadeOf(picture);

  const columns = Float32Array.from(
    { length: width },
    (_, x) => (x + 0.5) / width - 0.5,
  );
  const value = (index: number, channel: 0 | 1 | 2) =>
    (linear[data[index + channel] ?? 0] ?? 0) * gains[channel];
  const evenAt = (x: number, y: number) =>
    Math.exp(-SHADE * shade(columns[x] ?? 0, (y + 0.5) / height - 0.5));

  const highest: number[] = [];
  const darkest: number[] = [];
  const stride = Math.max(1, Math.round(Math.sqrt((width * height) / 20_000)));
  for (let y = 0; y < height; y += stride)
    for (let x = 0; x < width; x += stride) {
      const index = (y * width + x) * 4;
      const even = evenAt(x, y);
      const r = value(index, 0) * even;
      const g = value(index, 1) * even;
      const b = value(index, 2) * even;
      highest.push(Math.max(r, g, b));
      darkest.push(brightness(r, g, b));
    }
  const black = Math.min(quantile(darkest, 0.005), 0.012) * 0.7;
  const brighter = Math.min(
    MOST_BRIGHTENING,
    Math.max(1, BRIGHTEST / Math.max(quantile(highest, 0.985), 0.01)),
  );

  for (let y = 0, index = 0; y < height; y++)
    for (let x = 0; x < width; x++, index += 4) {
      const even = evenAt(x, y);
      let r = (value(index, 0) * even - black) * brighter;
      let g = (value(index, 1) * even - black) * brighter;
      let b = (value(index, 2) * even - black) * brighter;
      // Bright colours fade out together instead of turning into another one.
      const top = Math.max(r, g, b);
      if (top > 0.9) {
        const soft = (0.9 + 0.1 * Math.tanh((top - 0.9) / 0.1)) / top;
        r *= soft;
        g *= soft;
        b *= soft;
      }
      const grey = brightness(r, g, b);
      data[index] = encode(grey + (r - grey) * VIVID);
      data[index + 1] = encode(grey + (g - grey) * VIVID);
      data[index + 2] = encode(grey + (b - grey) * VIVID);
    }
  context.putImageData(image, 0, 0);
  return canvas;
}

function encode(part: number): number {
  return encoded[Math.round(Math.min(1, Math.max(0, part)) * STEPS)] ?? 0;
}

type Slope = readonly [number, number, number];

// How brightness drifts across the picture, as the logarithm of a factor. It
// is read from the small slopes between the edges of the design: a black band
// over a white one is no shade.
function shadeOf(picture: HTMLCanvasElement): (x: number, y: number) => number {
  const width = 60;
  const height = 90;
  const { data } = pixelsOf(picture, width, height).image;
  const level = Float32Array.from({ length: width * height }, (_, index) =>
    Math.log(
      brightness(
        linear[data[index * 4] ?? 0] ?? 0,
        linear[data[index * 4 + 1] ?? 0] ?? 0,
        linear[data[index * 4 + 2] ?? 0] ?? 0,
      ) + 0.004,
    ),
  );
  const slope = (across: number, down: number): Slope => {
    const samples: [x: number, y: number, step: number][] = [];
    for (let y = 0; y < height - down; y++)
      for (let x = 0; x < width - across; x++) {
        const index = y * width + x;
        const step =
          (level[index + across + down * width] ?? 0) - (level[index] ?? 0);
        samples.push([x / width - 0.5, y / height - 0.5, step]);
      }
    let fit: Slope = [0, 0, 0];
    for (let round = 0; round < 12; round++) {
      const [a, b, c] = fit;
      fit = leastSquares(samples, ([x, y, step]) =>
        round === 0
          ? Number(Math.abs(step) < 0.05)
          : 1 / (1 + ((step - a - b * x - c * y) / 0.006) ** 2),
      );
    }
    const size = across * width + down * height;
    return [fit[0] * size, fit[1] * size, fit[2] * size];
  };
  const [ax, bx, cx] = slope(1, 0);
  const [ay, by, cy] = slope(0, 1);
  const both = (cx + by) / 2;
  // On average the picture keeps its brightness.
  const middle = (bx + cy) / 24;
  return (x, y) =>
    Math.min(
      0.7,
      Math.max(
        -0.7,
        ax * x +
          (bx * x * x) / 2 +
          ay * y +
          (cy * y * y) / 2 +
          both * x * y -
          middle,
      ),
    );
}

function leastSquares(
  samples: readonly (readonly [number, number, number])[],
  weigh: (sample: readonly [number, number, number]) => number,
): Slope {
  let n = 1e-9;
  let x1 = 0;
  let y1 = 0;
  let xx = 1e-9;
  let xy = 0;
  let yy = 1e-9;
  let s1 = 0;
  let sx = 0;
  let sy = 0;
  for (const sample of samples) {
    const [x, y, step] = sample;
    const w = weigh(sample) ** 2;
    n += w;
    x1 += w * x;
    y1 += w * y;
    xx += w * x * x;
    xy += w * x * y;
    yy += w * y * y;
    s1 += w * step;
    sx += w * x * step;
    sy += w * y * step;
  }
  const p = xx * yy - xy * xy;
  const q = xy * y1 - x1 * yy;
  const r = x1 * xy - xx * y1;
  const whole = n * p + x1 * q + y1 * r;
  if (Math.abs(whole) < 1e-12) return [0, 0, 0];
  return [
    (s1 * p + sx * q + sy * r) / whole,
    (s1 * q + sx * (n * yy - y1 * y1) + sy * (x1 * y1 - n * xy)) / whole,
    (s1 * r + sx * (x1 * y1 - n * xy) + sy * (n * xx - x1 * x1)) / whole,
  ];
}
