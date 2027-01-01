import type { LocalCollection, LocalRecord, LocalStore } from "../localStore";
import { isId } from "../rules";
import type { BackupFile } from "./backupFile";
import { DamagedFile, ZipReader, ZipWriter, type ByteSource } from "./zip";

// What a backup looks like inside: `legivum.json` with every record, and one
// file for each picture. Anything that changes its meaning raises the version,
// and the app keeps reading the older ones.
const FORMAT = "legivum-phone-backup";
// 2: sessions of reading. 3: notes and goals.
const VERSION = 3;
const LIST = "legivum.json";
const pictureFile = (name: string) => `pictures/${name}.jpg`;

/** Written by a later version of the app, which knows more than this one. */
export class NewerBackup extends Error {}

export interface BackupSummary {
  readonly savedAt: string;
  readonly libraries: number;
  readonly books: number;
  readonly pictures: number;
}

export interface WrittenBackup extends BackupSummary {
  /** Pictures the phone itself could no longer read; the file is without them. */
  readonly lostPictures: number;
}

export interface CheckedBackup {
  readonly summary: BackupSummary;
  readonly records: readonly LocalRecord[];
  readonly pictures: readonly string[];
  readonly picture: (name: string) => Promise<Blob>;
}

export type Progress = (done: number, all: number) => void;

interface Listed {
  readonly format: string;
  readonly version: number;
  readonly savedAt: string;
  readonly counts: Readonly<Record<string, number>>;
  readonly records: readonly {
    readonly collection: LocalCollection;
    readonly id: string;
    readonly body: Readonly<Record<string, unknown>>;
  }[];
}

type Body = Readonly<Record<string, unknown>>;

/** The pictures that the covers name. */
export const pictureNames = (records: readonly LocalRecord[]): string[] =>
  records
    .filter(({ collection }) => collection === "cover")
    .flatMap(({ body }) => {
      const { front, spine } = JSON.parse(body) as Body;
      return [front, spine].flatMap((picture) =>
        picture === null || picture === undefined
          ? []
          : [String((picture as Body).name)],
      );
    });

const countOf = (records: readonly { readonly collection: string }[]) => {
  const counts: Record<string, number> = {};
  for (const { collection } of records)
    counts[collection] = (counts[collection] ?? 0) + 1;
  return counts;
};

const summaryOf = (
  savedAt: string,
  records: readonly LocalRecord[],
  pictures: readonly string[],
): BackupSummary => {
  const counts = countOf(records);
  return {
    savedAt,
    libraries: counts.library ?? 0,
    books: counts.book ?? 0,
    pictures: pictures.length,
  };
};

/** Writes everything into the working file and reads it back to be sure. */
export async function writeBackup(
  store: LocalStore,
  file: BackupFile,
  savedAt: string,
  onProgress: Progress = () => undefined,
): Promise<WrittenBackup> {
  // How far a copying to a server has come says nothing about the books.
  const all = (await store.load()).filter(({ collection }) =>
    COLLECTIONS.includes(collection),
  );
  const wanted = pictureNames(all);
  await file.begin();
  const zip = new ZipWriter((bytes) => file.append(bytes));
  const lost = new Set<string>();
  for (const [index, name] of wanted.entries()) {
    const picture = await store.readPicture(name);
    // One unreadable photo must not keep every book out of the backup.
    if (picture === null) lost.add(name);
    else
      await zip.add(
        pictureFile(name),
        new Uint8Array(await picture.arrayBuffer()),
      );
    onProgress(index + 1, wanted.length * 2);
  }
  const records = lost.size === 0 ? all : all.map(withoutPictures(lost));
  const pictures = pictureNames(records);
  const listed: Listed = {
    format: FORMAT,
    version: VERSION,
    savedAt,
    counts: { ...countOf(records), picture: pictures.length },
    records: records.map(({ collection, id, body }) => ({
      collection,
      id,
      body: JSON.parse(body) as Body,
    })),
  };
  await zip.add(LIST, new TextEncoder().encode(JSON.stringify(listed)));
  await zip.finish();
  const checked = await checkBackup(await file.open(), (done) => {
    onProgress(wanted.length + done, wanted.length * 2);
  });
  return { ...checked.summary, lostPictures: lost.size };
}

const withoutPictures =
  (lost: ReadonlySet<string>) =>
  (record: LocalRecord): LocalRecord => {
    if (record.collection !== "cover") return record;
    const cover = JSON.parse(record.body) as Body;
    const kept = (picture: unknown) =>
      picture === null || lost.has(String((picture as Body).name))
        ? null
        : picture;
    return {
      ...record,
      body: JSON.stringify({
        ...cover,
        front: kept(cover.front),
        spine: kept(cover.spine),
      }),
    };
  };

/**
 * Reads all of a file and refuses it unless nothing is missing: every record
 * and picture is there, undamaged, and what they say about each other holds.
 */
