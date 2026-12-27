import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { createLegivumApiClient } from "../shared/api/apiClient";
import { openDexieLocalDataStore } from "./dexieLocalDataStore";
import {
  LOCAL_PICTURE_BYTES_LIMIT,
  type LocalDataStore,
  type OfflineBookProjection,
} from "./localDataStore";
import {
  deletePartitions,
  offlineLibraryId as libraryId,
  seedPartition,
} from "./offlineSessionTestSupport";
import { downloadPictures } from "./pictureDownload";

const scope = {
  accountId: "01989d56-e1db-7d8f-8f38-4f4b5ec04001",
  instanceOrigin: "https://library.example",
};
const jpeg = (size = 5) =>
  new Response(new Uint8Array(size), {
    headers: { "Content-Type": "image/jpeg" },
  });
const answers = vi.fn<(path: string) => Response>();
const client = createLegivumApiClient({
  baseUrl: scope.instanceOrigin,
  fetch: (input) =>
    Promise.resolve(
      answers(
        new URL((input as Request).url).pathname
          .split("/catalog-entries/")
          .at(-1) ?? "",
      ),
    ),
});
let store: LocalDataStore;

const book = (
  id: string,
  change: Partial<OfflineBookProjection> = {},
): OfflineBookProjection => ({
  id,
  catalogEntryId: `${id}-entry`,
  workId: `${id}-work`,
  title: id,
  subtitle: null,
  isbn: null,
  format: "Print",
  medium: "Physical",
  scope: "Local",
  sharedEditionId: null,
  authors: [],
  translators: [],
  state: "Active",
  hideFromPublic: false,
  canEditMetadata: true,
  revision: 1,
  createdAt: "2026-01-01T00:00:00.000Z",
  hasCover: true,
  coverRevision: 3,
  spineAspect: null,
  ...change,
});
const save = (...items: OfflineBookProjection[]) =>
  store.replaceBookList({
    libraryId,
    state: "Active",
    items,
    fetchedAt: new Date().toISOString(),
  });
const run = (metered = false, signal = new AbortController().signal) =>
  downloadPictures({ store, client, signal, metered: () => metered });
const asked = () => answers.mock.calls.map(([path]) => path);
const kept = async () =>
  Object.fromEntries(await store.listPictures(libraryId));

beforeEach(async () => {
  await deletePartitions();
  await seedPartition(scope);
  store = await openDexieLocalDataStore(scope);
  answers.mockReset().mockImplementation(() => jpeg());
});
afterEach(async () => {
  await store.deletePartition();
});

describe("fetching photos for later", () => {
  it("takes what books have, once, and again when it changed", async () => {
    await save(
      book("a", { spineAspect: 0.1 }),
      book("b", { hasCover: false }),
      // Saved by an older version: nobody knows.
      book("c", { hasCover: undefined as unknown as boolean }),
    );
    await run();
    expect(asked()).toEqual([
      "a-entry/cover/content",
      "a-entry/cover/spine/content",
    ]);
    expect(await kept()).toEqual({
      "a-entry/front": "3",
      "a-entry/spine": "3",
    });

    answers.mockClear();
    await run();
    expect(asked()).toEqual([]);
    await save(book("a", { coverRevision: 4 }));
    await run();
    expect(asked()).toEqual(["a-entry/cover/content"]);
    expect(await kept()).toEqual({ "a-entry/front": "4" });
  });

  it("stops for mobile data, a failure and the end of the session", async () => {
    await save(book("a"), book("b"));
    await run(true);
    expect(asked()).toEqual([]);
    const ended = new AbortController();
    ended.abort();
    await run(false, ended.signal);
    expect(asked()).toEqual([]);
    answers.mockImplementation(() => new Response(null, { status: 503 }));
    await run();
    expect(asked()).toHaveLength(1);
    expect(await kept()).toEqual({});
  });

  it("goes past a photo that is gone or no picture", async () => {
    await save(book("a"), book("b"), book("c"));
    answers.mockImplementation((path) =>
      path.startsWith("a") ? new Response(null, { status: 404 }) : jpeg(),
    );
    await run();
    expect(Object.keys(await kept())).toEqual([
      "b-entry/front",
      "c-entry/front",
    ]);
  });
});

describe("photos in the local store", () => {
  const place = (id: string) =>
    ({ libraryId, catalogEntryId: id, side: "front" }) as const;

  it("open only while the library may be read", async () => {
    const at = Date.now();
    await store.savePicture(
      { ...place("a"), revision: "1", bytes: new ArrayBuffer(4) },
      at,
    );
    expect((await store.readPicture(place("a"), at))?.revision).toBe("1");
    expect(
      await store.readPicture(place("a"), at + 31 * 86_400_000),
    ).toBeNull();
    expect(
      await store.savePicture({
        ...place("a"),
        libraryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04fff",
        revision: "1",
        bytes: new ArrayBuffer(4),
      }),
    ).toBe(false);
  });

  it("make room by dropping what was not looked at for longest", async () => {
    const at = Date.now();
    // Three big ones do not fit together; the store counts, whatever the size.
    const big = new ArrayBuffer(Math.floor(LOCAL_PICTURE_BYTES_LIMIT / 2.5));
    for (const [index, id] of ["a", "b", "c"].entries())
      await store.savePicture(
        { ...place(id), revision: "1", bytes: big },
        at + index,
      );
    expect(await kept()).toEqual({ "b/front": "1", "c/front": "1" });
    expect(await store.readPicture(place("a"))).toBeNull();
  });

  it("go with their library, and stay when the sync starts over", async () => {
    await store.savePicture({
      ...place("a"),
      revision: "1",
      bytes: new ArrayBuffer(4),
    });
    let checkpoint = await store.readLibrarySyncCheckpoint();
    await store.resetLibrarySync(checkpoint?.revision ?? "", Date.now());
    expect(await kept()).toEqual({ "a/front": "1" });
    // The new list of libraries does not have this one any more.
    for (const phase of ["Baseline", "Changes"] as const) {
      checkpoint = await store.readLibrarySyncCheckpoint();
      await store.applyLibraryPullPage(
        checkpoint?.revision ?? "",
        {
          phase,
          items: [],
          nextCursor: `opaque_${phase}`,
          hasMore: phase === "Baseline",
          offlineAccessExpiresAt:
            phase === "Baseline"
              ? null
              : new Date(Date.now() + 3_600_000).toISOString(),
        },
        Date.now(),
      );
    }
    expect(await kept()).toEqual({});
  });
});
