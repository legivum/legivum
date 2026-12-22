import { act, cleanup, render, waitFor } from "@testing-library/react";
import { delay, HttpResponse, http } from "msw";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import {
  deferred,
  deletePartitions,
  partitionNames,
  readPendingInput,
  seedPartition,
} from "../../../offline/offlineSessionTestSupport";
import { createSessionRecords } from "../../../offline/sessionHint";
import { withSessionLock } from "../../../offline/sessionLock";
import { apiWorker } from "../../../test/mocks/apiWorker";
import {
  authenticatedMe,
  loginSucceeds,
  logoutAnswers,
  logoutSucceeds,
  meAnswers,
  mockAccount,
  setupCompletes,
  setupStatus,
  unauthenticatedMe,
  unreachableMe,
} from "../../../test/mocks/identityHandlers";
import { AuthProvider } from "./AuthProvider";
import { resetSetupTokenForTesting } from "./setupToken";
import { useAuth, type AuthContextValue } from "./authContext";

const accountA = "01989d56-e1db-7d8f-8f38-4f4b5ec04001";
const accountB = "01989d56-e1db-7d8f-8f38-4f4b5ec04002";
const scopeA = {
  accountId: accountA,
  instanceOrigin: window.location.origin,
};
const records = createSessionRecords(
  window.localStorage,
  window.location.origin,
);
const hintA = { accountId: accountA, username: "Reader", verifiedAt: 1 };

function start(
  props: Omit<Parameters<typeof AuthProvider>[0], "children"> = {},
) {
  const seen: { auth: AuthContextValue | null } = { auth: null };
  function Probe() {
    const auth = useAuth();
    seen.auth = auth;
    return null;
  }
  render(
    <AuthProvider {...props}>
      <Probe />
    </AuthProvider>,
  );
  return () => {
    if (seen.auth === null) throw new Error("The provider did not render.");
    return seen.auth;
  };
}

function markRevocation() {
  records.writePendingRevocation({ accountId: accountA, requestedAt: 1 });
}

// Files share one origin, and other suites leave their partitions behind.
beforeEach(deletePartitions);
afterEach(async () => {
  cleanup();
  await deletePartitions();
});

