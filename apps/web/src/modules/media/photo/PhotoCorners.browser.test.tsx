import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { useState } from "react";
import { I18nextProvider } from "react-i18next";
import { afterEach, describe, expect, it } from "vitest";
import { userEvent } from "vitest/browser";

import { createAppI18n } from "../../../shared/i18n/i18n";
import {
  aspectOf,
  isConvex,
  perspective,
  straighten,
  toJpeg,
  type Corners,
  type Point,
} from "./corners";
import { flatPhoto, markCorners, type CornerPhoto } from "./findCorners";
import { PhotoCorners } from "./PhotoCorners";

afterEach(cleanup);

const lopsided: Corners = [
  { x: 130, y: 110 },
  { x: 470, y: 90 },
  { x: 500, y: 690 },
  { x: 100, y: 650 },
];
const leaning: Corners = [
  { x: 280, y: 60 },
  { x: 345, y: 64 },
  { x: 325, y: 730 },
  { x: 262, y: 726 },
];

// A book lying askew on a table: its left half red, its right half blue.
async function photoOf(corners: Corners, table = "#cbb994"): Promise<Blob> {
  const canvas = document.createElement("canvas");
  canvas.width = 600;
  canvas.height = 800;
  const context = canvas.getContext("2d");
  if (context === null) throw new Error("No canvas.");
  context.fillStyle = table;
  context.fillRect(0, 0, 600, 800);
  const map = perspective(corners);
  const fill = (colour: string, area: readonly Point[]) => {
    context.fillStyle = colour;
    context.beginPath();
    for (const { x, y } of area) context.lineTo(x, y);
    context.fill();
  };
  fill("#a01818", corners);
  fill("#1c2c9c", [map(0.5, 0), corners[1], corners[2], map(0.5, 1)]);
  return new Promise((resolve, reject) => {
    canvas.toBlob((blob) => {
      if (blob === null) reject(new Error("No photo."));
      else resolve(blob);
    }, "image/png");
  });
}

async function pixels(blob: Blob) {
  const bitmap = await createImageBitmap(blob);
  const canvas = new OffscreenCanvas(bitmap.width, bitmap.height);
  const context = canvas.getContext("2d");
  if (context === null) throw new Error("No canvas.");
  context.drawImage(bitmap, 0, 0);
  return {
    width: bitmap.width,
    height: bitmap.height,
    colour: (u: number, v: number) => {
      const [red = 0, , blue = 0] = context.getImageData(
        Math.floor(u * (bitmap.width - 1)),
        Math.floor(v * (bitmap.height - 1)),
        1,
        1,
      ).data;
      return red > 120 && blue < 80
        ? "red"
        : blue > 120 && red < 80
          ? "blue"
          : "other";
    },
  };
}

function furthest(found: Corners, real: Corners): number {
  return Math.max(
    ...found.map(({ x, y }, index) => {
      const corner = real[index as 0 | 1 | 2 | 3];
      return Math.hypot(x - corner.x, y - corner.y);
    }),
  );
}

describe("a photographed book", () => {
  it("is found and straightened, however it lies", async () => {
    const marked = await markCorners(await photoOf(lopsided), "front");
    expect(furthest(marked.corners, lopsided)).toBeLessThan(12);

    const cover = await pixels(flatPhoto(marked).original);
    expect([cover.width, cover.height]).toEqual([1000, 1500]);
    // The table is gone from every corner, and the middle is in the middle.
    for (const v of [0.03, 0.5, 0.97]) {
      expect(cover.colour(0.03, v)).toBe("red");
      expect(cover.colour(0.45, v)).toBe("red");
      expect(cover.colour(0.55, v)).toBe("blue");
      expect(cover.colour(0.97, v)).toBe("blue");
    }
  });

  it("shows its spine in its own proportions", async () => {
    const marked = await markCorners(await photoOf(leaning), "spine");
    expect(furthest(marked.corners, leaning)).toBeLessThan(12);
    const spine = await pixels(flatPhoto(marked).original);
    expect(spine.height).toBe(1500);
    expect(spine.width / spine.height).toBeCloseTo(aspectOf(leaning), 1);
  });

  it("stands up a spine photographed lying down", async () => {
    const lying: Corners = [
      { x: 40, y: 380 },
      { x: 560, y: 380 },
      { x: 560, y: 450 },
      { x: 40, y: 450 },
    ];
    const { photo } = await markCorners(await photoOf(lying), "spine");
    const spine = await pixels(toJpeg(straighten(photo, lying, "spine", true)));
    expect(spine.height).toBe(1500);
    expect(spine.width).toBeLessThan(300);
    // What was on the left, where a title begins, is now at the top.
    expect(spine.colour(0.5, 0.1)).toBe("red");
    expect(spine.colour(0.5, 0.9)).toBe("blue");
  });

  it("keeps the shape of a book that is not 2:3", async () => {
    const square: Corners = [
      { x: 100, y: 200 },
      { x: 500, y: 200 },
      { x: 500, y: 600 },
      { x: 100, y: 600 },
    ];
    const { photo } = await markCorners(await photoOf(square), "front");
    const cover = await pixels(
      toJpeg(straighten(photo, square, "front", true)),
    );
    expect([cover.width, cover.height]).toEqual([1000, 1500]);
    expect(cover.colour(0.25, 0.5)).toBe("red");
    expect(cover.colour(0.25, 0.05)).toBe("other");
  });

  it("gets the camera's frame when nothing stands out", async () => {
    const plain = await photoOf([
      { x: 0, y: 0 },
      { x: 1, y: 0 },
      { x: 1, y: 1 },
      { x: 0, y: 1 },
    ]);
    const { corners, onBook } = await markCorners(plain, "front");
    expect(onBook).toBe(false);
    expect(aspectOf(corners)).toBeCloseTo(2 / 3, 2);
  });
});

