import { afterEach, describe, expect, it, vi } from "vitest";

import { straighten, type Corners } from "./corners";
import { markCorners } from "./findCorners";
import { correctLight, lightOf, spineLight } from "./light";

type Colour = readonly [number, number, number];

/** A lamp turns every colour towards orange. */
const lamp = ([r, g, b]: Colour): string =>
  `rgb(${String(r)} ${String(Math.round(g * 0.9))} ${String(Math.round(b * 0.74))})`;

function picture(
  width: number,
  height: number,
  paint: (context: CanvasRenderingContext2D) => void,
): HTMLCanvasElement {
  const canvas = document.createElement("canvas");
  canvas.width = width;
  canvas.height = height;
  const context = canvas.getContext("2d");
  if (context === null) throw new Error("No canvas.");
  paint(context);
  return canvas;
}

function colourAt(canvas: HTMLCanvasElement, x: number, y: number): number[] {
  const context = canvas.getContext("2d");
  if (context === null) throw new Error("No canvas.");
  return [...context.getImageData(x, y, 1, 1).data.slice(0, 3)];
}

/** How yellow a colour is: nothing for white and grey. */
const yellow = ([r = 0, , b = 0]: readonly number[]) => r - b;

const cream: Colour = [225, 215, 190];
const white: Colour = [225, 225, 225];
const orange: Colour = [225, 150, 85];

const cover = picture(200, 300, (context) => {
  context.fillStyle = lamp(cream);
  context.fillRect(0, 0, 200, 150);
  context.fillStyle = lamp(white);
  context.fillRect(0, 150, 200, 150);
});

describe("the light on a book", () => {
  it("is taken out of white, but cream stays cream", () => {
    const light = lightOf(cover);
    if (light === null) throw new Error("The light was not found.");
    expect(light.red).toBeGreaterThan(1.1);
    expect(light.blue).toBeLessThan(0.8);
    const fixed = correctLight(cover, light);
    const top = colourAt(fixed, 100, 70);
    const bottom = colourAt(fixed, 100, 230);
    expect(yellow(colourAt(cover, 100, 230))).toBeGreaterThan(50);
    expect(yellow(bottom)).toBeLessThan(20);
    expect(yellow(top)).toBeGreaterThan(yellow(bottom) + 15);
  });

  it("does not take an orange book on a wooden table for a white one", () => {
    const photo = picture(300, 400, (context) => {
      context.fillStyle = "rgb(196 160 112)";
      context.fillRect(0, 0, 300, 400);
      context.fillStyle = `rgb(${orange.join(" ")})`;
      context.fillRect(60, 50, 180, 300);
    });
    expect(lightOf(photo)).toBeNull();
  });

  it("does not invent a colour in the dark", () => {
    expect(
      lightOf(
        picture(100, 100, (context) => {
          context.fillRect(0, 0, 100, 100);
        }),
      ),
    ).toBeNull();
  });

  it("evens a slow shade, but not the bands of a design", () => {
    const shaded = picture(200, 300, (context) => {
      const shade = context.createLinearGradient(0, 0, 200, 0);
      shade.addColorStop(0, "rgb(200 200 200)");
      shade.addColorStop(1, "rgb(120 120 120)");
      context.fillStyle = shade;
      context.fillRect(0, 0, 200, 300);
    });
    const difference = (canvas: HTMLCanvasElement) =>
      (colourAt(canvas, 20, 150)[0] ?? 0) -
      (colourAt(canvas, 180, 150)[0] ?? 0);
    const daylight = { red: 1, blue: 1 };
    expect(difference(correctLight(shaded, daylight))).toBeLessThan(
      difference(shaded) * 0.75,
    );

    const banded = picture(200, 300, (context) => {
      context.fillStyle = "rgb(200 200 200)";
      context.fillRect(0, 0, 200, 300);
      context.fillStyle = "rgb(30 30 30)";
      context.fillRect(0, 0, 200, 100);
    });
    const fixed = correctLight(banded, daylight);
    expect(colourAt(fixed, 100, 50)[0]).toBeLessThan(45);
    const [high = 0] = colourAt(fixed, 100, 120);
    const [low = 0] = colourAt(fixed, 100, 290);
    expect(Math.abs(high - low)).toBeLessThan(6);
  });
});

