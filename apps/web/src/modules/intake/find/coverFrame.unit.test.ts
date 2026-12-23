import { expect, it } from "vitest";

import { sourceUnderFrame } from "./coverFrame";

it("keeps exactly what lies under the frame of a cropped preview", () => {
  // A 1920×1080 picture shown in a 300×400 box: 1px is 2.7 picture pixels.
  const source = sourceUnderFrame(
    { width: 1920, height: 1080 },
    { x: 10, y: 20, width: 300, height: 400 },
    { x: 60, y: 70, width: 200, height: 300 },
  );
  expect(source.width).toBeCloseTo(540);
  expect(source.height).toBeCloseTo(810);
  expect(source.x).toBeCloseTo(1920 / 2 - 270);
  expect(source.y).toBeCloseTo(135);
});

it("never reads outside the picture", () => {
  const source = sourceUnderFrame(
    { width: 300, height: 400 },
    { x: 0, y: 0, width: 300, height: 400 },
    { x: -20, y: 0, width: 400, height: 500 },
  );
  expect(source).toEqual({ x: 0, y: 0, width: 300, height: 400 });
});