describe("cold start", () => {
  it("opens saved data offline while its lease is valid", async () => {
    await seedPartition(scopeA);
    records.writeHint(hintA);
    apiWorker.use(unreachableMe());
    const auth = start();
    await waitFor(() => {
      expect(auth().status).toBe("authenticated");
    });
    expect(auth().sessionVerification).toBe("offline-unverified");
    expect(auth().account).toEqual({
      accountId: accountA,
      username: "Reader",
      isInstanceAdmin: false,
    });
    expect(records.readHint()).toEqual(hintA);
    // No CSRF token: a server mutation cannot even be started.
    await expect(
      auth().apiClient.POST("/api/v1/libraries", {
        body: { name: "x", description: null },
      } as never),
    ).rejects.toThrow(/cannot be started/u);
  });

  it.each([
    ["no partition exists", async () => Promise.resolve()],
    [
      "the lease has ended",
      async () => {
        await seedPartition(scopeA, {
          at: Date.now() - 10_000,
          expiresAt: Date.now() - 1_000,
        });
      },
    ],
    [
      "the clock went back",
      async () => {
        await seedPartition(scopeA, {
          at: Date.now() + 600_000,
          expiresAt: Date.now() + 3_600_000,
        });
      },
    ],
    [
      "the data was deleted",
      async () => {
        records.writeErased({
          partitionName: await seedPartition(scopeA),
          state: "erased",
          nonce: "n",
          updatedAt: 1,
        });
      },
    ],
  ])("shows the error state offline when %s", async (_, prepare) => {
    await prepare();
    const before = await partitionNames();
    records.writeHint(hintA);
    apiWorker.use(unreachableMe());
    const auth = start();
    await waitFor(() => {
      expect(auth().status).toBe("error");
    });
    expect(auth().account).toBeNull();
    expect(records.readHint()).toEqual(hintA);
    expect(await partitionNames()).toEqual(before);
  });

  it("does not open saved data when the server answers with an error", async () => {
    await seedPartition(scopeA);
    records.writeHint(hintA);
    apiWorker.use(meAnswers(500));
    const auth = start();
    await waitFor(() => {
      expect(auth().status).toBe("error");
    });
    expect(records.readHint()).toEqual(hintA);
  });

  it("shows the error state offline without a hint", async () => {
    await seedPartition(scopeA);
    apiWorker.use(unreachableMe());
    const auth = start();
    await waitFor(() => {
      expect(auth().status).toBe("error");
    });
  });

  it("records a confirmed session and never its CSRF token", async () => {
    apiWorker.use(authenticatedMe());
    const auth = start({ now: () => 42 });
    await waitFor(() => {
      expect(records.readHint()).toEqual({
        accountId: mockAccount.accountId,
        username: mockAccount.username,
        verifiedAt: 42,
      });
    });
    expect(auth().sessionVerification).toBe("verified");
    expect(auth().sessionNotice).toBeNull();
    expect(JSON.stringify(Object.entries(window.localStorage))).not.toContain(
      mockAccount.csrfToken,
    );
  });

  it("switches to the account the server confirms", async () => {
    records.writeHint(hintA);
    apiWorker.use(authenticatedMe({ accountId: accountB as never }));
    const auth = start();
    await waitFor(() => {
      expect(auth().account?.accountId).toBe(accountB);
    });
    expect(auth().sessionNotice).toBe("account-switched");
    await waitFor(() => {
      expect(records.readHint()?.accountId).toBe(accountB);
    });
  });

  it.each([
    [false, "unauthenticated"],
    [true, "setup-required"],
  ])(
    "forgets a rejected session (setup required: %s)",
    async (required, status) => {
      const name = await seedPartition(scopeA);
      records.writeHint(hintA);
      apiWorker.use(unauthenticatedMe(), setupStatus(required));
      const auth = start();
      await waitFor(() => {
        expect(auth().status).toBe(status);
      });
      expect(records.readHint()).toBeNull();
      expect(await partitionNames()).toEqual([name]);
    },
  );

  it("writes no hint for the deleted account but does for another", async () => {
    records.writeErased({
      partitionName: await seedPartition(scopeA),
      state: "erased",
      nonce: "n",
      updatedAt: 1,
    });
    apiWorker.use(authenticatedMe({ accountId: accountA as never }));
    const first = start();
    await waitFor(() => {
      expect(first().status).toBe("authenticated");
    });
    // The marker comparison is asynchronous; the session lock orders nothing
    // here, so wait for the lazy module both paths load.
    await import("../../../offline/libraryPullRuntime");
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(records.readHint()).toBeNull();
    cleanup();

    apiWorker.use(authenticatedMe({ accountId: accountB as never }));
    start();
    await waitFor(() => {
      expect(records.readHint()?.accountId).toBe(accountB);
    });
    expect(records.readErased()).not.toBeNull();
  });
});

