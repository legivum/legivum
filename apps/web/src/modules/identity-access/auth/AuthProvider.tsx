import {
  useCallback,
  useEffect,
  lazy,
  useMemo,
  useRef,
  useState,
  Suspense,
  type ReactNode,
} from "react";

import {
  completeSetup as completeSetupRequest,
  fetchCurrentAccount,
  fetchSetupStatus,
  login as loginRequest,
  logout as logoutRequest,
  type AuthenticatedAccount,
  type LogoutResult,
} from "../api/identityApi";
import {
  AuthContext,
  type AuthAccount,
  type AuthContextValue,
  type AuthStatus,
  type EstablishedSession,
  type LoginResultKind,
  type SessionNotice,
  type SessionVerification,
  type SetupResultKind,
  type SignOutResultKind,
} from "./authContext";
import { clearSetupToken, readSetupToken } from "./setupToken";
import { createAuthenticatedApiClient } from "./authenticatedApiClient";
import { isNativeAndroidApp } from "../../../shared/platform/runtimePlatform";
import {
  browserLocalStorage,
  createSessionRecords,
  PENDING_REVOCATION_KEY,
  SESSION_HINT_KEY,
} from "../../../offline/sessionHint";
import {
  openSessionChannel,
  withSessionLock,
  type SessionChannel,
} from "../../../offline/sessionLock";

const FIRST_RECHECK_DELAY_MS = 5_000;
const MAX_RECHECK_DELAY_MS = 60_000;
const LEASE_CHECK_INTERVAL_MS = 60_000;
// Signing in holds the session lock, so a stalled request must end. Generous,
// because password hashing is slow on small servers.
const TRANSITION_TIMEOUT_MS = 20_000;

const NativeAuthProvider = lazy(async () => {
  const module = await import("./NativeAuthProvider");
  return { default: module.NativeAuthProvider };
});

interface AuthState {
  readonly status: AuthStatus;
  readonly account: AuthAccount | null;
  readonly verification: SessionVerification;
}

const loadingState: AuthState = {
  status: "loading",
  account: null,
  verification: "verified",
};
const signedOutState: AuthState = {
  status: "unauthenticated",
  account: null,
  verification: "verified",
};

interface AuthProviderProps {
  readonly children: ReactNode;
  readonly now?: () => number;
  readonly requestTimeoutMs?: number;
  /** How often an offline session rechecks its access lease. */
  readonly recheckIntervalMs?: number;
}

class PrivateCsrfToken {
  #value: string | null = null;
  #authenticationGeneration = 0;

  read = (): string | null => this.#value;
  readAuthenticationGeneration = (): number => this.#authenticationGeneration;
  #onRejected: () => void = () => undefined;

  /** The API client outlives renders, so it reports a 401 through here. */
  reject = (): void => {
    this.#onRejected();
  };

  listenForRejection(listener: () => void): void {
    this.#onRejected = listener;
  }

  replace(value: string): void {
    this.#value = value;
    this.#authenticationGeneration += 1;
  }

  clear(): void {
    this.#value = null;
    this.#authenticationGeneration += 1;
  }
}

export function AuthProvider(props: AuthProviderProps) {
  if (isNativeAndroidApp()) {
    return (
      <Suspense fallback={null}>
        <NativeAuthProvider>{props.children}</NativeAuthProvider>
      </Suspense>
    );
  }
  return <WebAuthProvider {...props} />;
}

