import type { LegivumApiClient } from "../../../shared/api/apiClient";

// Pictures already fetched in this session, so that switching views or coming
// back to a page does not fetch them again. Kept in memory only, and only for
// one signed-in client at a time.
const MOST_BYTES = 64 * 1024 * 1024;

interface Kept {
  readonly url: string;
  readonly bytes: number;
}

let owner: LegivumApiClient | null = null;
let total = 0;
// In the order they were last used.
const pictures = new Map<string, Kept>();

function drop(key: string, kept: Kept) {
  pictures.delete(key);
  total -= kept.bytes;
  URL.revokeObjectURL(kept.url);
}

/** Drops every picture that is not this client's; all of them for nobody. */
export function keepPicturesFor(client: LegivumApiClient | null): void {
  if (client === owner) return;
  for (const [key, kept] of [...pictures]) drop(key, kept);
  owner = client;
}

export function keptPicture(
  client: LegivumApiClient,
  key: string,
): string | null {
  if (client !== owner) return null;
  const kept = pictures.get(key);
  if (kept === undefined) return null;
  pictures.delete(key);
  pictures.set(key, kept);
  return kept.url;
}

export function keepPicture(
  client: LegivumApiClient,
  key: string,
  blob: Blob,
): string {
  keepPicturesFor(client);
  const known = keptPicture(client, key);
  if (known !== null) return known;
  const url = URL.createObjectURL(blob);
  pictures.set(key, { url, bytes: blob.size });
  total += blob.size;
  for (const [old, kept] of [...pictures]) {
    if (total <= MOST_BYTES || old === key) break;
    drop(old, kept);
  }
  return url;
}