export async function checkBackup(
  source: ByteSource,
  onProgress: Progress = () => undefined,
): Promise<CheckedBackup> {
  const zip = await ZipReader.open(source);
  const listed = readList(await zip.read(LIST));
  const records = listed.records.map(({ collection, id, body }) => ({
    collection,
    id,
    body: JSON.stringify(body),
  }));
  checkRecords(listed);
  const pictures = pictureNames(records);
  const files = zip.names.filter((name) => name !== LIST);
  if (
    listed.counts.picture !== pictures.length ||
    files.length !== pictures.length ||
    new Set(pictures).size !== pictures.length ||
    !pictures.every(isId)
  )
    throw new DamagedFile("The pictures do not fit the books.");
  for (const [index, name] of pictures.entries()) {
    const bytes = await zip.read(pictureFile(name));
    if (bytes[0] !== 0xff || bytes[1] !== 0xd8)
      throw new DamagedFile("A picture is not a picture.");
    onProgress(index + 1, pictures.length);
  }
  return {
    summary: summaryOf(listed.savedAt, records, pictures),
    records,
    pictures,
    picture: async (name) =>
      new Blob([await zip.read(pictureFile(name))], { type: "image/jpeg" }),
  };
}

function readList(bytes: Uint8Array<ArrayBuffer>): Listed {
  let listed: Partial<Listed> | null;
  try {
    listed = JSON.parse(new TextDecoder().decode(bytes)) as typeof listed;
  } catch {
    throw new DamagedFile("The list of books cannot be read.");
  }
  if (listed?.format !== FORMAT || typeof listed.version !== "number")
    throw new DamagedFile("This is not a Legivum backup.");
  if (listed.version > VERSION) throw new NewerBackup();
  if (
    !Array.isArray(listed.records) ||
    typeof listed.savedAt !== "string" ||
    Number.isNaN(Date.parse(listed.savedAt)) ||
    typeof listed.counts !== "object"
  )
    throw new DamagedFile("The list of books is incomplete.");
  return listed as Listed;
}

const COLLECTIONS: readonly LocalCollection[] = [
  "profile",
  "library",
  "book",
  "location",
  "cover",
  "request",
  "reading",
  "rating",
  "list",
  "wanted",
  "session",
  "note",
  "goal",
];

/** Each record is there once, and points only to records that are there too. */
function checkRecords({ records, counts }: Listed): void {
  const fail = (): never => {
    throw new DamagedFile("The records do not fit together.");
  };
  const found = countOf(records);
  const ids = new Map<string, Set<string>>();
  for (const { collection, id, body } of records) {
    if (!COLLECTIONS.includes(collection) || !isId(id) || body.id !== id)
      fail();
    const known = ids.get(collection) ?? new Set();
    if (known.has(id)) fail();
    ids.set(collection, known.add(id));
  }
  for (const collection of COLLECTIONS)
    if ((counts[collection] ?? 0) !== (found[collection] ?? 0)) fail();
  if (found.profile !== 1) fail();
  const entries = new Set<unknown>();
  const has = (collection: LocalCollection, id: unknown) =>
    typeof id === "string" && ids.get(collection)?.has(id) === true;
  for (const { collection, body } of records) {
    if (collection === "book") {
      const edition = body.edition as Body | undefined;
      if (
        !has("library", body.libraryId) ||
        (body.locationId !== null && !has("location", body.locationId)) ||
        typeof edition?.title !== "string"
      )
        fail();
      entries.add(edition?.catalogEntryId);
    }
    if (
      collection === "location" &&
      (!has("library", body.libraryId) ||
        (body.parentLocationId !== null &&
          !has("location", body.parentLocationId)))
    )
      fail();
    if (collection === "reading" && !Array.isArray(body.attempts)) fail();
  }
  for (const { collection, id } of records)
    if (collection === "cover" && !entries.has(id)) fail();
}

/**
 * Puts a checked backup in the place of what is on the phone. The new pictures
 * come first and the old ones go last, and the records change in one step: if
 * the phone goes out in the middle, it has either all of the old or all of the
 * new.
 */
export async function restoreBackup(
  store: LocalStore,
  backup: CheckedBackup,
  onProgress: Progress = () => undefined,
): Promise<void> {
  const before = new Set(pictureNames(await store.load()));
  const written: string[] = [];
  try {
    for (const [index, name] of backup.pictures.entries()) {
      // A picture never changes, so one of the same name is the same.
      if (!before.has(name)) {
        written.push(name);
        await store.writePicture(name, await backup.picture(name));
      }
      onProgress(index + 1, backup.pictures.length);
    }
    await store.replaceAll(backup.records);
  } catch (error) {
    for (const name of written)
      await store.deletePicture(name).catch(() => undefined);
    throw error;
  }
  const kept = new Set(backup.pictures);
  for (const name of before)
    if (!kept.has(name)) await store.deletePicture(name).catch(() => undefined);
}