function WebAuthProvider({
  children,
  now = Date.now,
  requestTimeoutMs,
  recheckIntervalMs = LEASE_CHECK_INTERVAL_MS,
}: AuthProviderProps) {
  const [csrfToken] = useState(() => new PrivateCsrfToken());
  const [records] = useState(() =>
    createSessionRecords(browserLocalStorage, window.location.origin),
  );

  // Parsed once during the first render; the fragment is cleared immediately
  // and the token lives only in this component's memory until it is consumed.
  const [setupToken, setSetupToken] = useState<string | null>(() =>
    readSetupToken(),
  );
  const setupTokenPresent = setupToken !== null;
  const [state, setState] = useState<AuthState>(loadingState);
  const [sessionNotice, setSessionNotice] = useState<SessionNotice | null>(
    null,
  );
  const [pendingRevocation, setPendingRevocation] =
    useState<AuthContextValue["pendingRevocation"]>("none");
  const [reloadKey, setReloadKey] = useState(0);
  // What callbacks and other tabs' messages need before React renders it.
  const stateRef = useRef(state);
  const channel = useRef<SessionChannel | null>(null);
  const recheck = useRef<Promise<"reopen" | "closed"> | null>(null);

  const publish = useCallback((next: AuthState) => {
    stateRef.current = next;
    setState(next);
  }, []);

  const bootstrap = useCallback(() => {
    publish(loadingState);
    setReloadKey((key) => key + 1);
  }, [publish]);

  /** The single way a rejected session closes; saved data stays. */
  const closeRejected = useCallback(() => {
    const wasOpen =
      stateRef.current.status === "authenticated" ||
      records.readHint() !== null;
    csrfToken.clear();
    records.clearHint();
    publish({ ...signedOutState });
    if (wasOpen) channel.current?.post("signed-out");
  }, [csrfToken, publish, records]);

  const resolveSignedOut = useCallback(
    async (isCurrent: () => boolean = () => true) => {
      const setup = await fetchSetupStatus();
      if (!isCurrent() || stateRef.current.status === "authenticated") return;
      if (setup.kind === "error")
        publish({ ...signedOutState, status: "error" });
      else
        publish({
          ...signedOutState,
          status: setup.setupRequired ? "setup-required" : "unauthenticated",
        });
    },
    [publish],
  );

  const [apiClient] = useState(() =>
    createAuthenticatedApiClient({
      baseUrl: window.location.origin,
      getCsrfToken: csrfToken.read,
      getAuthenticationGeneration: csrfToken.readAuthenticationGeneration,
      onUnauthorized: csrfToken.reject,
    }),
  );

  useEffect(() => {
    csrfToken.listenForRejection(() => {
      closeRejected();
      void resolveSignedOut();
    });
  }, [closeRejected, csrfToken, resolveSignedOut]);

  const publishVerified = useCallback(
    (account: AuthenticatedAccount) => {
      const previous = stateRef.current.account;
      csrfToken.replace(account.csrfToken);
      publish({
        status: "authenticated",
        verification: "verified",
        account: {
          accountId: account.accountId,
          username: account.username,
          isInstanceAdmin: account.isInstanceAdmin,
        },
      });
      return previous;
    },
    [csrfToken, publish],
  );

  const writeHint = useCallback(
    async (account: AuthenticatedAccount) => {
      if (records.readPendingRevocation() !== null) return;
      // Erased data must not come back through a hint before the next sign-in.
      const erased = records.readErased();
      if (erased?.kind === "unknown") return;
      if (erased !== null) {
        const { isPartitionErased } =
          await import("../../../offline/libraryPullRuntime");
        const covered = await isPartitionErased({
          accountId: account.accountId,
          instanceOrigin: window.location.origin,
        });
        if (covered) return;
      }
      // The session may have ended while the marker was compared.
      if (stateRef.current.account?.accountId !== account.accountId) return;
      records.writeHint({
        accountId: account.accountId,
        username: account.username,
        verifiedAt: now(),
      });
    },
    [now, records],
  );

  /** Adopts a session the server confirmed for an existing cookie. */
  const confirmSession = useCallback(
    async (account: AuthenticatedAccount) => {
      const hinted = records.readHint()?.accountId;
      const previous = publishVerified(account)?.accountId ?? hinted;
      if (previous !== undefined && previous !== account.accountId)
        setSessionNotice("account-switched");
      await writeHint(account);
    },
    [publishVerified, records, writeHint],
  );

  /** Caller holds the exclusive session lock. */
  const ensureRevoked = useCallback(async (): Promise<boolean> => {
    if (records.readPendingRevocation() === null) {
      setPendingRevocation("none");
      return true;
    }
    // Whoever signed out must not come back through an offline launch.
    records.clearHint();
    setPendingRevocation("revoking");
    for (let attempt = 0; attempt < 2; attempt += 1) {
      const me = await fetchCurrentAccount(requestTimeoutMs);
      const outcome =
        me.kind === "unauthenticated"
          ? "revoked"
          : me.kind === "authenticated"
            ? await logoutRequest(me.account.csrfToken, requestTimeoutMs)
            : me.kind;
      if (outcome === "revoked") {
        records.clearPendingRevocation();
        setPendingRevocation("none");
        return true;
      }
      if (outcome !== "csrf-rejected") break;
    }
    setPendingRevocation("pending");
    return false;
  }, [records, requestTimeoutMs]);

  const canOpenOffline = useCallback(
    async (accountId: string): Promise<boolean> => {
      try {
        const { probeOfflineAccess } =
          await import("../../../offline/libraryPullRuntime");
        return await probeOfflineAccess(
          { accountId, instanceOrigin: window.location.origin },
          now,
        );
      } catch {
        return false;
      }
    },
    [now],
  );

  useEffect(() => {
    let active = true;
    const isActive = () => active;
    csrfToken.clear();

    const load = async () => {
      const revokeFirst = async () => {
        const revoked = await withSessionLock("exclusive", ensureRevoked);
        if (!isActive()) return;
        if (revoked) await resolveSignedOut(isActive);
        else publish({ ...signedOutState });
      };
      if (records.readPendingRevocation() !== null) {
        await revokeFirst();
        return;
      }
      setPendingRevocation("none");
      const me = await fetchCurrentAccount(requestTimeoutMs);
      if (!isActive()) return;
      // Another tab may have signed out locally while this request ran.
      if (records.readPendingRevocation() !== null) {
        await revokeFirst();
        return;
      }
      if (me.kind === "authenticated") {
        await confirmSession(me.account);
        return;
      }
      if (me.kind === "unauthenticated") {
        records.clearHint();
        await resolveSignedOut(isActive);
        return;
      }
      const hint = records.readHint();
      if (
        me.kind === "unreachable" &&
        hint !== null &&
        (await canOpenOffline(hint.accountId))
      ) {
        if (!isActive()) return;
        // The probe took time: a sign-out elsewhere wins over it.
        if (records.readHint()?.accountId === hint.accountId) {
          publish({
            status: "authenticated",
            verification: "offline-unverified",
            account: {
              accountId: hint.accountId,
              username: hint.username,
              isInstanceAdmin: false,
            },
          });
          return;
        }
      }
      if (isActive()) publish({ ...signedOutState, status: "error" });
    };

    void load();
    return () => {
      active = false;
    };
  }, [
    canOpenOffline,
    confirmSession,
    csrfToken,
    ensureRevoked,
    publish,
    records,
    reloadKey,
    requestTimeoutMs,
    resolveSignedOut,
  ]);

  /** Asks the server about an open session; at most one check runs at a time. */
  const revalidate = useCallback((): Promise<"reopen" | "closed"> => {
    recheck.current ??= (async () => {
      const checked = stateRef.current;
      if (checked.status !== "authenticated") return "closed" as const;
      const me = await fetchCurrentAccount(requestTimeoutMs);
      // Waits for a running deletion or sign-out before changing the session.
      return withSessionLock("shared", async () => {
        if (stateRef.current !== checked) return "closed" as const;
        // Another tab signed out while the request ran: its marker wins.
        if (records.readPendingRevocation() !== null) {
          csrfToken.clear();
          bootstrap();
          return "closed" as const;
        }
        if (me.kind === "authenticated") {
          await confirmSession(me.account);
          return "reopen" as const;
        }
        if (me.kind === "unauthenticated") {
          closeRejected();
          void resolveSignedOut();
        }
        return "closed" as const;
      });
    })().finally(() => {
      recheck.current = null;
    });
    return recheck.current;
  }, [
    bootstrap,
    closeRejected,
    confirmSession,
    csrfToken,
    records,
    requestTimeoutMs,
    resolveSignedOut,
  ]);

  const offlineAccountId =
    state.verification === "offline-unverified"
      ? (state.account?.accountId ?? null)
      : null;

  useEffect(() => {
    if (offlineAccountId === null) return;
    let active = true;
    let delay = FIRST_RECHECK_DELAY_MS;
    let retryTimer: number | undefined;
    const checkServer = () => {
      window.clearTimeout(retryTimer);
      void revalidate().finally(() => {
        if (!active) return;
        // Several wake-ups can share one check; keep a single timer.
        window.clearTimeout(retryTimer);
        retryTimer = window.setTimeout(checkServer, delay);
        delay = Math.min(delay * 2, MAX_RECHECK_DELAY_MS);
      });
    };
    const checkLease = async () => {
      const allowed = await canOpenOffline(offlineAccountId);
      if (
        active &&
        !allowed &&
        stateRef.current.verification === "offline-unverified"
      )
        publish({ ...signedOutState, status: "error" });
    };
    const wake = () => {
      if (document.visibilityState === "hidden") return;
      void checkLease();
      checkServer();
    };
    retryTimer = window.setTimeout(checkServer, delay);
    const leaseTimer = window.setInterval(() => {
      void checkLease();
    }, recheckIntervalMs);
    window.addEventListener("online", wake);
    window.addEventListener("focus", wake);
    document.addEventListener("visibilitychange", wake);
    return () => {
      active = false;
      window.clearTimeout(retryTimer);
      window.clearInterval(leaseTimer);
      window.removeEventListener("online", wake);
      window.removeEventListener("focus", wake);
      document.removeEventListener("visibilitychange", wake);
    };
  }, [
    canOpenOffline,
    offlineAccountId,
    publish,
    recheckIntervalMs,
    revalidate,
  ]);

  const mustRevoke = pendingRevocation === "pending";
  useEffect(() => {
    if (!mustRevoke) return;
    let running = false;
    const retryRevocation = () => {
      if (running) return;
      running = true;
      void withSessionLock("exclusive", ensureRevoked).finally(() => {
        running = false;
      });
    };
    window.addEventListener("online", retryRevocation);
    window.addEventListener("focus", retryRevocation);
    return () => {
      window.removeEventListener("online", retryRevocation);
      window.removeEventListener("focus", retryRevocation);
    };
  }, [ensureRevoked, mustRevoke]);

  useEffect(() => {
    const followSignOut = () => {
      const { status } = stateRef.current;
      if (status !== "authenticated" && status !== "loading") return;
      csrfToken.clear();
      // This tab may have confirmed the old session just now; if a new one
      // exists, the next check writes its hint again.
      records.clearHint();
      bootstrap();
    };
    const opened = openSessionChannel((message) => {
      if (message === "signed-out") followSignOut();
    });
    channel.current = opened;
    // Another tab signed in as someone else: this tab's cookie changed too.
    const onStorage = (event: StorageEvent) => {
      if (
        event.key === PENDING_REVOCATION_KEY &&
        records.readPendingRevocation() !== null
      )
        followSignOut();
      if (event.key !== SESSION_HINT_KEY) return;
      const hint = records.readHint();
      const account = stateRef.current.account;
      if (
        hint !== null &&
        account !== null &&
        hint.accountId !== account.accountId
      )
        bootstrap();
    };
    window.addEventListener("storage", onStorage);
    return () => {
      window.removeEventListener("storage", onStorage);
      opened.close();
      if (channel.current === opened) channel.current = null;
    };
  }, [bootstrap, csrfToken, records]);

  const confirmLocalData = useCallback(async () => {
    const outcome = await revalidate();
    if (
      outcome === "closed" &&
      stateRef.current.verification === "offline-unverified"
    )
      publish({ ...signedOutState, status: "error" });
    return outcome;
  }, [publish, revalidate]);

  const runSessionTransition = useCallback(
    <T,>(
      request: (signal: AbortSignal) => Promise<T>,
      accountOf: (result: T) => EstablishedSession | null,
    ): Promise<T | { readonly kind: "revocation-pending" }> =>
      withSessionLock("exclusive", async () => {
        if (!(await ensureRevoked()))
          return { kind: "revocation-pending" as const };
        const signal = AbortSignal.timeout(
          requestTimeoutMs ?? TRANSITION_TIMEOUT_MS,
        );
        const result = await request(signal);
        const account = accountOf(result);
        if (
          account === null &&
          signal.aborted &&
          // The server may have started a session nobody here has seen.
          records.writePendingRevocation({
            accountId: null,
            requestedAt: now(),
          })
        )
          setPendingRevocation("pending");
        if (account !== null) {
          records.clearErased();
          records.writeHint({
            accountId: account.accountId,
            username: account.username,
            verifiedAt: now(),
          });
          setSessionNotice(null);
          publishVerified(account);
          channel.current?.post("erasure-changed");
        }
        return result;
      }),
    [ensureRevoked, now, publishVerified, records, requestTimeoutMs],
  );

  const signIn = useCallback(
    async (username: string, password: string): Promise<LoginResultKind> => {
      const outcome = await runSessionTransition(
        (signal) => loginRequest(username, password, signal),
        (result) => (result.kind === "authenticated" ? result.account : null),
      );
      return outcome.kind;
    },
    [runSessionTransition],
  );

  const completeSetup = useCallback(
    async (username: string, password: string): Promise<SetupResultKind> => {
      if (setupToken === null) {
        return "invalid";
      }
      const outcome = await runSessionTransition(
        (signal) =>
          completeSetupRequest(setupToken, username, password, signal),
        (result) => (result.kind === "authenticated" ? result.account : null),
      );
      if (outcome.kind === "authenticated") {
        // Erase every retained copy of the consumed one-time credential: the
        // module cache and this provider's state. A rejected attempt keeps the
        // token so the user can correct the details and retry.
        clearSetupToken();
        setSetupToken(null);
      }
      return outcome.kind;
    },
    [runSessionTransition, setupToken],
  );

  const signOut = useCallback(
    (): Promise<SignOutResultKind> =>
      withSessionLock("exclusive", async () => {
        // A second click, or another path, already ended this session.
        if (stateRef.current.status !== "authenticated")
          return records.readPendingRevocation() === null ? "success" : "local";
        const token = csrfToken.read();
        let outcome: LogoutResult =
          token === null
            ? "unreachable"
            : await logoutRequest(token, requestTimeoutMs);
        if (outcome === "csrf-rejected") {
          const me = await fetchCurrentAccount(requestTimeoutMs);
          if (me.kind === "unauthenticated") outcome = "revoked";
          else if (me.kind === "authenticated")
            outcome = await logoutRequest(
              me.account.csrfToken,
              requestTimeoutMs,
            );
        }
        const revoked = outcome === "revoked";
        // Without a stored marker a reload would silently sign back in, so
        // stay signed in rather than promise a sign-out that would not hold.
        if (
          !revoked &&
          !records.writePendingRevocation({
            accountId: stateRef.current.account?.accountId ?? null,
            requestedAt: now(),
          })
        )
          return "error";
        csrfToken.clear();
        records.clearHint();
        publish({ ...signedOutState });
        setPendingRevocation(revoked ? "none" : "pending");
        setSessionNotice(revoked ? null : "local-sign-out");
        channel.current?.post("signed-out");
        return revoked ? "success" : "local";
      }),
    [csrfToken, now, publish, records, requestTimeoutMs],
  );

  const dismissSessionNotice = useCallback(() => {
    setSessionNotice(null);
  }, []);

  const value = useMemo<AuthContextValue>(
    () => ({
      status: state.status,
      account: state.account,
      setupTokenPresent,
      apiClient,
      mode: "web",
      instanceOrigin: window.location.origin,
      retry: bootstrap,
      signIn,
      signInNative: () => Promise.resolve("error"),
      configureInstance: () => Promise.resolve("error"),
      disconnectInstance: () => Promise.resolve(),
      completeSetup,
      signOut,
      sessionVerification: state.verification,
      pendingRevocation,
      sessionNotice,
      dismissSessionNotice,
      runSessionTransition,
      confirmLocalData,
    }),
    [
      state,
      setupTokenPresent,
      apiClient,
      bootstrap,
      signIn,
      completeSetup,
      signOut,
      pendingRevocation,
      sessionNotice,
      dismissSessionNotice,
      runSessionTransition,
      confirmLocalData,
    ],
  );

  return <AuthContext value={value}>{children}</AuthContext>;
}