describe("the light on a spine", () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  // Cream on a wooden table: nothing here tells how yellow the lamp is.
  const spine = picture(300, 400, (context) => {
    context.fillStyle = "rgb(150 95 50)";
    context.fillRect(0, 0, 300, 400);
    context.fillStyle = "rgb(237 199 114)";
    context.fillRect(120, 30, 60, 340);
  });
  const blobOf = (canvas: HTMLCanvasElement) =>
    new Promise<Blob>((resolve, reject) => {
      canvas.toBlob((blob) => {
        if (blob === null) reject(new Error("No picture."));
        else resolve(blob);
      });
    });
  const lightAfter = async (minutes: number) => {
    const [front, back] = [await blobOf(cover), await blobOf(spine)];
    vi.useFakeTimers({ toFake: ["Date"] });
    const onCover = await markCorners(front, "front");
    vi.setSystemTime(Date.now() + minutes * 60_000);
    const onSpine = await markCorners(back, "spine");
    URL.revokeObjectURL(onCover.photo.url);
    URL.revokeObjectURL(onSpine.photo.url);
    return [onCover.light, onSpine.light] as const;
  };

  it("is the light on the cover taken just before", async () => {
    expect(lightOf(spine)).toBeNull();
    const [onCover, onSpine] = await lightAfter(1);
    expect(onCover.blue).toBeLessThan(0.8);
    expect(onSpine).toEqual(onCover);
    const fixed = colourAt(correctLight(spine, onSpine), 150, 200);
    expect(yellow(fixed)).toBeLessThan(yellow([237, 199, 114]) - 15);
    // Cream does not turn white.
    expect(yellow(fixed)).toBeGreaterThan(40);
  });

  it("is not guessed from a cover taken long ago", async () => {
    const [, onSpine] = await lightAfter(10);
    expect(onSpine).toEqual({ red: 1, blue: 1 });
  });

  it("is never yellower than the whitest thing beside the spine", () => {
    const lamplight = { red: 1.2, blue: 0.7 };
    expect(spineLight({ red: 1, blue: 1 }, lamplight)).toEqual({
      red: 1,
      blue: 1,
    });
    expect(spineLight(null, lamplight)).toEqual(lamplight);
    expect(spineLight(null, null)).toEqual({ red: 1, blue: 1 });
  });
});

describe("a cover that arches", () => {
  const corners: Corners = [
    { x: 60, y: 60 },
    { x: 460, y: 60 },
    { x: 460, y: 660 },
    { x: 60, y: 660 },
  ];
  const photoOf = (arch: number, line = false) => ({
    url: "",
    canvas: picture(520, 720, (context) => {
      context.fillStyle = "rgb(40 60 120)";
      context.fillRect(0, 0, 520, 720);
      context.fillStyle = "rgb(230 200 90)";
      context.beginPath();
      context.moveTo(60, 60);
      // The middle of a quadratic curve lies halfway to its control point.
      context.quadraticCurveTo(260, 60 + arch * 2, 460, 60);
      context.lineTo(460, 660);
      context.lineTo(60, 660);
      context.fill();
      if (line) {
        context.fillStyle = "rgb(120 90 30)";
        context.fillRect(60, 70, 400, 2);
      }
    }),
  });
  const isTable = ([r = 0, , b = 0]: readonly number[]) => b > r;

  it.each([8, -8, 0])("leaves no table beside it (%i pixels)", (arch) => {
    const flat = straighten(photoOf(arch), corners, "front", true);
    for (const x of [20, 250, 500, 750, 980])
      for (const y of [1, flat.height - 2])
        expect(isTable(colourAt(flat, x, y))).toBe(false);
  });

  it("does not bend round letters when no edge is in the photo", () => {
    const canvas = picture(520, 720, (context) => {
      context.fillStyle = "rgb(230 220 200)";
      context.fillRect(0, 0, 520, 720);
      context.fillStyle = "black";
      for (let x = 70; x < 460; x += 30) context.fillRect(x, 66, 12, 40);
    });
    const flat = straighten({ url: "", canvas }, corners, "front", true);
    // All bars still start on one level.
    const starts = Array.from({ length: 13 }, (_, bar) => {
      const x = Math.round(((16 + bar * 30) / 400) * 1000);
      return Array.from({ length: 60 }, (_, y) => y).find(
        (y) => (colourAt(flat, x, y)[0] ?? 255) < 100,
      );
    });
    expect(starts.every((y) => y !== undefined)).toBe(true);
    expect(
      Math.max(...starts.map(Number)) - Math.min(...starts.map(Number)),
    ).toBeLessThan(3);
  });

  it("does not mistake a line printed near the edge for the edge", () => {
    const flat = straighten(photoOf(0, true), corners, "front", true);
    // The line is still on the picture.
    const reds = Array.from(
      { length: 40 },
      (_, y) => colourAt(flat, 500, y)[0] ?? 255,
    );
    expect(Math.min(...reds)).toBeLessThan(200);
  });
});
