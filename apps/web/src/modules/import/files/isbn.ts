/** The digits of a valid ISBN, or null. */
export function canonicalIsbn(value: string): string | null {
  const isbn = value.replaceAll(/[\s="'-]/gu, "").toUpperCase();
  if (/^\d{9}[\dX]$/u.test(isbn)) {
    const sum = Array.from(isbn).reduce(
      (total, digit, index) =>
        total + (digit === "X" ? 10 : Number(digit)) * (10 - index),
      0,
    );
    return sum % 11 === 0 ? isbn : null;
  }
  if (/^97[89]\d{10}$/u.test(isbn)) {
    const sum = Array.from(isbn).reduce(
      (total, digit, index) =>
        total + Number(digit) * (index % 2 === 0 ? 1 : 3),
      0,
    );
    return sum % 10 === 0 ? isbn : null;
  }
  return null;
}
