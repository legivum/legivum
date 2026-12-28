// Browsers offer crypto.randomUUID, crypto.subtle and navigator.clipboard only
// on encrypted addresses and on the same computer. Legivum also runs on a home
// network without encryption, so the app uses the functions here instead; the
// linter refuses the originals.

/** A random (version 4) UUID on every address. */
export function createRandomId(): string {
  const bytes = crypto.getRandomValues(new Uint8Array(16));
  bytes[6] = 0x40 | ((bytes[6] ?? 0) & 0x0f);
  bytes[8] = 0x80 | ((bytes[8] ?? 0) & 0x3f);
  const hexadecimal = [...bytes]
    .map((value) => value.toString(16).padStart(2, "0"))
    .join("");
  return [
    hexadecimal.slice(0, 8),
    hexadecimal.slice(8, 12),
    hexadecimal.slice(12, 16),
    hexadecimal.slice(16, 20),
    hexadecimal.slice(20),
  ].join("-");
}
