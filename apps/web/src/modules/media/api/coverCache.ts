import type { LegivumApiClient } from "../../../shared/api/apiClient";

// Pictures already shown in this session, so that switching views or coming
// back to a page shows them at once. Kept in memory, and only for one signed-in
// client at a time; the copies that stay on the device are in the local store.
const MOST_BYTES = 64 * 1024 * 1024;

interface Kept {
  readonly url: string;
  readonly bytes: number;
}

let owner: LegivumApiClient | null = null;
let total = 0;
// In the order they were last used.
const pictures = new Map<string, Kept>();
// The newest picture of a book by "library/entry/side", and when the server was
// last asked whether there is a newer one.
const newest = new Map<string, string>();
const asked = new Map<string, number>();
const ASK_AGAIN_MS = 60_000;

function drop(key: string, kept: Kept) {
  pictures.delete(key);
  total -= kept.bytes;
  URL.revokeObjectURL(kept.url);
}

const keyOf = (book: string, revision: string) => `${book}/${revision}`;

/** Drops every picture that is not this client's; all of them for nobody. */
export function keepPicturesFor(client: LegivumApiClient | null): void {
  if (client === owner) return;
  for (const [key, kept] of [...pictures]) drop(key, kept);
  newest.clear();
  asked.clear();
  owner = client;
}

export interface KeptPicture {
  readonly url: string;
  readonly revision: string;
}

/** The picture of that revision, or the newest here when none is named. */
export function keptPicture(
  client: LegivumApiClient,
  book: string,
  wanted?: string,
): KeptPicture | null {
  if (client !== owner) return null;
  const revision = wanted ?? newest.get(book);
  if (revision === undefined) return null;
  const key = keyOf(book, revision);
  const kept = pictures.get(key);
  if (kept === undefined) return null;
  pictures.delete(key);
  pictures.set(key, kept);
  return { url: kept.url, revision };
}

export function keepPicture(
  client: LegivumApiClient,
  book: string,
  revision: string,
  blob: Blob,
): KeptPicture {
  keepPicturesFor(client);
  newest.set(book, revision);
  const known = keptPicture(client, book, revision);
  if (known !== null) return known;
  const key = keyOf(book, revision);
  const url = URL.createObjectURL(blob);
  pictures.set(key, { url, bytes: blob.size });
  total += blob.size;
  for (const [old, kept] of [...pictures]) {
    if (total <= MOST_BYTES || old === key) break;
    drop(old, kept);
  }
  return { url, revision };
}

/** The book has no such photo any more. */
export function forgetPicture(book: string): void {
  newest.delete(book);
}

export function noteAsked(book: string): void {
  asked.set(book, Date.now());
}

export function askedJustNow(book: string): boolean {
  const at = asked.get(book);
  return at !== undefined && Math.abs(Date.now() - at) < ASK_AGAIN_MS;
}