describe("a session waiting to be revoked", () => {
  it.each([
    ["the server is unreachable", unreachableMe()],
    ["the server fails", meAnswers(500)],
  ])("stays signed out while %s", async (_, me) => {
    await seedPartition(scopeA);
    records.writeHint(hintA);
    markRevocation();
    apiWorker.use(me);
    const auth = start();
    await waitFor(() => {
      expect(auth().status).toBe("unauthenticated");
    });
    expect(auth().pendingRevocation).toBe("pending");
    expect(records.readPendingRevocation()).not.toBeNull();
  });

  it("revokes whichever session the cookie holds, with its own token", async () => {
    markRevocation();
    const tokens: (string | null)[] = [];
    apiWorker.use(
      authenticatedMe({
        accountId: accountB as never,
        csrfToken: "fresh-token" as never,
      }),
      logoutSucceeds((token) => tokens.push(token)),
      setupStatus(false),
    );
    const auth = start();
    await waitFor(() => {
      expect(auth().status).toBe("unauthenticated");
    });
    expect(tokens).toEqual(["fresh-token"]);
    expect(records.readPendingRevocation()).toBeNull();
    expect(auth().pendingRevocation).toBe("none");
  });

  it("is settled by a rejected cookie", async () => {
    markRevocation();
    apiWorker.use(unauthenticatedMe(), setupStatus(false));
    const auth = start();
    await waitFor(() => {
      expect(auth().status).toBe("unauthenticated");
    });
    expect(records.readPendingRevocation()).toBeNull();
  });

  it("retries a rejected token once, then keeps waiting", async () => {
    markRevocation();
    let attempts = 0;
    apiWorker.use(
      authenticatedMe(),
      http.post("/api/v1/auth/logout", () => {
        attempts += 1;
        return new HttpResponse(null, { status: 400 });
      }),
    );
    const auth = start();
    await waitFor(() => {
      expect(auth().status).toBe("unauthenticated");
    });
    expect(attempts).toBe(2);
    expect(records.readPendingRevocation()).not.toBeNull();
  });

  it("blocks every way to start a session until it is revoked", async () => {
    markRevocation();
    apiWorker.use(unreachableMe());
    const auth = start();
    await waitFor(() => {
      expect(auth().pendingRevocation).toBe("pending");
    });
    // Unhandled requests fail the test, so none of these may reach a login.
    await act(async () => {
      expect(await auth().signIn("Reader", "password")).toBe(
        "revocation-pending",
      );
    });
    let requested = false;
    await act(async () => {
      expect(
        await auth().runSessionTransition(
          () => {
            requested = true;
            return Promise.resolve(mockAccount);
          },
          (account) => account,
        ),
      ).toEqual({ kind: "revocation-pending" });
    });
    expect(requested).toBe(false);
    expect(auth().status).toBe("unauthenticated");

    apiWorker.use(authenticatedMe(), logoutSucceeds(), loginSucceeds());
    records.writeErased({
      partitionName: "legivum-offline-x",
      state: "erased",
      nonce: "n",
      updatedAt: 1,
    });
    await act(async () => {
      expect(await auth().signIn("Reader", "password")).toBe("authenticated");
    });
    expect(auth().status).toBe("authenticated");
    expect(records.readErased()).toBeNull();
    expect(records.readHint()?.accountId).toBe(mockAccount.accountId);
  });

  it("retries once per wake-up while the app stays open", async () => {
    markRevocation();
    apiWorker.use(unreachableMe());
    const auth = start();
    await waitFor(() => {
      expect(auth().pendingRevocation).toBe("pending");
    });
    const release = deferred();
    let logouts = 0;
    apiWorker.use(
      authenticatedMe(),
      http.post("/api/v1/auth/logout", async () => {
        logouts += 1;
        await release.promise;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    act(() => {
      window.dispatchEvent(new Event("online"));
      window.dispatchEvent(new Event("online"));
    });
    await waitFor(() => {
      expect(logouts).toBe(1);
    });
    release.resolve();
    await waitFor(() => {
      expect(auth().pendingRevocation).toBe("none");
    });
    expect(logouts).toBe(1);
    expect(records.readPendingRevocation()).toBeNull();
  });
});

describe("sign-out", () => {
  async function signedIn() {
    apiWorker.use(authenticatedMe({ accountId: accountA as never }));
    const auth = start();
    await waitFor(() => {
      expect(records.readHint()).not.toBeNull();
    });
    return auth;
  }

  it("keeps saved data after the server confirms", async () => {
    const name = await seedPartition(scopeA);
    const before = await readPendingInput(name);
    const auth = await signedIn();
    apiWorker.use(logoutSucceeds());
    await act(async () => {
      expect(await auth().signOut()).toBe("success");
    });
    expect(auth().status).toBe("unauthenticated");
    expect(records.readHint()).toBeNull();
    expect(records.readPendingRevocation()).toBeNull();
    expect(await readPendingInput(name)).toBe(before);
  });

  it.each([
    ["500", logoutAnswers(500)],
    ["503", logoutAnswers(503)],
    ["400 twice", logoutAnswers(400)],
    [
      "a network failure",
      http.post("/api/v1/auth/logout", () => HttpResponse.error()),
    ],
  ])("signs out on this device after %s", async (_, logout) => {
    const auth = await signedIn();
    apiWorker.use(logout);
    await act(async () => {
      expect(await auth().signOut()).toBe("local");
    });
    expect(auth().status).toBe("unauthenticated");
    expect(auth().sessionNotice).toBe("local-sign-out");
    expect(records.readHint()).toBeNull();
    expect(records.readPendingRevocation()?.accountId).toBe(accountA);
  });

  it("ends the session once however often it is asked", async () => {
    const auth = await signedIn();
    let logouts = 0;
    apiWorker.use(
      logoutSucceeds(() => {
        logouts += 1;
      }),
    );
    await act(async () => {
      expect(await Promise.all([auth().signOut(), auth().signOut()])).toEqual([
        "success",
        "success",
      ]);
    });
    expect(logouts).toBe(1);
    expect(records.readPendingRevocation()).toBeNull();
    expect(auth().sessionNotice).toBeNull();
  });

  it("retries once with a fresh token after 400", async () => {
    const auth = await signedIn();
    const tokens: (string | null)[] = [];
    apiWorker.use(
      authenticatedMe({ csrfToken: "fresh-token" as never }),
      http.post("/api/v1/auth/logout", ({ request }) => {
        tokens.push(request.headers.get("x-csrf-token"));
        return new HttpResponse(null, {
          status: tokens.length === 1 ? 400 : 204,
        });
      }),
    );
    await act(async () => {
      expect(await auth().signOut()).toBe("success");
    });
    expect(tokens).toEqual([mockAccount.csrfToken, "fresh-token"]);
  });

  it("does not revoke a session another tab starts meanwhile", async () => {
    const auth = await signedIn();
    const release = deferred();
    const order: string[] = [];
    apiWorker.use(
      http.post("/api/v1/auth/logout", async () => {
        order.push("logout sent");
        await release.promise;
        order.push("logout answered");
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const leaving = auth().signOut();
    await waitFor(() => {
      expect(order).toEqual(["logout sent"]);
    });
    // Another tab signs in through the same lock.
    const signingIn = withSessionLock("exclusive", () => {
      order.push("other tab signs in");
      return Promise.resolve();
    });
    release.resolve();
    await act(async () => {
      await Promise.all([leaving, signingIn]);
    });
    expect(order).toEqual([
      "logout sent",
      "logout answered",
      "other tab signs in",
    ]);
  });
});

describe("an open session", () => {
  it.each([500, 429, 502])(
    "stays offline when a recheck answers %s, then confirms",
    async (status) => {
      await seedPartition(scopeA);
      records.writeHint(hintA);
      apiWorker.use(unreachableMe());
      const auth = start();
      await waitFor(() => {
        expect(auth().sessionVerification).toBe("offline-unverified");
      });
      let checks = 0;
      apiWorker.use(
        http.get("/api/v1/auth/me", () => {
          checks += 1;
          return new HttpResponse(null, { status });
        }),
      );
      act(() => {
        window.dispatchEvent(new Event("online"));
        window.dispatchEvent(new Event("online"));
      });
      await waitFor(() => {
        expect(checks).toBe(1);
      });
      await withSessionLock("exclusive", () => Promise.resolve());
      expect(auth().status).toBe("authenticated");
      expect(auth().sessionVerification).toBe("offline-unverified");

      apiWorker.use(authenticatedMe({ accountId: accountA as never }));
      await waitFor(() => {
        act(() => {
          window.dispatchEvent(new Event("online"));
        });
        expect(auth().sessionVerification).toBe("verified");
      });
    },
  );

  it("ends an offline session when its lease does", async () => {
    let at = Date.now();
    const name = await seedPartition(scopeA, { at, expiresAt: at + 60_000 });
    records.writeHint(hintA);
    apiWorker.use(unreachableMe());
    const auth = start({ now: () => at, recheckIntervalMs: 20 });
    await waitFor(() => {
      expect(auth().sessionVerification).toBe("offline-unverified");
    });
    at += 60_000;
    await waitFor(() => {
      expect(auth().status).toBe("error");
    });
    expect(records.readHint()).toEqual(hintA);
    expect(await partitionNames()).toEqual([name]);
  });

  it("closes the same way for a rejected request, and tells other tabs", async () => {
    const name = await seedPartition(scopeA);
    apiWorker.use(authenticatedMe({ accountId: accountA as never }));
    const auth = start();
    await waitFor(() => {
      expect(records.readHint()).not.toBeNull();
    });
    let setupChecks = 0;
    apiWorker.use(
      http.get(
        "/api/v1/libraries",
        () => new HttpResponse(null, { status: 401 }),
      ),
      http.get("/api/v1/setup/status", () => {
        setupChecks += 1;
        return HttpResponse.json({ setupRequired: false });
      }),
    );
    const heard: unknown[] = [];
    const otherTab = new BroadcastChannel("legivum-session");
    otherTab.onmessage = (event) => heard.push(event.data);
    try {
      await act(async () => {
        await auth().apiClient.GET("/api/v1/libraries");
      });
      expect(auth().status).toBe("unauthenticated");
      expect(records.readHint()).toBeNull();
      await waitFor(() => {
        expect(heard).toEqual(["signed-out"]);
        expect(setupChecks).toBe(1);
      });
      expect(await partitionNames()).toEqual([name]);
    } finally {
      otherTab.close();
    }
  });

  it("follows a sign-out in another tab", async () => {
    apiWorker.use(authenticatedMe());
    const auth = start();
    await waitFor(() => {
      expect(auth().status).toBe("authenticated");
    });
    apiWorker.use(unauthenticatedMe(), setupStatus(false));
    const otherTab = new BroadcastChannel("legivum-session");
    otherTab.postMessage("signed-out");
    otherTab.close();
    await waitFor(() => {
      expect(auth().status).toBe("unauthenticated");
    });
  });

  it("never comes back after signing out, whatever checks were pending", async () => {
    await seedPartition(scopeA);
    records.writeHint(hintA);
    apiWorker.use(unreachableMe());
    const timers = new Map<number, () => void>();
    const set = window.setTimeout.bind(window);
    const clear = window.clearTimeout.bind(window);
    vi.spyOn(window, "setTimeout").mockImplementation(((
      callback: () => void,
      delay?: number,
    ) => {
      const id = set(callback, delay);
      if ((delay ?? 0) >= 5_000) timers.set(id, callback);
      return id;
    }) as typeof window.setTimeout);
    vi.spyOn(window, "clearTimeout").mockImplementation((id) => {
      if (typeof id === "number") timers.delete(id);
      clear(id);
    });
    const auth = start();
    await waitFor(() => {
      expect(auth().sessionVerification).toBe("offline-unverified");
    });
    // Returning to a tab wakes it twice within one check.
    act(() => {
      document.dispatchEvent(new Event("visibilitychange"));
      window.dispatchEvent(new Event("focus"));
    });
    await waitFor(() => {
      expect(timers.size).toBe(1);
    });
    await withSessionLock("exclusive", () => Promise.resolve());
    expect(timers.size).toBe(1);
    const pending = [...timers.values()];

    let checks = 0;
    apiWorker.use(
      http.get("/api/v1/auth/me", () => {
        checks += 1;
        return HttpResponse.json(mockAccount);
      }),
    );
    await act(async () => {
      expect(await auth().signOut()).toBe("local");
    });
    expect(timers.size).toBe(0);
    // Even a check that is somehow started late changes nothing.
    await act(async () => {
      for (const callback of pending) callback();
      expect(await auth().confirmLocalData()).toBe("closed");
    });
    expect(checks).toBe(0);
    expect(auth().status).toBe("unauthenticated");
    expect(records.readHint()).toBeNull();
    expect(records.readPendingRevocation()).not.toBeNull();
  });

  it("yields to a sign-out in another tab that a check overlapped", async () => {
    await seedPartition(scopeA);
    records.writeHint(hintA);
    apiWorker.use(unreachableMe());
    const auth = start();
    await waitFor(() => {
      expect(auth().sessionVerification).toBe("offline-unverified");
    });
    const seen: string[] = [];
    const statuses = () => `${auth().status} ${auth().sessionVerification}`;
    apiWorker.use(
      http.get("/api/v1/auth/me", () => {
        seen.push("me");
        return HttpResponse.json({ ...mockAccount, accountId: accountA });
      }),
      http.post("/api/v1/auth/logout", () => {
        seen.push("logout");
        return new HttpResponse(null, { status: 204 });
      }),
      setupStatus(false),
    );
    // The other tab holds the lock and has not told anyone yet.
    await withSessionLock("exclusive", async () => {
      act(() => {
        window.dispatchEvent(new Event("online"));
      });
      await waitFor(() => {
        expect(seen).toEqual(["me"]);
      });
      markRevocation();
      records.clearHint();
    });
    await waitFor(() => {
      expect(auth().status).toBe("unauthenticated");
      expect(auth().pendingRevocation).toBe("none");
    });
    expect(statuses()).not.toBe("authenticated verified");
    expect(seen).toEqual(["me", "me", "logout"]);
    expect(records.readHint()).toBeNull();

    // The next offline launch shows nothing of that account.
    cleanup();
    apiWorker.use(unreachableMe());
    const next = start();
    await waitFor(() => {
      expect(next().status).toBe("error");
    });
  });

  it("drops a hint left behind once the old session is revoked", async () => {
    records.writeHint(hintA);
    markRevocation();
    apiWorker.use(unauthenticatedMe(), setupStatus(false));
    const auth = start();
    await waitFor(() => {
      expect(auth().status).toBe("unauthenticated");
    });
    expect(records.readHint()).toBeNull();
  });

  it("follows a sign-out elsewhere while it is still starting", async () => {
    const answer = deferred();
    let checks = 0;
    apiWorker.use(
      http.get("/api/v1/auth/me", async () => {
        checks += 1;
        if (checks > 1) return new HttpResponse(null, { status: 401 });
        await answer.promise;
        return HttpResponse.json(mockAccount);
      }),
      setupStatus(false),
    );
    const auth = start();
    await waitFor(() => {
      expect(checks).toBe(1);
    });
    const otherTab = new BroadcastChannel("legivum-session");
    otherTab.postMessage("signed-out");
    otherTab.close();
    await waitFor(() => {
      expect(auth().status).toBe("unauthenticated");
    });
    answer.resolve();
    await withSessionLock("exclusive", () => Promise.resolve());
    expect(auth().status).toBe("unauthenticated");
    expect(records.readHint()).toBeNull();
  });

  it("moves to another account the server confirms", async () => {
    await seedPartition(scopeA);
    records.writeHint(hintA);
    apiWorker.use(unreachableMe());
    const auth = start();
    await waitFor(() => {
      expect(auth().sessionVerification).toBe("offline-unverified");
    });
    apiWorker.use(authenticatedMe({ accountId: accountB as never }));
    act(() => {
      window.dispatchEvent(new Event("online"));
    });
    await waitFor(() => {
      expect(auth().account?.accountId).toBe(accountB);
    });
    expect(auth().sessionVerification).toBe("verified");
    expect(auth().sessionNotice).toBe("account-switched");
    expect(records.readHint()?.accountId).toBe(accountB);
  });
});

describe("requests that start a session", () => {
  it("revokes the earlier session before completing setup", async () => {
    resetSetupTokenForTesting();
    window.location.hash = `#token=v1.${"A".repeat(43)}`;
    markRevocation();
    const order: string[] = [];
    apiWorker.use(
      unreachableMe(),
      setupCompletes(() => order.push("setup")),
    );
    const auth = start();
    await waitFor(() => {
      expect(auth().pendingRevocation).toBe("pending");
    });
    await act(async () => {
      expect(await auth().completeSetup("Reader", "password")).toBe(
        "revocation-pending",
      );
    });
    expect(order).toEqual([]);
    expect(auth().setupTokenPresent).toBe(true);
    apiWorker.use(
      authenticatedMe(),
      logoutSucceeds(() => order.push("logout")),
    );
    await act(async () => {
      expect(await auth().completeSetup("Reader", "password")).toBe(
        "authenticated",
      );
    });
    expect(order).toEqual(["logout", "setup"]);
    window.history.replaceState(null, "", window.location.pathname);
  });

  it("gives the lock back when a sign-in stalls, then settles it first", async () => {
    apiWorker.use(
      unauthenticatedMe(),
      setupStatus(false),
      http.post("/api/v1/auth/login", async () => {
        await delay("infinite");
        return HttpResponse.error();
      }),
    );
    const auth = start({ requestTimeoutMs: 300 });
    await waitFor(() => {
      expect(auth().status).toBe("unauthenticated");
    });
    await act(async () => {
      expect(await auth().signIn("Reader", "password")).toBe("error");
    });
    // The server may have started that session, so it is closed before another.
    expect(records.readPendingRevocation()).not.toBeNull();
    expect(auth().pendingRevocation).toBe("pending");
    const order: string[] = [];
    apiWorker.use(
      authenticatedMe(),
      logoutSucceeds(() => order.push("logout")),
      http.post("/api/v1/auth/login", () => {
        order.push("login");
        return HttpResponse.json(mockAccount);
      }),
    );
    await act(async () => {
      expect(await auth().signIn("Reader", "password")).toBe("authenticated");
    });
    expect(order).toEqual(["logout", "login"]);
  });

  it("keeps a sign-in that waited for another tab's sign-out", async () => {
    apiWorker.use(authenticatedMe({ accountId: accountA as never }));
    const first = start();
    await waitFor(() => {
      expect(records.readHint()).not.toBeNull();
    });
    const second = start();
    await waitFor(() => {
      expect(second().status).toBe("authenticated");
    });
    const release = deferred();
    const order: string[] = [];
    apiWorker.use(
      http.post("/api/v1/auth/logout", async () => {
        order.push("logout");
        await release.promise;
        return new HttpResponse(null, { status: 204 });
      }),
      http.post("/api/v1/auth/login", () => {
        order.push("login");
        return HttpResponse.json(mockAccount);
      }),
      authenticatedMe(),
      setupStatus(false),
    );
    await act(async () => {
      const leaving = first().signOut();
      const entering = second().signIn("FirstAdmin", "password");
      await waitFor(() => {
        expect(order).toEqual(["logout"]);
      });
      release.resolve();
      expect(await leaving).toBe("success");
      expect(await entering).toBe("authenticated");
    });
    expect(order).toEqual(["logout", "login"]);
    await waitFor(() => {
      expect(second().status).toBe("authenticated");
      expect(records.readHint()?.accountId).toBe(mockAccount.accountId);
    });
    expect(records.readPendingRevocation()).toBeNull();
    expect(first().status).toBe("unauthenticated");
  });
});
