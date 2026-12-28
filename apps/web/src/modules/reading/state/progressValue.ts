import type { ProgressUnit } from "../api/readingApi";

export function progressValueIsValid(
  unit: ProgressUnit,
  value: number,
): boolean {
  if (!Number.isFinite(value) || value < 0) return false;
  if (unit === "Percent") {
    return value <= 100 && Number.isInteger(value * 1_000);
  }
  return Number.isInteger(value) && value <= 100_000_000;
}
