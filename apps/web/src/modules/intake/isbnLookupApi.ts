import type { LegivumApiClient } from "../../shared/api/apiClient";
import type { components } from "../../shared/api/generated/schema";

export type IsbnIntakeCandidate = components["schemas"]["IsbnIntakeCandidate"];

export type IsbnLookupOutcome =
  | { readonly kind: "found"; readonly candidate: IsbnIntakeCandidate }
  | { readonly kind: "not-found" | "unavailable" | "invalid" | "network" };

export async function lookupIsbn(
  client: LegivumApiClient,
  isbn: string,
): Promise<IsbnLookupOutcome> {
  try {
    const { data, response } = await client.GET("/api/v1/intake/isbn/{isbn}", {
      params: { path: { isbn } },
    });
    if (data !== undefined) {
      if (data.status === "Found" && data.candidate !== null) {
        return { kind: "found", candidate: data.candidate };
      }
      return {
        kind: data.status === "Unavailable" ? "unavailable" : "not-found",
      };
    }
    return { kind: response.status === 400 ? "invalid" : "network" };
  } catch {
    return { kind: "network" };
  }
}

/** A catalogue by the name its own people use. */
export const sourceName = (provider: string) =>
  provider === "OpenLibrary" ? "Open Library" : provider;

export function canonicalizeIsbn(value: string): string | null {
  const canonical = value.replaceAll(" ", "").replaceAll("-", "").toUpperCase();
  if (canonical.length === 10) {
    let total = 0;
    for (let index = 0; index < canonical.length; index += 1) {
      const character = canonical[index];
      const digit = index === 9 && character === "X" ? 10 : Number(character);
      if (
        !Number.isInteger(digit) ||
        digit < 0 ||
        digit > 10 ||
        (digit === 10 && index !== 9)
      ) {
        return null;
      }
      total += (10 - index) * digit;
    }
    return total % 11 === 0 ? canonical : null;
  }
  if (
    canonical.length !== 13 ||
    (!canonical.startsWith("978") && !canonical.startsWith("979")) ||
    !/^\d{13}$/u.test(canonical)
  ) {
    return null;
  }
  let total = 0;
  for (let index = 0; index < 12; index += 1) {
    total += Number(canonical[index]) * (index % 2 === 0 ? 1 : 3);
  }
  return (10 - (total % 10)) % 10 === Number(canonical[12]) ? canonical : null;
}

/** The same book may carry its number in the older, shorter form. */
export function sameIsbn(left: string | null, right: string | null): boolean {
  const number = left === null ? null : asIsbn13(left);
  return number !== null && right !== null && number === asIsbn13(right);
}

function asIsbn13(value: string): string | null {
  const canonical = canonicalizeIsbn(value);
  if (canonical?.length !== 10) return canonical;
  const digits = `978${canonical.slice(0, 9)}`;
  const total = Array.from(digits).reduce(
    (sum, digit, index) => sum + Number(digit) * (index % 2 === 0 ? 1 : 3),
    0,
  );
  return `${digits}${String((10 - (total % 10)) % 10)}`;
}
