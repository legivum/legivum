// The server's rules for what people type, see src/Modules/*/Domain. A text
// that breaks one throws, and the request is answered with 400.
export class InvalidRequest extends Error {}

const invalid = (): never => {
  throw new InvalidRequest();
};

const lengthOf = (text: string) => Array.from(text).length;

export function requiredLine(value: unknown, maximum: number): string {
  if (typeof value !== "string" || /[\r\n\0]/u.test(value)) return invalid();
  const text = value.trim();
  return text === "" || lengthOf(text) > maximum ? invalid() : text;
}

export function optionalLine(value: unknown, maximum: number): string | null {
  if (value === null || value === undefined) return null;
  if (typeof value !== "string" || /[\r\n\0]/u.test(value)) return invalid();
  return value.trim() === "" ? null : requiredLine(value, maximum);
}

export function optionalText(value: unknown, maximum: number): string | null {
  if (value === null || value === undefined || value === "") return null;
  return typeof value !== "string" ||
    value.includes("\0") ||
    lengthOf(value) > maximum
    ? invalid()
    : value;
}

export function optionalNumber(
  value: unknown,
  minimum: number,
  maximum: number,
): number | null {
  if (value === null || value === undefined) return null;
  const number = Number(value);
  return Number.isInteger(number) && number >= minimum && number <= maximum
    ? number
    : invalid();
}

export function oneOf<T extends string>(
  value: unknown,
  allowed: readonly T[],
): T {
  return allowed.find((item) => item === value) ?? invalid();
}

export function names(value: unknown): string[] {
  if (value === null || value === undefined) return [];
  return Array.isArray(value)
    ? value.map((name) => requiredLine(name, 300))
    : invalid();
}

export function optionalIsbn(value: unknown): string | null {
  const text = optionalLine(value, 64);
  if (text === null) return null;
  const isbn = text.replaceAll(/[ -]/gu, "").toUpperCase();
  const digits = Array.from(isbn, (c) => (c === "X" ? 10 : Number(c)));
  const sum = (weight: (index: number) => number) =>
    digits.reduce((total, digit, index) => total + digit * weight(index), 0);
  const valid =
    (/^\d{9}[\dX]$/u.test(isbn) && sum((index) => 10 - index) % 11 === 0) ||
    (/^97[89]\d{10}$/u.test(isbn) &&
      sum((index) => (index % 2 === 0 ? 1 : 3)) % 10 === 0);
  return valid ? isbn : invalid();
}
