import {
  act,
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { useEffect, useMemo, useState } from "react";
import Dexie from "dexie";
import { afterEach, describe, expect, it, vi } from "vitest";
import { HttpResponse, http } from "msw";
import { AuthProvider, useAuth } from "../modules/identity-access";
import {
  createLegivumApiClient,
  type LegivumApiClient,
} from "../shared/api/apiClient";
import { apiWorker } from "../test/mocks/apiWorker";
import {
  authenticatedMe,
  mockAccount,
  setupStatus,
} from "../test/mocks/identityHandlers";
import { deriveLocalPartitionName } from "./dexieLocalDataStore";
import { OfflineDatabase } from "./offlineDatabase";
import { OfflineDataProvider } from "./OfflineDataProvider";
import { useLocalDataStore } from "./offlineDataContext";
import type { LibraryPullPage, LocalDataScope } from "./localDataStore";

const accountA = "01989d56-e1db-7d8f-8f38-4f4b5ec04001";
const accountB = "01989d56-e1db-7d8f-8f38-4f4b5ec04002";
const libraryId = "01989d56-e1db-7d8f-8f38-4f4b5ec04de7";
const scopeA = {
  accountId: accountA,
  instanceOrigin: "https://library.example",
};
const scopeB = {
  accountId: accountB,
  instanceOrigin: "https://library.example",
};
const scopes: LocalDataScope[] = [scopeA, scopeB];
function page(
  phase: "Baseline" | "Changes",
  name = "Current shelf",
): LibraryPullPage {
  return {
    phase,
    items:
      phase === "Baseline"
        ? [
            {
              libraryId,
              state: "Upserted",
              version: "1",
              library: {
                id: libraryId,
                name,
                description: null,
                isVisibleOnProfile: false,
                role: "Owner",
                createdAt: "2026-01-01T00:00:00Z",
                joinedAt: "2026-01-01T00:00:00Z",
              },
            },
          ]
        : [],
    nextCursor: `opaque_${crypto.randomUUID()}`,
    hasMore: phase === "Baseline",
    offlineAccessExpiresAt:
      phase === "Baseline" ? null : new Date(Date.now() + 60_000).toISOString(),
  };
}
function json(value: unknown) {
  return new Response(JSON.stringify(value), { status: 200 });
}
function client(fetch: typeof globalThis.fetch) {
  return createLegivumApiClient({ baseUrl: scopeA.instanceOrigin, fetch });
}
function staticClient(name = "Current shelf") {
  const fetch = vi.fn<typeof globalThis.fetch>((input, init) => {
    const cursor = new URL(new Request(input, init).url).searchParams.get(
      "cursor",
    );
    return Promise.resolve(
      json(page(cursor === null ? "Baseline" : "Changes", name)),
    );
  });
  return { client: client(fetch), fetch };
}
function View() {
  const { status, store, revision, leaseRevision } = useLocalDataStore();
  const [names, setNames] = useState("none");
  useEffect(() => {
    let active = true;
    if (store !== null && status === "ready") {
      void store
        .readLibraryPage(null)
        .then((page) => {
          if (active)
            setNames(
              page === null
                ? "none"
                : page.items.map((item) => item.name).join(","),
            );
        })
        .catch(() => {
          if (active) setNames("none");
        });
    }
    return () => {
      active = false;
    };
  }, [leaseRevision, revision, status, store]);
  return (
    <>
      <output aria-label="store status">{status}</output>
      <output aria-label="offline names">
        {store === null ? "none" : names}
      </output>
    </>
  );
}
function Provider({
  scope,
  api,
}: {
  scope: LocalDataScope | null;
  api: LegivumApiClient;
}) {
  return (
    <OfflineDataProvider scope={scope} client={api}>
      <View />
    </OfflineDataProvider>
  );
}
function deferred<T>() {
  let resolve: (value: T) => void = () => undefined;
  const promise = new Promise<T>((complete) => {
    resolve = complete;
  });
  return { promise, resolve };
}
afterEach(async () => {
  cleanup();
  vi.restoreAllMocks();
  const names = await Promise.all(
    scopes.map((scope) => deriveLocalPartitionName(scope)),
  );
  await Promise.all([...new Set(names)].map((name) => Dexie.delete(name)));
});

describe("library provider", () => {
  it("closes a late-opened handle without rotating a newer login fence", async () => {
    const entered = deferred<OfflineDatabase>();
    const release = deferred<undefined>();
    const closed = deferred<undefined>();
    // The original methods are invoked with an explicit receiver below.
    // eslint-disable-next-line @typescript-eslint/unbound-method
    const originalOpen = OfflineDatabase.prototype.open;
    // eslint-disable-next-line @typescript-eslint/unbound-method
    const originalClose = OfflineDatabase.prototype.close;
    const delayed: OfflineDatabase[] = [];
    let first = true;
    vi.spyOn(OfflineDatabase.prototype, "open").mockImplementation(function (
      this: OfflineDatabase,
    ) {
      const opened = originalOpen.call(this);
      if (!first) return opened;
      first = false;
      delayed.push(this);
      return opened.then(() => {
        entered.resolve(this);
        return Dexie.Promise.resolve(release.promise).then(() => this);
      });
    });
    vi.spyOn(OfflineDatabase.prototype, "close").mockImplementation(function (
      this: OfflineDatabase,
      options,
    ) {
      originalClose.call(this, options);
      if (this === delayed[0]) closed.resolve(undefined);
    });
    const old = staticClient("Old opening shelf");
    const next = staticClient("New login shelf");
    const view = render(<Provider scope={scopeA} api={old.client} />);
    const opening = await entered.promise;
    try {
      view.rerender(<Provider scope={{ ...scopeA }} api={next.client} />);
      await waitFor(() => {
        expect(screen.getByLabelText("offline names")).toHaveTextContent(
          "New login shelf",
        );
      });
      const db = new Dexie(await deriveLocalPartitionName(scopeA));
      await db.open();
      try {
        const before: unknown = await db.table("librarySync").get("libraries");
        release.resolve(undefined);
        await closed.promise;
        expect(await db.table("librarySync").get("libraries")).toEqual(before);
        expect(old.fetch).not.toHaveBeenCalled();
        expect(opening.isOpen()).toBe(false);
      } finally {
        db.close();
      }
    } finally {
      release.resolve(undefined);
    }
  });

  it("exposes an initialized partition and publishes after catch-up", async () => {
    const network = staticClient();
    render(<Provider scope={scopeA} api={network.client} />);
    await waitFor(() => {
      expect(screen.getByLabelText("store status")).toHaveTextContent("ready");
    });
    await waitFor(() => {
      expect(screen.getByLabelText("offline names")).toHaveTextContent(
        "Current shelf",
      );
    });
    expect(network.fetch).toHaveBeenCalledTimes(2);
    const name = await deriveLocalPartitionName(scopeA);
    const db = new Dexie(name);
    await db.open();
    const checkpoint: unknown = await db.table("librarySync").get("libraries");
    expect(checkpoint).toMatchObject({ phase: "Changes", hasMore: false });
    db.close();
  });

  it("continues a finite baseline beyond twenty pages", async () => {
    let requests = 0;
    const fetch: typeof globalThis.fetch = () => {
      requests += 1;
      const response = page(requests < 23 ? "Baseline" : "Changes");
      if (requests > 1 && requests < 23) response.items.splice(0);
      return Promise.resolve(json(response));
    };
    render(<Provider scope={scopeA} api={client(fetch)} />);
    await waitFor(() => {
      expect(screen.getByLabelText("offline names")).toHaveTextContent(
        "Current shelf",
      );
    });
    expect(requests).toBeGreaterThanOrEqual(23);
  });

  it("withdraws a mounted view when focus observes lease expiry", async () => {
    const at = Date.now();
    const clock = vi.spyOn(Date, "now").mockReturnValue(at);
    const network = staticClient();
    render(<Provider scope={scopeA} api={network.client} />);
    await waitFor(() => {
      expect(screen.getByLabelText("offline names")).toHaveTextContent(
        "Current shelf",
      );
    });
    clock.mockReturnValue(at + 60_000);
    network.fetch.mockRejectedValue(new TypeError("network unavailable"));
    window.dispatchEvent(new Event("focus"));
    await waitFor(() => {
      expect(screen.getByLabelText("offline names")).toHaveTextContent("none");
    });
  });

  it("discards a late response after switching account partitions", async () => {
    const entered = deferred<undefined>();
    const late = deferred<Response>();
    const first = client(() => {
      entered.resolve(undefined);
      return late.promise;
    });
    const second = staticClient("Other account shelf");
    const view = render(<Provider scope={scopeA} api={first} />);
    await entered.promise;
    view.rerender(<Provider scope={scopeB} api={second.client} />);
    await waitFor(() => {
      expect(screen.getByLabelText("offline names")).toHaveTextContent(
        "Other account shelf",
      );
    });
    late.resolve(json(page("Baseline", "Previous account canary")));
    await waitFor(() => {
      expect(screen.getByLabelText("offline names")).toHaveTextContent(
        "Other account shelf",
      );
    });
    expect(screen.getByLabelText("offline names")).not.toHaveTextContent(
      "Previous account canary",
    );
  });

  it("restarts a new same-account scope and ignores its previous request", async () => {
    const entered = deferred<undefined>();
    const late = deferred<Response>();
    const first = client(() => {
      entered.resolve(undefined);
      return late.promise;
    });
    const view = render(<Provider scope={scopeA} api={first} />);
    await entered.promise;
    const second = staticClient("New login shelf");
    view.rerender(<Provider scope={{ ...scopeA }} api={second.client} />);
    await waitFor(() => {
      expect(screen.getByLabelText("offline names")).toHaveTextContent(
        "New login shelf",
      );
    });
    late.resolve(new Response("old unauthorized", { status: 401 }));
    await waitFor(() => {
      expect(screen.getByLabelText("store status")).toHaveTextContent("ready");
    });
    expect(screen.getByLabelText("offline names")).toHaveTextContent(
      "New login shelf",
    );
  });

  it("closes its current context on an active raw-client 401", async () => {
    const fetch = vi
      .fn<typeof globalThis.fetch>()
      .mockResolvedValue(new Response("unauthorized", { status: 401 }));
    render(<Provider scope={scopeA} api={client(fetch)} />);
    await waitFor(() => {
      expect(screen.getByLabelText("store status")).toHaveTextContent("error");
    });
    expect(screen.getByLabelText("offline names")).toHaveTextContent("none");
    expect(fetch).toHaveBeenCalledTimes(1);
  });

  it("lets the actual authenticated client remove its scope on 401", async () => {
    const scope = {
      accountId: mockAccount.accountId,
      instanceOrigin: window.location.origin,
    };
    scopes.push(scope);
    const seen = vi.fn();
    const askedForSetup = vi.fn();
    apiWorker.use(
      authenticatedMe(),
      http.get("/api/v1/setup/status", () => {
        askedForSetup();
        return HttpResponse.json({ setupRequired: false });
      }),
      http.get("/api/v1/sync/libraries", () => {
        seen();
        return new HttpResponse("unauthorized HTML", { status: 401 });
      }),
    );
    function AuthenticatedScope() {
      const auth = useAuth();
      const scope = useMemo(
        () =>
          auth.status === "authenticated" && auth.account !== null
            ? {
                accountId: auth.account.accountId,
                instanceOrigin: window.location.origin,
              }
            : null,
        [auth.account, auth.status],
      );
      return (
        <OfflineDataProvider scope={scope} client={auth.apiClient}>
          <View />
        </OfflineDataProvider>
      );
    }
    render(
      <AuthProvider>
        <AuthenticatedScope />
      </AuthProvider>,
    );
    await waitFor(() => {
      expect(seen).toHaveBeenCalledTimes(1);
    });
    await waitFor(() => {
      expect(screen.getByLabelText("store status")).toHaveTextContent(
        "disabled",
      );
    });
    // Wait for the authenticated feed request and its auth callback, not initial loading.
    await waitFor(() => {
      expect(screen.getByLabelText("offline names")).toHaveTextContent("none");
    });
    // Signing out asks for the setup state; left open, the request would reach
    // the next test.
    await waitFor(() => {
      expect(askedForSetup).toHaveBeenCalled();
    });
  });
  it("keeps a new auth scope when an old authenticated request returns 401", async () => {
    scopes.push({
      accountId: mockAccount.accountId,
      instanceOrigin: window.location.origin,
    });
    apiWorker.use(authenticatedMe(), setupStatus(false));
    const originalFetch = globalThis.fetch.bind(globalThis);
    const entered = deferred<undefined>();
    const late = deferred<Response>();
    const consumed = deferred<undefined>();
    let requests = 0;
    vi.spyOn(globalThis, "fetch").mockImplementation((input, init) => {
      const request = new Request(input, init);
      const url = new URL(request.url);
      if (url.pathname !== "/api/v1/sync/libraries")
        return originalFetch(request);
      requests += 1;
      if (requests === 1) {
        entered.resolve(undefined);
        return late.promise;
      }
      return Promise.resolve(
        json(
          page(
            url.searchParams.get("cursor") === null ? "Baseline" : "Changes",
            "New login shelf",
          ),
        ),
      );
    });
    function ActualAuthScope() {
      const auth = useAuth();
      const scope = useMemo(
        () =>
          auth.status === "authenticated" && auth.account !== null
            ? {
                accountId: auth.account.accountId,
                instanceOrigin: window.location.origin,
              }
            : null,
        [auth.account, auth.status],
      );
      return (
        <>
          <output aria-label="auth status">{auth.status}</output>
          <button
            onClick={() => {
              void auth.runSessionTransition(
                () =>
                  Promise.resolve({
                    ...mockAccount,
                    csrfToken: "new-generation-csrf",
                  }),
                (session) => session,
              );
            }}
          >
            New session
          </button>
          <OfflineDataProvider scope={scope} client={auth.apiClient}>
            <View />
          </OfflineDataProvider>
        </>
      );
    }
    render(
      <AuthProvider>
        <ActualAuthScope />
      </AuthProvider>,
    );
    await entered.promise;
    fireEvent.click(screen.getByRole("button", { name: "New session" }));
    await waitFor(() => {
      expect(screen.getByLabelText("offline names")).toHaveTextContent(
        "New login shelf",
      );
    });
    const rejected = new Response("old unauthorized", { status: 401 });
    const originalText = rejected.text.bind(rejected);
    vi.spyOn(rejected, "text").mockImplementation(async () => {
      const body = await originalText();
      consumed.resolve(undefined);
      return body;
    });
    await act(async () => {
      late.resolve(rejected);
      await consumed.promise;
    });
    expect(screen.getByLabelText("auth status")).toHaveTextContent(
      "authenticated",
    );
    expect(screen.getByLabelText("store status")).toHaveTextContent("ready");
    expect(screen.getByLabelText("offline names")).toHaveTextContent(
      "New login shelf",
    );
  });
});
