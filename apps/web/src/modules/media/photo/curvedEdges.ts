import type { Point } from "./corners";

/** Where a side really runs, for a place from 0 to 1 along it. */
type Bend = (along: number) => number;

const ALONG = 48;
/** How far from the straight side its edge is looked for, in parts of the book. */
const REACH = 0.025;
const STEPS = 25;
/** A change of colour that counts as an edge, and how much of a side it takes. */
const CLEAR = 24;
const WHOLE = 0.85;
/** Leaves out the blurred seam between the book and what lies behind it. */
const SEAM = 0.002;

/** How far each side bends inwards, top and bottom along `u`. */
export interface Bends {
  readonly top: Bend;
  readonly right: Bend;
  readonly bottom: Bend;
  readonly left: Bend;
}

export const straightSides: Bends = {
  top: () => 0,
  right: () => 0,
  bottom: () => 0,
  left: () => 0,
};

/**
 * Covers arch a little, so a straight line between two corners leaves a sliver
 * of the table beside the book. Finds each side's own curve instead.
 * `place` maps the flat book, from 0 to 1 each way, onto the photo.
 */
export function bendsOf(
  colourAt: (point: Point) => readonly [number, number, number] | null,
  place: (u: number, v: number) => Point,
): Bends {
  return {
    top: bendOf((a, off) => colourAt(place(a, off))),
    bottom: bendOf((a, off) => colourAt(place(a, 1 - off))),
    left: bendOf((a, off) => colourAt(place(off, a))),
    right: bendOf((a, off) => colourAt(place(1 - off, a))),
  };
}

function bendOf(
  colourAt: (
    along: number,
    inwards: number,
  ) => readonly [number, number, number] | null,
): Bend {
  const unit = REACH / STEPS;
  const size = STEPS * 2 + 1;
  // How sharply the colour changes at each place around the side.
  const edges = new Float32Array(ALONG * size);
  for (let a = 0; a < ALONG; a++) {
    const along = (a + 0.5) / ALONG;
    for (let o = 0; o < size; o++) {
      const off = (o - STEPS) * unit;
      const before = colourAt(along, off - unit);
      const after = colourAt(along, off + unit);
      if (before === null || after === null) continue;
      const change = Math.max(
        ...before.map((value, i) => Math.abs(value - (after[i] ?? 0))),
      );
      edges[a * size + o] = Math.min(1, change / CLEAR);
    }
  }
  const score = (start: number, end: number, arch: number) => {
    let total = 0;
    for (let a = 0; a < ALONG; a++) {
      const along = (a + 0.5) / ALONG;
      const off =
        start + (end - start) * along + arch * 4 * along * (1 - along);
      const o = Math.round(off) + STEPS;
      if (o >= 0 && o < size) total += edges[a * size + o] ?? 0;
    }
    return total / ALONG;
  };
  const straight = score(0, 0, 0);
  let best: readonly [number, number, number] = [0, 0, 0];
  // A curve has to earn its place: printed lines run near the edge as well.
  // An edge runs all along its side; the tops of printed letters do not.
  let highest = Math.max(straight * 1.1, WHOLE);
  for (let arch = -STEPS + 5; arch <= STEPS - 5; arch++)
    for (let start = -5; start <= 5; start++)
      for (let end = -5; end <= 5; end++) {
        const value = score(start, end, arch) - Math.abs(arch) * 0.002;
        if (value > highest) {
          highest = value;
          best = [start, end, arch];
        }
      }
  const [start, end, arch] = best;
  return (along) =>
    SEAM +
    unit * (start + (end - start) * along + arch * 4 * along * (1 - along));
}
