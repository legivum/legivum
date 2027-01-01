import { expect, it } from "vitest";

import { LocalBackend } from "../localBackend";
import {
  createMemoryDisk,
  createMemoryStore,
  type LocalStore,
  type MemoryDisk,
} from "../localStore";
import { runScenario } from "../test/scenario";
import { checkBackup, NewerBackup } from "./backup";
import { createMemoryBackupFile } from "./backupFile";
import { crc32, DamagedFile, ZipReader, ZipWriter } from "./zip";

const nameOf = () => "backup.zip";

/** A phone with everything the scenario leaves behind, and its pictures. */
async function fullPhone() {
  const disk = createMemoryDisk();
  const backend = await LocalBackend.open(createMemoryStore(disk));
  await backend.begin();
  await runScenario((method, path, { body, png, key } = {}) =>
    backend.fetch(`https://localhost/api/v1${path}`, {
      method,
      ...(png === undefined && body === undefined
        ? {}
        : { body: png ?? JSON.stringify(body) }),
      headers: {
        "Content-Type": png === undefined ? "application/json" : "image/png",
        ...(key === undefined ? {} : { "Idempotency-Key": key }),
      },
    }),
  );
  return { disk, backend };
}

async function savedFile(backend: LocalBackend) {
  const { file, saved } = createMemoryBackupFile();
  const written = await backend.backUp(file, nameOf);
  const bytes = saved.get("backup.zip");
  if (bytes === undefined) throw new Error("Nothing was saved.");
  return { bytes, written };
}

const sourceOf = (bytes: Uint8Array<ArrayBuffer>) => ({
  size: bytes.length,
  read: (offset: number, length: number) =>
    Promise.resolve(bytes.slice(offset, offset + length)),
});

const contentOf = async ({ records, pictures }: MemoryDisk) => ({
  records: [...records.values()]
    .filter(({ collection }) => collection !== "profile")
    .map(({ collection, id, body }) => [
      collection,
      id,
      JSON.parse(body) as unknown,
    ])
    .sort((a, b) => String(a).localeCompare(String(b))),
  pictures: await Promise.all(
    [...pictures]
      .sort(([a], [b]) => a.localeCompare(b))
      .map(async ([name, blob]) => [
        name,
        crc32(new Uint8Array(await blob.arrayBuffer())),
      ]),
  ),
});

it("brings every id, record and picture to another phone", async () => {
  const { disk, backend } = await fullPhone();
  const { bytes, written } = await savedFile(backend);
  expect(written).toMatchObject({ libraries: 1, books: 9, lostPictures: 0 });
  expect(written?.pictures).toBe(disk.pictures.size);
  expect(backend.booksSinceBackup).toBe(0);

  const other = createMemoryDisk();
  const fresh = await LocalBackend.open(createMemoryStore(other));
  await fresh.restore(await checkBackup(sourceOf(bytes)));
  expect(await contentOf(other)).toEqual(await contentOf(disk));
  expect(fresh.profile?.id).toBe(backend.profile?.id);
  expect(fresh.booksSinceBackup).toBe(0);
});

it("takes the place of other books, and leaves none of their photos", async () => {
  const { disk, backend } = await fullPhone();
  const { bytes } = await savedFile(backend);
  const { disk: other, backend: mine } = await fullPhone();
  expect([...other.pictures.keys()]).not.toEqual([...disk.pictures.keys()]);
  await mine.restore(await checkBackup(sourceOf(bytes)));
  expect(await contentOf(other)).toEqual(await contentOf(disk));
  // And again from the disk, as after closing the app.
  const reopened = await LocalBackend.open(createMemoryStore(other));
  expect(reopened.profile?.id).toBe(backend.profile?.id);
  expect(reopened.counts).toEqual(backend.counts);
});

it.each([
  { version: 1, without: ["session", "note", "goal"] },
  { version: 2, without: ["note", "goal"] },
])("still reads a file of version $version", async ({ version, without }) => {
  const { backend } = await fullPhone();
  const zip = await ZipReader.open(sourceOf((await savedFile(backend)).bytes));
  const list = JSON.parse(
    new TextDecoder().decode(await zip.read("legivum.json")),
  ) as {
    version: number;
    records: { collection: string }[];
    counts: Record<string, number>;
  };
  for (const collection of without)
    expect(list.counts[collection]).toBeGreaterThan(0);
  list.version = version;
  list.records = list.records.filter((r) => !without.includes(r.collection));
  list.counts = Object.fromEntries(
    Object.entries(list.counts).filter(([name]) => !without.includes(name)),
  );
  const parts: Uint8Array<ArrayBuffer>[] = [];
  const writer = new ZipWriter((part) => {
    parts.push(part);
    return Promise.resolve();
  });
  for (const name of zip.names)
    await writer.add(
      name,
      name === "legivum.json"
        ? new TextEncoder().encode(JSON.stringify(list))
        : await zip.read(name),
    );
  await writer.finish();
  const old = new Uint8Array(await new Blob(parts).arrayBuffer());
  expect((await checkBackup(sourceOf(old))).summary.books).toBe(9);
});

