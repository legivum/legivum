import { cleanup, render, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { openDexieLocalDataStore } from "../../../offline/dexieLocalDataStore";
import type { LocalDataStore } from "../../../offline/localDataStore";
import { OfflineDataContext } from "../../../offline/offlineDataContext";
import {
  deletePartitions,
  offlineLibraryId as libraryId,
  seedPartition,
} from "../../../offline/offlineSessionTestSupport";
import { createLegivumApiClient } from "../../../shared/api/apiClient";
import { keepPicturesFor } from "../api/coverCache";
import { PrivateBookCover, type KnownPhoto } from "./PrivateBookCover";

const catalogEntryId = "22222222-2222-7222-8222-222222222222";
const scope = {
  accountId: "01989d56-e1db-7d8f-8f38-4f4b5ec04001",
  instanceOrigin: "https://library.example",
};
const place = { libraryId, catalogEntryId, side: "front" as const };
const bytes = (mark: number) =>
  new Uint8Array([0xff, 0xd8, mark, 0xff, 0xd9]).buffer;

// A server with one photo; `revision: null` has none, "away" answers nothing.
const server = { revision: 1 as number | null | "away", asked: [] as string[] };
const client = () =>
  createLegivumApiClient({
    baseUrl: window.location.origin,
    fetch: (input) => {
      const isContent = new Request(input).url.endsWith("/content");
      server.asked.push(isContent ? "content" : "cover");
      const { revision } = server;
      if (revision === "away") return Promise.reject(new TypeError("Away"));
      return Promise.resolve(
        isContent
          ? new Response(bytes(revision ?? 0), {
              headers: { "Content-Type": "image/jpeg" },
            })
          : Response.json({
              revision: revision ?? 9,
              present: revision !== null,
              canEdit: true,
              width: 1,
              height: 1,
            }),
      );
    },
  });

let store: LocalDataStore;
beforeEach(async () => {
  await deletePartitions();
  await seedPartition(scope);
  store = await openDexieLocalDataStore(scope);
  server.revision = 1;
  server.asked = [];
});
afterEach(async () => {
  cleanup();
  keepPicturesFor(null);
  vi.restoreAllMocks();
  await store.deletePartition();
});

function open(
  reader = client(),
  { known, offline = false }: { known?: KnownPhoto; offline?: boolean } = {},
) {
  const view = render(
    <OfflineDataContext value={{ status: "ready", store }}>
      <PrivateBookCover
        client={reader}
        libraryId={libraryId}
        catalogEntryId={catalogEntryId}
        refreshVersion={0}
        offline={offline}
        known={known}
      />
    </OfflineDataContext>,
  );
  return {
    ...view,
    image: () => view.container.querySelector("img"),
    mark: async () => {
      const src = view.container.querySelector("img")?.src;
      if (src === undefined) return null;
      return new Uint8Array(await (await fetch(src)).arrayBuffer())[2];
    },
  };
}
/** As closing and opening the app: memory is gone, the device is not. */
function restart() {
  cleanup();
  keepPicturesFor(null);
  server.asked = [];
}

describe("covers kept on the device", () => {
  it("are fetched once and shown after a restart, also without the server", async () => {
    const first = open();
    await waitFor(async () => {
      expect((await store.readPicture(place))?.revision).toBe("1");
    });
    expect(await first.mark()).toBe(1);

    restart();
    server.revision = "away";
    const again = open();
    await waitFor(() => {
      expect(again.image()).not.toBeNull();
    });
    expect(await again.mark()).toBe(1);
    expect(server.asked).toEqual(["cover"]);

    restart();
    const offline = open(client(), { offline: true });
    await waitFor(() => {
      expect(offline.image()).not.toBeNull();
    });
    expect(server.asked).toEqual([]);
  });

  it("are not fetched again while they are the newest", async () => {
    open();
    await waitFor(async () => {
      expect(await store.readPicture(place)).not.toBeNull();
    });
    restart();
    const known = open(client(), { known: { present: true, revision: 1 } });
    await waitFor(() => {
      expect(known.image()).not.toBeNull();
    });
    expect(server.asked).toEqual([]);
  });

  it("stay on screen until a newer one is here, and go with the photo", async () => {
    await store.savePicture({ ...place, revision: "1", bytes: bytes(1) });
    server.revision = 2;
    const view = open();
    await waitFor(async () => {
      expect(await view.mark()).toBe(2);
    });
    await waitFor(async () => {
      expect((await store.readPicture(place))?.revision).toBe("2");
    });

    restart();
    server.revision = null;
    const gone = open();
    await waitFor(async () => {
      expect(await store.readPicture(place)).toBeNull();
    });
    expect(gone.image()).toBeNull();
  });

  it("appear with the page when they were shown before, without a question", async () => {
    const reader = client();
    const first = open(reader);
    await waitFor(() => {
      expect(first.image()).not.toBeNull();
    });
    first.unmount();
    server.asked = [];
    const next = open(reader);
    expect(next.image()).not.toBeNull();
    expect(next.image()).toHaveAttribute("decoding", "sync");
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(server.asked).toEqual([]);
  });

  it("do not matter to the page when the device refuses them", async () => {
    vi.spyOn(store, "readPicture").mockRejectedValue(new Error("closed"));
    vi.spyOn(store, "savePicture").mockResolvedValue(false);
    const view = open();
    await waitFor(() => {
      expect(view.image()).not.toBeNull();
    });
  });
});
