// Sets text into a box. It knows nothing of a canvas: the caller measures.

type Measure = (text: string, size: number) => number;
export type Line = Readonly<{
  text: string;
  /** Distance from the top of the text to the top of this line. */
  top: number;
}>;
export type TextBlock = Readonly<{
  lines: readonly Line[];
  size: number;
  lineHeight: number;
  height: number;
}>;

/** No word is this long; addresses and scripts without spaces are. */
const LONGEST_WORD = 32;

type Piece = Readonly<{ text: string; joined: boolean }>;

function pieces(line: string): readonly Piece[] {
  return line
    .split(/\s+/u)
    .filter((word) => word !== "")
    .flatMap((word) =>
      word.length <= LONGEST_WORD
        ? [{ text: word, joined: false }]
        : // A letter stays together with its marks.
          (word.match(/\P{M}\p{M}*/gu) ?? [word]).map((text, index) => ({
            text,
            joined: index > 0,
          })),
    );
}

/** The lines of one paragraph, or `null` when a word is wider than the box. */
export function wrapLine(
  line: string,
  width: number,
  measure: (text: string) => number,
): readonly string[] | null {
  const lines: string[] = [];
  let current = "";
  for (const { text, joined } of pieces(line)) {
    const longer =
      current === "" || joined ? current + text : `${current} ${text}`;
    if (measure(longer) <= width) {
      current = longer;
      continue;
    }
    if (current === "" || measure(text) > width) return null;
    lines.push(current);
    current = text;
  }
  return current === "" ? lines : [...lines, current];
}

/**
 * The largest size at which the whole text fits, or `null` when even the
 * smallest is too large. Text is never shortened here.
 */
export function fitText(
  text: string,
  box: Readonly<{
    width: number;
    height: number;
    largest: number;
    smallest: number;
    lineHeight: (size: number) => number;
  }>,
  measure: Measure,
): TextBlock | null {
  const written = text
    .trim()
    .split(/\r\n|\r|\n/u)
    .map((line) => line.trim());
  const filled = written.filter((line) => line !== "");
  // The lines of a poem stand close together, paragraphs apart.
  const prose =
    filled.reduce((sum, line) => sum + line.length, 0) / filled.length > 60;

  const layOut = (size: number, width: number): TextBlock | null => {
    const lineHeight = size * box.lineHeight(size);
    const lines: Line[] = [];
    let top = 0;
    let apart = false;
    for (const line of written) {
      if (line === "") {
        apart = true;
        continue;
      }
      const wrapped = wrapLine(line, width, (part) => measure(part, size));
      if (wrapped === null) return null;
      if (lines.length > 0 && (apart || prose)) top += size * 0.5;
      apart = false;
      for (const part of wrapped) {
        lines.push({ text: part, top });
        top += lineHeight;
      }
    }
    return { lines, size, lineHeight, height: top };
  };

  const fits = (size: number) => {
    const block = layOut(size, box.width);
    return block === null || block.height > box.height ? null : block;
  };

  // A poem keeps its lines whole if that does not make it much smaller.
  if (!prose && filled.length > 1)
    for (let size = box.largest; size >= box.largest / 2; size -= 2) {
      const block = size < box.smallest ? null : fits(size);
      if (block?.lines.length === filled.length) return block;
    }

  for (let size = box.largest; size >= box.smallest; size -= 2) {
    const block = fits(size);
    if (block === null) continue;
    if (block.lines.length > 8) return block;
    // Few lines look better when they are about equally long.
    let best = block;
    let low = box.width / 2;
    let high = box.width;
    while (high - low > 4) {
      const middle = (low + high) / 2;
      const narrower = layOut(size, middle);
      if (narrower !== null && narrower.lines.length <= block.lines.length) {
        best = narrower;
        high = middle;
      } else low = middle;
    }
    return best;
  }
  return null;
}

/** For titles and names: at most so many lines, the last one ending in "…". */
export function clampText(
  text: string,
  width: number,
  most: number,
  measure: (text: string) => number,
): readonly string[] {
  const lines = wrapLine(text, width, measure) ?? [text];
  if (lines.length <= most && lines.every((line) => measure(line) <= width))
    return lines;
  let last = lines.slice(most - 1).join(" ");
  while (last !== "" && measure(`${last}…`) > width)
    last = last.slice(0, -1).trimEnd();
  return [...lines.slice(0, most - 1), `${last}…`];
}
