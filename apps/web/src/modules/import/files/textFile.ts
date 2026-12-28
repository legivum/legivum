/**
 * Files are UTF-8, but a spreadsheet on a Turkish computer may have saved one
 * in the old Windows encoding, which is never valid UTF-8 once it has a "ş".
 */
export function decodeText(bytes: ArrayBuffer): string {
  try {
    return new TextDecoder("utf-8", { fatal: true }).decode(bytes);
  } catch {
    return new TextDecoder("windows-1254").decode(bytes);
  }
}
