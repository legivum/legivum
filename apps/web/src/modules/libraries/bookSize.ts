const LOWEST = 20;
const HIGHEST = 2_000;

/** Millimetres from centimetres as people write them: "21", "19,5" or "19.5". */
export function parseHeight(value: string): number | null | undefined {
  const text = value.trim().replace(/\s*cm\.?$/iu, "");
  if (text === "") return null;
  if (!/^\d{1,3}(?:[.,]\d)?$/u.test(text)) return undefined;
  const height = Math.round(Number(text.replace(",", ".")) * 10);
  return height >= LOWEST && height <= HIGHEST ? height : undefined;
}

export function heightText(
  millimetres: number | string | null | undefined,
  language: string,
): string {
  return millimetres == null
    ? ""
    : (Number(millimetres) / 10).toLocaleString(language, {
        maximumFractionDigits: 1,
        useGrouping: false,
      });
}

/** "Modern Klasikler, 45" */
export function seriesText(
  title: string | null | undefined,
  number: string | null | undefined,
): string | null {
  if (title == null || title === "") return null;
  return number == null || number === "" ? title : `${title}, ${number}`;
}
