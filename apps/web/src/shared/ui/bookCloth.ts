import type { CSSProperties } from "react";

// Generated covers: a layout style and one of sixteen cloth colours modelled
// on library bindings, stored per book as "style:colour" (e.g. "band:3").
export const coverStyles = ["classic", "band", "rules", "minimal"] as const;
export type CoverStyle = (typeof coverStyles)[number];
export const clothCount = 16;
export type CoverDesign = Readonly<{ style: CoverStyle; color: number }>;

export function parseCoverDesign(
  value: string | null | undefined,
): CoverDesign | null {
  const match = /^([a-z]+):(\d{1,2})$/u.exec(value ?? "");
  const style = coverStyles.find((name) => name === match?.[1]);
  const color = Number(match?.[2]);
  return style === undefined || !(color < clothCount) ? null : { style, color };
}

export function formatCoverDesign(design: CoverDesign): string {
  return `${design.style}:${String(design.color)}`;
}

// Without a chosen design a book keeps the same binding everywhere: one of
// the first ten colours, derived from a stable seed (its title).
export function seedColor(seed: string): number {
  let hash = 0x811c9dc5;
  for (let index = 0; index < seed.length; index++) {
    hash ^= seed.charCodeAt(index);
    hash = Math.imul(hash, 0x01000193);
  }
  return (hash >>> 0) % 10;
}

export function clothClass(seed: string, design?: string | null): string {
  return `cloth-${String(parseCoverDesign(design)?.color ?? seedColor(seed))}`;
}

export function coverClass(seed: string, design?: string | null): string {
  const style = parseCoverDesign(design)?.style ?? "classic";
  return style === "classic"
    ? clothClass(seed, design)
    : `${clothClass(seed, design)} cover--${style}`;
}

// A book spine for the shelf view. Width follows the page count when it is
// known (about 1 rem plus 1 rem per 300 pages, within 1.125–3.25 rem); height
// varies a little by seed so the shelf reads as real books.
// A photographed spine keeps its own proportions instead. Where the book's real
// height is known, both stand at it. The row of the shelf has room for 15 rem.
export function spineStyle(
  seed: string,
  pages: number | null,
  aspect: number | null = null,
  millimetres: number | null = null,
): CSSProperties {
  let hash = 7;
  for (let index = 0; index < seed.length; index++) {
    hash = (hash * 31 + seed.charCodeAt(index)) >>> 0;
  }
  // Drawn spines differ a little, like a real shelf. A photographed one shows
  // its real design, and books of one series have to stand level.
  const height =
    millimetres !== null
      ? Math.min(15, Math.max(8, millimetres / 16))
      : aspect === null
        ? 12.25 + ((hash >>> 4) % 10) / 4.5
        : 13.25;
  const width =
    aspect !== null
      ? Math.min(6, Math.max(0.5, height * aspect))
      : pages === null
        ? 1.6 + (hash % 9) / 12
        : Math.min(3.25, Math.max(1.125, 1 + pages / 300));
  return {
    "--w": `${width.toFixed(3)}rem`,
    "--h": `${height.toFixed(3)}rem`,
  } as CSSProperties;
}
