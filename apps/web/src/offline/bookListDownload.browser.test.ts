import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { createLegivumApiClient } from "../shared/api/apiClient";
import { BOOK_LIST_MAX_AGE_MS, downloadBookLists } from "./bookListDownload";
import { openDexieLocalDataStore } from "./dexieLocalDataStore";
import type { LocalDataStore, OfflineBookProjection } from "./localDataStore";
import {
  deletePartitions,
  offlineLibraryId,
  seedPartition,
} from "./offlineSessionTestSupport";

const scope = {
  accountId: "01989d56-e1db-7d8f-8f38-4f4b5ec04001",
  instanceOrigin: "https://library.example",
};
let store: LocalDataStore;
let at = Date.now();

const book = (
  id: string,
  state: "Active" | "Archived" = "Active",
): OfflineBookProjection => ({
  id,
  catalogEntryId: `${id}-entry`,
  workId: `${id}-work`,
  title: `Book ${id}`,
  subtitle: null,
  isbn: null,
  format: "Print",
  medium: "Physical",
  scope: "Local",
  sharedEditionId: null,
  authors: [],
  translators: [],
  state,
  hideFromPublic: false,
  canEditMetadata: true,
  revision: 1,
  createdAt: `2026-01-0${id.slice(-1)}T00:00:00.000Z`,
});

const answers = vi.fn<(url: URL) => Response>();
const client = createLegivumApiClient({
  baseUrl: scope.instanceOrigin,
  fetch: (input) => Promise.resolve(answers(new URL((input as Request).url))),
});
const page = (
  items: readonly OfflineBookProjection[],
  nextCursor: string | null = null,
) => Response.json({ items, nextCursor });
const run = (signal = new AbortController().signal) =>
  downloadBookLists({ store, client, signal, now: () => at });
const titles = async (state: "Active" | "Archived" = "Active") =>
  (await store.readBookList(offlineLibraryId, state, at))?.items.map(
    ({ id }) => id,
  ) ?? null;

beforeEach(async () => {
  await deletePartitions();
  await seedPartition(scope);
  store = await openDexieLocalDataStore(scope);
  at = Date.now();
  answers.mockReset();
});
afterEach(async () => {
  await store.deletePartition();
});

/** Two pages of books on the shelf and one that was given away. */
function fullServer(url: URL) {
  if (url.searchParams.get("state") === "Archived")
    return page([book("a9", "Archived")]);
  return url.searchParams.get("cursor") === "next"
    ? page([book("b1")])
    : page([book("b3"), book("b2")], "next");
}

describe("saving every book", () => {
  it("follows all pages of both lists and waits before asking again", async () => {
    answers.mockImplementation(fullServer);
    await run();
    expect(await titles()).toEqual(["b3", "b2", "b1"]);
    expect(await titles("Archived")).toEqual(["a9"]);
    expect(answers).toHaveBeenCalledTimes(3);

    await run();
    expect(answers).toHaveBeenCalledTimes(3);
    at += BOOK_LIST_MAX_AGE_MS;
    await run();
    expect(answers).toHaveBeenCalledTimes(6);
  });

  it("keeps the former list when the next one breaks off", async () => {
    answers.mockImplementation(fullServer);
    await run();
    at += BOOK_LIST_MAX_AGE_MS;
    answers.mockImplementation((url) =>
      url.searchParams.has("cursor")
        ? new Response(null, { status: 500 })
        : page([book("b4")], "next"),
    );
    await run();
    expect(await titles()).toEqual(["b3", "b2", "b1"]);
  });

  it("forgets books the server no longer has", async () => {
    answers.mockImplementation(fullServer);
    await run();
    at += BOOK_LIST_MAX_AGE_MS;
    answers.mockImplementation((url) =>
      page(url.searchParams.get("state") === "Active" ? [book("b2")] : []),
    );
    await run();
    expect(await titles()).toEqual(["b2"]);
    expect(await titles("Archived")).toEqual([]);
  });

  it("does not follow a server that repeats a page, and passes over a closed library", async () => {
    answers.mockImplementation(() => page([book("b1")], "same"));
    await run();
    expect(answers).toHaveBeenCalledTimes(2);
    expect(await store.readBookListTime(offlineLibraryId, "Active")).toBeNull();

    answers.mockReset();
    answers.mockImplementation(() => new Response(null, { status: 404 }));
    await run();
    expect(answers).toHaveBeenCalledTimes(1);
  });

  it("writes nothing once the session has ended or the lease is over", async () => {
    const ended = new AbortController();
    answers.mockImplementation((url) => {
      ended.abort();
      return fullServer(url);
    });
    await run(ended.signal);
    expect(await store.readBookListTime(offlineLibraryId, "Active")).toBeNull();
    await expect(
      store.replaceBookList(
        {
          libraryId: offlineLibraryId,
          state: "Active",
          items: [book("b1")],
          fetchedAt: new Date(at).toISOString(),
        },
        at + 31 * 86_400_000,
      ),
    ).resolves.toBe(false);
  });
});

describe("reading the saved list", () => {
  it("adds what a visited page learned since, and drops archived books", async () => {
    answers.mockImplementation(fullServer);
    await run();
    await store.replaceBookPage({
      libraryId: offlineLibraryId,
      state: "Active",
      cursor: null,
      items: [book("b4"), book("b3")],
      nextCursor: "next",
      fetchedAt: new Date(at + 1_000).toISOString(),
    });
    expect(await titles()).toEqual(["b4", "b3", "b2", "b1"]);
    await store.replaceBookPage({
      libraryId: offlineLibraryId,
      state: "Archived",
      cursor: null,
      items: [book("b2", "Archived")],
      nextCursor: null,
      fetchedAt: new Date(at + 2_000).toISOString(),
    });
    expect(await titles()).toEqual(["b4", "b3", "b1"]);
    expect(await titles("Archived")).toEqual(["a9", "b2"]);
  });

  it("falls back to the first visited page and never opens after the lease", async () => {
    await store.replaceBookPage({
      libraryId: offlineLibraryId,
      state: "Active",
      cursor: null,
      items: [book("b1")],
      nextCursor: null,
      fetchedAt: new Date(at).toISOString(),
    });
    expect(await titles()).toEqual(["b1"]);
    expect(
      await store.readBookList(
        offlineLibraryId,
        "Active",
        at + 31 * 86_400_000,
      ),
    ).toBeNull();
  });
});
