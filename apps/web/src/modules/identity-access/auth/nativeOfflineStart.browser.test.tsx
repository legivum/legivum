import { act, cleanup, render, waitFor } from "@testing-library/react";
import { delay, HttpResponse, http } from "msw";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import {
  deferred,
  deletePartitions,
  partitionNames,
  seedPartition,
} from "../../../offline/offlineSessionTestSupport";
import { createSessionRecords } from "../../../offline/sessionHint";
import { apiWorker } from "../../../test/mocks/apiWorker";
import {
  meAnswers,
  unauthenticatedMe,
  unreachableMe,
} from "../../../test/mocks/identityHandlers";
import type {
  NativeAccessToken,
  NativeConfiguration,
} from "../native/nativeAuthBridge";
import { useAuth, type AuthContextValue } from "./authContext";
import { NativeAuthProvider } from "./NativeAuthProvider";

// The independent review of this feature (B1, M1-M3, m1-m4) is held here.
const origin = window.location.origin;
const accountA = "01989d56-e1db-7d8f-8f38-4f4b5ec04001";
const accountB = "01989d56-e1db-7d8f-8f38-4f4b5ec04002";
const records = createSessionRecords(window.localStorage, origin);
const hintA = { accountId: accountA, username: "Reader", verifiedAt: 1 };

// The plugin as the app has it: what it keeps, and what it answers.
const phone = vi.hoisted(() => ({
  hasToken: true,
  getAccessToken: vi.fn(),
  authorize: vi.fn(),
  logout: vi.fn(),
}));
vi.mock("../native/nativeAuthBridge", () => ({
  NativeAuth: {
    getConfiguration: (): Promise<NativeConfiguration> =>
      Promise.resolve({
        instanceOrigin: window.location.origin,
        hasRefreshToken: phone.hasToken,
      }),
    getAccessToken: phone.getAccessToken,
    authorize: phone.authorize,
    logout: phone.logout,
  },
}));

const token: NativeAccessToken = {
  authenticated: true,
  accessToken: "memory-only",
  expiresAtMillis: Number.MAX_SAFE_INTEGER,
};
const refused = (message = "Session renewal failed.") =>
  Object.assign(new Error(message), { code: "REFRESH_FAILED" });
/** With a bearer token the server leaves the CSRF token empty. */
const meIs = (accountId: string, username = "Reader") =>
  http.get("/api/v1/auth/me", () =>
    HttpResponse.json({
      accountId,
      username,
      isInstanceAdmin: true,
      csrfToken: "",
    }),
  );

function start(checkLimitMs = 2_000) {
  const seen: { auth: AuthContextValue | null } = { auth: null };
  function Probe() {
    const auth = useAuth();
    seen.auth = auth;
    return null;
  }
  render(
    <NativeAuthProvider checkLimitMs={checkLimitMs}>
      <Probe />
    </NativeAuthProvider>,
  );
  // The sign-in screen replaces the page, so the last value seen may be old.
  return {
    auth: () => {
      if (seen.auth === null) throw new Error("The page was never shown.");
      return seen.auth;
    },
    seen,
  };
}

const screenShows = async (text: RegExp) => {
  await waitFor(() => {
    expect(document.body.textContent).toMatch(text);
  });
};

beforeEach(async () => {
  await deletePartitions();
  window.localStorage.clear();
  phone.hasToken = true;
  phone.getAccessToken.mockReset().mockResolvedValue(token);
  phone.authorize.mockReset().mockResolvedValue(token);
  phone.logout.mockReset().mockResolvedValue(undefined);
  await i18nReady();
});
afterEach(async () => {
  cleanup();
  await deletePartitions();
  window.localStorage.clear();
});

// The screens of this provider need texts; the global instance has them.
async function i18nReady() {
  const { createAppI18n } = await import("../../../shared/i18n/i18n");
  await createAppI18n({ storage: { getItem: () => "en" } });
}

