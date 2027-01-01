// The server's rules for what people type, see src/Modules/*/Domain. A text
// that breaks one throws, and the request is answered with 400.
export class InvalidRequest extends Error {
  /** The server's name for the broken rule, when it has one of its own. */
  readonly code: string | undefined;

  constructor(code?: string) {
    super("The request breaks a rule.");
    this.code = code;
  }
}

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

export function trimmedText(value: unknown, maximum: number): string | null {
  if (value === null || value === undefined) return null;
  if (typeof value !== "string") return invalid();
  const text = value.trim();
  if (text === "") return null;
  return text.includes("\0") || lengthOf(text) > maximum ? invalid() : text;
}

/** A note: lines are kept, blanks around it are not. */
export const optionalPlainText = (value: unknown, maximum: number) =>
  trimmedText(
    typeof value === "string" ? value.replaceAll(/\r\n?/gu, "\n") : value,
    maximum,
  );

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
  return Array.isArray(value) && value.length <= 16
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

/** A tag such as `tr`, `pt-BR` or `zh-Hans`, written the usual way. */
export function optionalLanguage(value: unknown): string | null {
  const text = optionalLine(value, 35);
  if (text === null) return null;
  const parts =
    /^([a-z]{2,8})(?:-([a-z]{4}))?(?:-([a-z]{2}|[0-9]{3}))?$/iu.exec(text);
  if (parts === null) return invalid();
  const [, language = "", script, region] = parts;
  return [
    language.toLowerCase(),
    ...(script === undefined
      ? []
      : [script.charAt(0).toUpperCase() + script.slice(1).toLowerCase()]),
    ...(region === undefined ? [] : [region.toUpperCase()]),
  ].join("-");
}

export function optionalDay(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  if (typeof value !== "string" || !/^\d{4}-\d\d-\d\d$/u.test(value))
    return invalid();
  const day = new Date(`${value}T00:00:00Z`);
  return !Number.isNaN(day.getTime()) &&
    day.toISOString().slice(0, 10) === value
    ? value
    : invalid();
}

export const isId = (value: unknown): value is string =>
  typeof value === "string" &&
  /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/iu.test(value) &&
  !/^[0-]+$/u.test(value);

export function requiredId(value: unknown): string {
  return isId(value) ? value.toLowerCase() : invalid();
}

/** The state of a record that somebody looked at before changing it. */
export function revision(value: unknown): number {
  return optionalNumber(value, 1, Number.MAX_SAFE_INTEGER) ?? invalid();
}

/** A moment as the clock of the world says it, written one way. */
export function requiredMoment(value: unknown): string {
  const moment = typeof value === "string" ? Date.parse(value) : Number.NaN;
  return Number.isNaN(moment) ? invalid() : new Date(moment).toISOString();
}

/** The zone must exist and have this offset at that moment. */
export function timeZoneAt(
  moment: string,
  timeZoneId: unknown,
  utcOffsetMinutes: unknown,
): { readonly timeZoneId: string; readonly utcOffsetMinutes: number } {
  const zone = requiredLine(timeZoneId, 100);
  const offset = optionalNumber(utcOffsetMinutes, -840, 840) ?? invalid();
  const at = Date.parse(moment);
  let parts: Record<string, number>;
  try {
    parts = Object.fromEntries(
      new Intl.DateTimeFormat("en-US", {
        timeZone: zone,
        hourCycle: "h23",
        year: "numeric",
        month: "numeric",
        day: "numeric",
        hour: "numeric",
        minute: "numeric",
      })
        .formatToParts(at)
        .map(({ type, value }) => [type, Number(value)]),
    );
  } catch {
    return invalid();
  }
  const { year = 0, month = 1, day = 1, hour = 0, minute = 0 } = parts;
  const local = Date.UTC(year, month - 1, day, hour, minute);
  return local - Math.floor(at / 60_000) * 60_000 === offset * 60_000
    ? { timeZoneId: zone, utcOffsetMinutes: offset }
    : invalid();
}
