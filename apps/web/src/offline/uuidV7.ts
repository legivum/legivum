export type FillRandomBytes = (
  bytes: Uint8Array<ArrayBuffer>,
) => Uint8Array<ArrayBuffer>;

const MAX_UUID_TIMESTAMP = 0xffff_ffff_ffff;

export function createUuidV7(
  timestamp = Date.now(),
  fillRandomBytes: FillRandomBytes = (bytes) => crypto.getRandomValues(bytes),
): string {
  if (
    !Number.isSafeInteger(timestamp) ||
    timestamp < 0 ||
    timestamp > MAX_UUID_TIMESTAMP
  ) {
    throw new Error("Invalid UUIDv7 timestamp.");
  }

  const bytes = fillRandomBytes(new Uint8Array(16));
  if (bytes.length !== 16) {
    throw new Error("Invalid UUIDv7 random source.");
  }

  let remainingTimestamp = timestamp;
  for (let index = 5; index >= 0; index -= 1) {
    bytes[index] = remainingTimestamp & 0xff;
    remainingTimestamp = Math.floor(remainingTimestamp / 256);
  }
  bytes[6] = 0x70 | ((bytes[6] ?? 0) & 0x0f);
  bytes[8] = 0x80 | ((bytes[8] ?? 0) & 0x3f);

  const hexadecimal = [...bytes]
    .map((value) => value.toString(16).padStart(2, "0"))
    .join("");
  return `${hexadecimal.slice(0, 8)}-${hexadecimal.slice(8, 12)}-${hexadecimal.slice(12, 16)}-${hexadecimal.slice(16, 20)}-${hexadecimal.slice(20)}`;
}