describe("starting the app without the server", () => {
  it("opens the saved copy and keeps the reader's rights small", async () => {
    await seedPartition({ accountId: accountA, instanceOrigin: origin });
    records.writeHint(hintA);
    apiWorker.use(unreachableMe());
    const { auth } = start();
    await waitFor(() => {
      expect(auth().sessionVerification).toBe("offline-unverified");
    });
    expect(auth().status).toBe("authenticated");
    expect(auth().account).toEqual({
      accountId: accountA,
      username: "Reader",
      isInstanceAdmin: false,
    });
  });

  it("opens it as well when the token cannot be renewed but is still there", async () => {
    await seedPartition({ accountId: accountA, instanceOrigin: origin });
    records.writeHint(hintA);
    phone.getAccessToken.mockRejectedValue(refused());
    const { auth } = start();
    await waitFor(() => {
      expect(auth().sessionVerification).toBe("offline-unverified");
    });
  });

  it("does not wait for a renewal that never ends", async () => {
    await seedPartition({ accountId: accountA, instanceOrigin: origin });
    records.writeHint(hintA);
    phone.getAccessToken.mockReturnValue(new Promise(() => undefined));
    const { auth } = start(150);
    await waitFor(() => {
      expect(auth().sessionVerification).toBe("offline-unverified");
    });
  });

  it.each([530, 522, 503])(
    "takes %i from a tunnel for a missing server",
    async (status) => {
      await seedPartition({ accountId: accountA, instanceOrigin: origin });
      records.writeHint(hintA);
      apiWorker.use(meAnswers(status));
      const { auth } = start();
      await waitFor(() => {
        expect(auth().sessionVerification).toBe("offline-unverified");
      });
    },
  );

  it("shows an error when nothing was saved, the lease is over or the server fails", async () => {
    apiWorker.use(unreachableMe());
    records.writeHint(hintA);
    const first = start();
    await waitFor(() => {
      expect(first.auth().status).toBe("error");
    });
    cleanup();

    await seedPartition(
      { accountId: accountA, instanceOrigin: origin },
      { expiresAt: Date.now() - 1_000, at: Date.now() - 3_600_000 },
    );
    const second = start();
    await waitFor(() => {
      expect(second.auth().status).toBe("error");
    });
    cleanup();

    await deletePartitions();
    await seedPartition({ accountId: accountA, instanceOrigin: origin });
    apiWorker.use(meAnswers(500));
    const third = start();
    await waitFor(() => {
      expect(third.auth().status).toBe("error");
    });
  });
});

describe("a session the server ended (B1)", () => {
  it("is not taken for a lost connection", async () => {
    await seedPartition({ accountId: accountA, instanceOrigin: origin });
    records.writeHint(hintA);
    // The plugin forgets the token first and then rejects.
    phone.getAccessToken.mockImplementation(() => {
      phone.hasToken = false;
      return Promise.reject(refused());
    });
    const { seen } = start();
    await screenShows(/./);
    await waitFor(() => {
      expect(records.readHint()).toBeNull();
    });
    expect(seen.auth?.status).not.toBe("authenticated");
    // What was saved stays for the same account's next sign-in.
    expect(await partitionNames()).toHaveLength(1);
  });

  it("is an error when the phone cannot read its token (m1)", async () => {
    await seedPartition({ accountId: accountA, instanceOrigin: origin });
    records.writeHint(hintA);
    phone.getAccessToken.mockRejectedValue(
      refused("Stored credentials could not be read."),
    );
    const { auth } = start();
    await waitFor(() => {
      expect(auth().status).toBe("error");
    });
  });
});

describe("the account before (M1)", () => {
  it("leaves no hint once its token is gone", async () => {
    records.writeHint(hintA);
    phone.hasToken = false;
    start();
    await waitFor(() => {
      expect(records.readHint()).toBeNull();
    });
  });

  it("stays shut when somebody else signs in and the server goes away", async () => {
    await seedPartition({ accountId: accountA, instanceOrigin: origin });
    records.writeHint(hintA);
    apiWorker.use(meAnswers(500));
    const { auth } = start();
    await waitFor(() => {
      expect(auth().status).toBe("error");
    });
    apiWorker.use(unreachableMe());
    await act(async () => {
      expect(await auth().signInNative()).toBe("error");
    });
    expect(auth().status).toBe("error");
    expect(records.readHint()).toBeNull();
    // Trying again and starting again find nothing to open either.
    act(() => {
      auth().retry();
    });
    await waitFor(() => {
      expect(auth().status).toBe("error");
    });
    cleanup();
    const again = start();
    await waitFor(() => {
      expect(again.auth().status).toBe("error");
    });
  });
});