it("refuses a file with any damage, and a later version", async () => {
  const { backend } = await fullPhone();
  const { bytes } = await savedFile(backend);
  const refuses = (damaged: Uint8Array<ArrayBuffer>) =>
    expect(checkBackup(sourceOf(damaged))).rejects.toBeInstanceOf(DamagedFile);
  await refuses(new Uint8Array(0));
  await refuses(bytes.slice(0, bytes.length - 1));
  await refuses(bytes.slice(0, Math.floor(bytes.length / 2)));
  await refuses(new TextEncoder().encode("not a backup, only some words"));
  // A byte here and there, in pictures, records and the list of files.
  for (let part = 1; part < 40; part += 1) {
    const changed = bytes.slice();
    const at = Math.floor((bytes.length * part) / 40);
    changed[at] = (changed[at] ?? 0) ^ 0x10;
    await expect(
      checkBackup(sourceOf(changed)).then(
        ({ summary }) => summary,
        (error: unknown) => error instanceof DamagedFile,
      ),
    ).resolves.toBe(true);
  }

  const zip = await ZipReader.open(sourceOf(bytes));
  const rewritten = async (change: (list: string) => string, drop = "") => {
    const parts: Uint8Array<ArrayBuffer>[] = [];
    const writer = new ZipWriter((part) => {
      parts.push(part);
      return Promise.resolve();
    });
    for (const name of zip.names)
      if (name === "legivum.json")
        await writer.add(
          name,
          new TextEncoder().encode(
            change(new TextDecoder().decode(await zip.read(name))),
          ),
        );
      else if (name !== drop) await writer.add(name, await zip.read(name));
    await writer.finish();
    return new Uint8Array(await new Blob(parts).arrayBuffer());
  };
  await expect(
    checkBackup(sourceOf(await rewritten((list) => list))),
  ).resolves.toBeDefined();
  await expect(
    checkBackup(
      sourceOf(
        await rewritten((list) => list.replace('"version":3', '"version":4')),
      ),
    ),
  ).rejects.toBeInstanceOf(NewerBackup);
  // Whole as a file, but a picture or a library is not in it.
  await refuses(await rewritten((list) => list, zip.names[0]));
  await refuses(
    await rewritten((list) => {
      const all = JSON.parse(list) as {
        records: { collection: string }[];
        counts: Record<string, number>;
      };
      all.records = all.records.filter((r) => r.collection !== "library");
      delete all.counts.library;
      return JSON.stringify(all);
    }),
  );
});

it("leaves the phone as it was when restoring stops halfway", async () => {
  const { backend } = await fullPhone();
  const { bytes } = await savedFile(backend);
  const disk = createMemoryDisk();
  const store = createMemoryStore(disk);
  const mine = await LocalBackend.open(store);
  await mine.begin();
  await mine.fetch("https://localhost/api/v1/libraries", {
    method: "POST",
    body: JSON.stringify({ name: "Benim", isVisibleOnProfile: false }),
    headers: { "Idempotency-Key": "01989d56-e1db-7d8f-8f38-4f4b5ec04de7" },
  });
  const before = await contentOf(disk);
  const full: LocalStore = {
    ...store,
    replaceAll: () => Promise.reject(new Error("No room.")),
  };
  const failing = await LocalBackend.open(full);
  await expect(
    failing.restore(await checkBackup(sourceOf(bytes))),
  ).rejects.toThrow("No room.");
  expect(await contentOf(disk)).toEqual(before);
});

it("saves the books even when the phone lost a photo", async () => {
  const { disk, backend } = await fullPhone();
  const [name = ""] = disk.pictures.keys();
  disk.pictures.delete(name);
  const { bytes, written } = await savedFile(backend);
  expect(written?.lostPictures).toBe(1);
  expect((await checkBackup(sourceOf(bytes))).summary.books).toBe(9);
});

it("is not counted as saved when no place was chosen", async () => {
  const { backend } = await fullPhone();
  const { file } = createMemoryBackupFile();
  expect(
    await backend.backUp(
      { ...file, save: () => Promise.resolve(false) },
      nameOf,
    ),
  ).toBeNull();
  expect(backend.booksSinceBackup).toBe(9);
});