describe("the corner handles", () => {
  async function show() {
    const i18n = await createAppI18n({ storage: { getItem: () => null } });
    const first = await markCorners(await photoOf(lopsided), "front");
    let current = first;
    function Owner() {
      const [value, setValue] = useState<CornerPhoto>(first);
      return (
        <div style={{ width: 300 }}>
          <PhotoCorners
            value={value}
            disabled={false}
            onChange={(next) => {
              current = next;
              setValue(next);
            }}
          />
        </div>
      );
    }
    render(
      <I18nextProvider i18n={i18n}>
        <Owner />
      </I18nextProvider>,
    );
    return { first, latest: () => current };
  }

  it("move one corner at a time by touch and by keyboard", async () => {
    const { first, latest } = await show();
    const handle = screen.getByRole("button", { name: "Top left corner" });
    const box = handle.getBoundingClientRect();
    const at = { clientX: box.x + 20, clientY: box.y + 20 };
    fireEvent.pointerDown(handle, { pointerId: 1, ...at });
    fireEvent.pointerMove(handle, {
      pointerId: 1,
      clientX: at.clientX - 20,
      clientY: at.clientY - 10,
    });
    const scale =
      600 / (handle.parentElement?.getBoundingClientRect().width ?? 1);
    expect(latest().corners[0].x).toBeCloseTo(
      first.corners[0].x - 20 * scale,
      0,
    );
    expect(latest().corners.slice(1)).toEqual(first.corners.slice(1));

    const before = latest().corners[0];
    handle.focus();
    await userEvent.keyboard("{ArrowRight}");
    expect(latest().corners[0].x).toBeGreaterThan(before.x);
    expect(latest().corners[0].y).toBe(before.y);
  });

  it("offer the picture with and without its light corrected", async () => {
    const { first, latest } = await show();
    const corrected = screen.getByRole("button", { name: "Light corrected" });
    const original = screen.getByRole("button", { name: "Original" });
    expect(corrected).toHaveAttribute("aria-pressed", "true");
    expect(first.corrected).toBe(true);
    await userEvent.click(original);
    expect(original).toHaveAttribute("aria-pressed", "true");
    expect(corrected).toHaveAttribute("aria-pressed", "false");
    expect(latest()).toMatchObject({
      corrected: false,
      corners: first.corners,
    });
    // The next book lies in the same light.
    expect((await markCorners(await photoOf(leaning), "spine")).corrected).toBe(
      false,
    );
    await userEvent.click(corrected);
    expect(latest().corrected).toBe(true);
  });

  it("come to a tap, for readers who cannot drag", async () => {
    const { latest } = await show();
    const area = screen.getByRole("button", {
      name: "Top left corner",
    }).parentElement;
    if (area === null) throw new Error("No photo.");
    const box = area.getBoundingClientRect();
    fireEvent.click(area, {
      clientX: box.right - 10,
      clientY: box.bottom - 20,
    });
    const scale = 600 / box.width;
    expect(latest().corners[2].x).toBeCloseTo(600 - 10 * scale, 0);
    expect(latest().corners[2].y).toBeCloseTo(800 - (20 * 800) / box.height, 0);
  });

  it("never fold the outline, and can take the whole photo or turn it", async () => {
    const { latest } = await show();
    const handle = screen.getByRole("button", { name: "Top left corner" });
    const box = handle.getBoundingClientRect();
    fireEvent.pointerDown(handle, {
      pointerId: 1,
      clientX: box.x,
      clientY: box.y,
    });
    fireEvent.pointerMove(handle, {
      pointerId: 1,
      clientX: box.x + 280,
      clientY: box.y + 380,
    });
    expect(isConvex(latest().corners)).toBe(true);

    await userEvent.click(screen.getByRole("button", { name: "Whole photo" }));
    expect(latest().corners[2]).toEqual({ x: 600, y: 800 });
    await userEvent.click(screen.getByRole("button", { name: "Rotate" }));
    await expect
      .poll(() => latest().photo.canvas.width, { timeout: 5_000 })
      .toBe(800);
  });
});