describe("a confirmed session (M2)", () => {
  it("accepts the answer without a CSRF token and leaves a hint", async () => {
    apiWorker.use(meIs(accountA));
    const { auth } = start();
    await waitFor(() => {
      expect(auth().status).toBe("authenticated");
    });
    expect(auth().sessionVerification).toBe("verified");
    expect(auth().account?.isInstanceAdmin).toBe(true);
    await waitFor(() => {
      expect(records.readHint()?.accountId).toBe(accountA);
    });
    expect(window.localStorage.getItem("legivum.session-hint.v1")).not.toMatch(
      /memory-only|csrf/i,
    );
  });

  it("follows an offline start when the server is back, and closes when it refuses", async () => {
    await seedPartition({ accountId: accountA, instanceOrigin: origin });
    records.writeHint(hintA);
    apiWorker.use(unreachableMe());
    const { auth } = start();
    await waitFor(() => {
      expect(auth().sessionVerification).toBe("offline-unverified");
    });
    apiWorker.use(meIs(accountA));
    act(() => {
      window.dispatchEvent(new Event("online"));
    });
    await waitFor(() => {
      expect(auth().sessionVerification).toBe("verified");
    });

    apiWorker.use(unauthenticatedMe());
    await act(async () => {
      expect(await auth().confirmLocalData()).toBe("closed");
    });
    expect(records.readHint()).toBeNull();
    expect(await partitionNames()).toHaveLength(1);
  });
});

describe("answers that come too late (M3)", () => {
  it("do not bring back a session after signing out", async () => {
    apiWorker.use(meIs(accountA));
    const { auth } = start();
    await waitFor(() => {
      expect(auth().status).toBe("authenticated");
    });
    await waitFor(() => {
      expect(records.readHint()).not.toBeNull();
    });
    apiWorker.use(
      http.get("/api/v1/auth/me", async () => {
        await delay(120);
        return HttpResponse.json({
          accountId: accountA,
          username: "Reader",
          isInstanceAdmin: true,
          csrfToken: "",
        });
      }),
    );
    const ending = deferred();
    phone.logout.mockReturnValue(ending.promise);
    const late = auth().confirmLocalData();
    const leaving = auth().signOut();
    await act(async () => {
      expect(await late).toBe("closed");
    });
    expect(records.readHint()).toBeNull();
    await act(async () => {
      ending.resolve();
      expect(await leaving).toBe("success");
    });
    expect(records.readHint()).toBeNull();
  });

  it("do not end the session of whoever signed in since", async () => {
    apiWorker.use(meIs(accountA));
    const { auth } = start();
    await waitFor(() => {
      expect(auth().status).toBe("authenticated");
    });
    // A request of the first account, still waiting for its token.
    const old = deferred<NativeAccessToken>();
    phone.getAccessToken.mockReturnValueOnce(old.promise);
    const request = auth()
      .apiClient.GET("/api/v1/libraries", { params: { query: { limit: 1 } } })
      .catch(() => null);
    apiWorker.use(meIs(accountB, "Other"));
    await act(async () => {
      expect(await auth().signInNative()).toBe("authenticated");
    });
    await act(async () => {
      old.resolve({ authenticated: false });
      await request;
    });
    expect(auth().status).toBe("authenticated");
    expect(auth().account?.accountId).toBe(accountB);
    await waitFor(() => {
      expect(records.readHint()?.accountId).toBe(accountB);
    });
  });
});

describe("signing out", () => {
  it("says so when the phone could not forget its token (m2)", async () => {
    apiWorker.use(meIs(accountA));
    const { auth } = start();
    await waitFor(() => {
      expect(auth().status).toBe("authenticated");
    });
    phone.logout.mockRejectedValue(
      Object.assign(new Error("Stored"), { code: "STORAGE_ERROR" }),
    );
    await act(async () => {
      expect(await auth().signOut()).toBe("error");
    });
    expect(auth().status).toBe("authenticated");
  });

  it("works without a connection and shuts the saved copy", async () => {
    await seedPartition({ accountId: accountA, instanceOrigin: origin });
    records.writeHint(hintA);
    apiWorker.use(unreachableMe());
    const { auth } = start();
    await waitFor(() => {
      expect(auth().sessionVerification).toBe("offline-unverified");
    });
    await act(async () => {
      expect(await auth().signOut()).toBe("success");
    });
    expect(records.readHint()).toBeNull();
    cleanup();
    phone.hasToken = false;
    const { seen } = start();
    await waitFor(() => {
      expect(document.body.textContent).not.toBe("");
    });
    expect(seen.auth?.status).not.toBe("authenticated");
  });
});
