export function splitContributors(value: string): string[] {
  return value
    .split(",")
    .map((item) => item.trim())
    .filter(Boolean);
}

export function contributorsAreValid(items: readonly string[]): boolean {
  return (
    items.length <= 16 &&
    items.every(
      (item) => Array.from(item).length <= 300 && !/[\r\n\0]/u.test(item),
    )
  );
}

export function parseBoundedInteger(
  value: string,
  maximum: number,
): number | null | undefined {
  if (value === "") return null;
  const parsed = Number(value);
  return Number.isInteger(parsed) && parsed >= 1 && parsed <= maximum
    ? parsed
    : undefined;
}

export function optionalText(value: string): string | null | undefined {
  if (/[\r\n\0]/u.test(value)) return undefined;
  const trimmed = value.trim();
  return trimmed.length === 0 ? null : trimmed;
}

export function optionalTextWithin(
  value: string | null | undefined,
  maximum: number,
): boolean {
  return (
    value !== undefined &&
    (value === null || Array.from(value).length <= maximum)
  );
}

export function optionalLanguage(value: string): string | null | undefined {
  const trimmed = value.trim();
  if (trimmed.length === 0) return null;
  if (trimmed.length > 35 || /[\r\n\0]/u.test(trimmed)) return undefined;
  const parts = trimmed.split("-");
  if (
    parts.length < 1 ||
    parts.length > 3 ||
    !languagePartMatches(parts[0], /^[A-Za-z]{2,8}$/u)
  ) {
    return undefined;
  }
  let index = 1;
  if (languagePartMatches(parts[index], /^[A-Za-z]{4}$/u)) index += 1;
  if (languagePartMatches(parts[index], /^(?:[A-Za-z]{2}|[0-9]{3})$/u))
    index += 1;
  if (index !== parts.length) return undefined;
  return trimmed;
}

function languagePartMatches(
  value: string | undefined,
  pattern: RegExp,
): boolean {
  return value !== undefined && pattern.test(value);
}
