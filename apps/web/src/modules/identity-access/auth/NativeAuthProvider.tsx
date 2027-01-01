import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from "react";
import { useTranslation } from "react-i18next";

import { ServerDoor } from "../../../local/layer/serverDoor";
import { createLegivumApiClient } from "../../../shared/api/apiClient";
import {
  browserLocalStorage,
  createSessionRecords,
} from "../../../offline/sessionHint";
import { NativeAuth } from "../native/nativeAuthBridge";
import { AuthMessage } from "../components/AuthMessage";
import { AuthScreen } from "../components/AuthScreen";
import { SubmitButton } from "../components/SubmitButton";
import { TextField } from "../components/TextField";
import {
  AuthContext,
  type AuthAccount,
  type AuthContextValue,
  type AuthStatus,
  type LoginResultKind,
  type SessionVerification,
} from "./authContext";
import {
  createNativeAuthenticatedApiFetch,
  unreachableFetch,
} from "./nativeAuthenticatedApiClient";
import { checkNativeSession } from "./nativeSessionCheck";
import { useOfflineRecheck } from "./useOfflineRecheck";

type NativeState = Readonly<{
  status: AuthStatus;
  account: AuthAccount | null;
  instanceOrigin: string | null;
  verification: SessionVerification;
}>;

const unavailableClient = createLegivumApiClient({
  baseUrl: "https://localhost",
  fetch: () => Promise.resolve(new Response(null, { status: 503 })),
});

const loading: NativeState = {
  status: "loading",
  account: null,
  instanceOrigin: null,
  verification: "verified",
};

// Everything that ends or starts a session moves this first. An answer to a
// question of an earlier session then changes nothing.
class SessionGeneration {
  #current = 0;
  #onRejected: (origin: string) => void = () => undefined;

  read = (): number => this.#current;
  advance = (): number => (this.#current += 1);

  /** The API client outlives renders, so it reports a 401 through here. */
  reject = (asked: number, origin: string): void => {
    if (asked === this.#current) this.#onRejected(origin);
  };

  listenForRejection(listener: (origin: string) => void): void {
    this.#onRejected = listener;
  }
}

const recordsOf = (origin: string) =>
  createSessionRecords(browserLocalStorage, origin);

export function NativeAuthProvider({
  children,
  startOnPhone,
  restoreOnPhone,
  now = Date.now,
  checkLimitMs,
}: {
  children: ReactNode;
  /** Begins without a server; absent where that is not offered. */
  startOnPhone?: () => Promise<void>;
  /** Begins with the books of a backup file. */
  restoreOnPhone?: ReactNode;
  now?: () => number;
  checkLimitMs?: number;
}) {
  const [state, setState] = useState<NativeState>(loading);
  // What answers need before React renders it.
  const stateRef = useRef(state);
  const [generation] = useState(() => new SessionGeneration());
  const recheck = useRef<Promise<"reopen" | "closed"> | null>(null);

  const publish = useCallback((next: NativeState) => {
    stateRef.current = next;
    setState(next);
  }, []);
  const publishClosed = useCallback(
    (status: AuthStatus, instanceOrigin: string | null) => {
      publish({ ...loading, status, instanceOrigin });
    },
    [publish],
  );

  /** The single way a refused session closes; saved data stays. */
  const closeRejected = useCallback(
    (origin: string) => {
      generation.advance();
      recordsOf(origin).clearHint();
      publishClosed("unauthenticated", origin);
    },
    [generation, publishClosed],
  );

  const instanceOrigin = state.instanceOrigin;
  // Until the server answers, screens go straight to the saved copy instead of
  // waiting for an address that may be out of reach. A new client then makes
  // them load again.
  const offlineOnly = state.verification === "offline-unverified";
  const [serverDoor] = useState(() => new ServerDoor());
  const apiClient = useMemo(() => {
    if (instanceOrigin === null) return unavailableClient;
    serverDoor.leadTo(
      offlineOnly
        ? unreachableFetch
        : createNativeAuthenticatedApiFetch({
            baseUrl: instanceOrigin,
            getAccessToken: () => NativeAuth.getAccessToken(),
            getSessionGeneration: generation.read,
            onUnauthorized: (asked) => {
              generation.reject(asked, instanceOrigin);
            },
          }),
    );
    return createLegivumApiClient({
      baseUrl: new URL(instanceOrigin).origin,
      fetch: serverDoor.fetch,
    });
  }, [generation, instanceOrigin, offlineOnly, serverDoor]);
  useEffect(() => {
    generation.listenForRejection(closeRejected);
  }, [closeRejected, generation]);

  const ask = useCallback(
    (origin: string) =>
      checkNativeSession({
        credentials: NativeAuth,
        origin,
        ...(checkLimitMs === undefined ? {} : { limitMs: checkLimitMs }),
      }),
    [checkLimitMs],
  );

  const canOpenOffline = useCallback(
    async (accountId: string): Promise<boolean> => {
      const origin = stateRef.current.instanceOrigin;
      if (origin === null) return false;
      try {
        const { probeOfflineAccess } =
          await import("../../../offline/libraryPullRuntime");
        return await probeOfflineAccess(
          { accountId, instanceOrigin: origin },
          now,
        );
      } catch {
        return false;
      }
    },
    [now],
  );

  /** Only a confirmed session leaves a hint to open its data by. */
  const confirm = useCallback(
    async (origin: string, account: AuthAccount) => {
      const mine = generation.read();
      publish({
        status: "authenticated",
        account,
        instanceOrigin: origin,
        verification: "verified",
      });
      const records = recordsOf(origin);
      // Erased data must not come back through a hint before the next sign-in.
      if (records.readErased() !== null) {
        const { isPartitionErased } =
          await import("../../../offline/libraryPullRuntime");
        if (
          await isPartitionErased({
            accountId: account.accountId,
            instanceOrigin: origin,
          })
        )
          return;
      }
      if (mine !== generation.read()) return;
      records.writeHint({
        accountId: account.accountId,
        username: account.username,
        verifiedAt: now(),
      });
    },
    [generation, now, publish],
  );

  const load = useCallback(async () => {
    const mine = generation.advance();
    const isCurrent = () => mine === generation.read();
    let origin: string | null = stateRef.current.instanceOrigin;
    try {
      const configuration = await NativeAuth.getConfiguration();
      if (!isCurrent()) return;
      origin = configuration.instanceOrigin ?? null;
      if (origin === null) {
        publishClosed("instance-required", null);
        return;
      }
      const records = recordsOf(origin);
      if (!configuration.hasRefreshToken) {
        // Whoever signs in next must not find the last account's data.
        records.clearHint();
        publishClosed("unauthenticated", origin);
        return;
      }
      publish({ ...loading, instanceOrigin: origin });
      const check = await ask(origin);
      if (!isCurrent()) return;
      if (check.kind === "verified") {
        await confirm(origin, check.account);
        return;
      }
      if (check.kind === "unauthenticated") {
        closeRejected(origin);
        return;
      }
      const hint = records.readHint();
      if (
        check.kind === "unreachable" &&
        hint !== null &&
        (await canOpenOffline(hint.accountId))
      ) {
        if (!isCurrent()) return;
        publish({
          status: "authenticated",
          account: {
            accountId: hint.accountId,
            username: hint.username,
            isInstanceAdmin: false,
          },
          instanceOrigin: origin,
          verification: "offline-unverified",
        });
        return;
      }
    } catch {
      // Shown as an error below.
    }
    if (isCurrent()) publishClosed("error", origin);
  }, [
    ask,
    canOpenOffline,
    closeRejected,
    confirm,
    generation,
    publish,
    publishClosed,
  ]);

  useEffect(() => {
    queueMicrotask(() => void load());
    return () => {
      generation.advance();
    };
  }, [generation, load]);

  /** Asks the server about an open session; at most one check runs at a time. */
  const revalidate = useCallback((): Promise<"reopen" | "closed"> => {
    recheck.current ??= (async () => {
      const mine = generation.read();
      const { status, instanceOrigin: origin } = stateRef.current;
      if (status !== "authenticated" || origin === null)
        return "closed" as const;
      const check = await ask(origin);
      if (mine !== generation.read()) return "closed" as const;
      if (check.kind === "verified") {
        await confirm(origin, check.account);
        return "reopen" as const;
      }
      if (check.kind === "unauthenticated") closeRejected(origin);
      return "closed" as const;
    })().finally(() => {
      recheck.current = null;
    });
    return recheck.current;
  }, [ask, closeRejected, confirm, generation]);

  const closeUnverified = useCallback(() => {
    if (stateRef.current.verification === "offline-unverified")
      publishClosed("error", stateRef.current.instanceOrigin);
  }, [publishClosed]);
  useOfflineRecheck({
    offlineAccountId:
      state.verification === "offline-unverified"
        ? (state.account?.accountId ?? null)
        : null,
    canOpenOffline,
    revalidate,
    onLeaseEnded: closeUnverified,
  });

  const configureInstance = useCallback(
    async (instanceUrl: string, allowInsecureHttp = false) => {
      generation.advance();
      try {
        const result = await NativeAuth.configureInstance({
          instanceUrl,
          allowInsecureHttp,
        });
        recordsOf(result.instanceOrigin).clearHint();
        publishClosed("unauthenticated", result.instanceOrigin);
        return "success" as const;
      } catch {
        return "error" as const;
      }
    },
    [generation, publishClosed],
  );

  const disconnectInstance = useCallback(async () => {
    const origin = stateRef.current.instanceOrigin;
    generation.advance();
    if (origin !== null) recordsOf(origin).clearHint();
    await NativeAuth.disconnectInstance();
    publishClosed("instance-required", null);
  }, [generation, publishClosed]);

  const signInNative = useCallback(async () => {
    const origin = stateRef.current.instanceOrigin;
    if (origin === null) return "error" as const;
    const mine = generation.advance();
    // Before the sign-in page opens: if the app is closed there, or the server
    // is gone afterwards, the last account's data stays shut.
    recordsOf(origin).clearHint();
    try {
      const result = await NativeAuth.authorize();
      if (!result.authenticated) return "invalid" as const;
      const check = await ask(origin);
      if (mine !== generation.read()) return "error" as const;
      if (check.kind === "unauthenticated") {
        closeRejected(origin);
        return "error" as const;
      }
      if (check.kind !== "verified") {
        publishClosed("error", origin);
        return "error" as const;
      }
      recordsOf(origin).clearErased();
      await confirm(origin, check.account);
      return "authenticated" as const;
    } catch {
      return "error" as const;
    }
  }, [ask, closeRejected, confirm, generation, publishClosed]);

  const signOut = useCallback(async () => {
    const origin = stateRef.current.instanceOrigin;
    // First of all: the server may still answer an earlier question while the
    // app waits for it to end the session.
    generation.advance();
    if (origin !== null) recordsOf(origin).clearHint();
    try {
      await NativeAuth.logout();
    } catch {
      // The token may still be on the phone, so this is no sign-out.
      return "error" as const;
    }
    publishClosed("unauthenticated", origin);
    return "success" as const;
  }, [generation, publishClosed]);

  const confirmLocalData = useCallback(async () => {
    const outcome = await revalidate();
    if (outcome === "closed") closeUnverified();
    return outcome;
  }, [closeUnverified, revalidate]);

  const value = useMemo<AuthContextValue>(
    () => ({
      status: state.status,
      account: state.account,
      setupTokenPresent: false,
      setupCodeAccepted: false,
      apiClient,
      serverDoor,
      mode: "native" as const,
      instanceOrigin: state.instanceOrigin,
      retry: () => {
        publish({
          ...loading,
          instanceOrigin: stateRef.current.instanceOrigin,
        });
        void load();
      },
      signIn: () => Promise.resolve("error" as const),
      signInNative,
      configureInstance,
      disconnectInstance,
      completeSetup: () => Promise.resolve("error" as const),
      signOut,
      sessionVerification: state.verification,
      // The token is gone from the phone at once, so nothing waits here.
      pendingRevocation: "none" as const,
      sessionNotice: null,
      dismissSessionNotice: () => undefined,
      runSessionTransition: <T,>(
        request: (signal: AbortSignal | null) => Promise<T>,
      ) => request(null),
      confirmLocalData,
      recheckSession: revalidate,
    }),
    [
      apiClient,
      serverDoor,
      configureInstance,
      confirmLocalData,
      revalidate,
      disconnectInstance,
      load,
      publish,
      signInNative,
      signOut,
      state.account,
      state.instanceOrigin,
      state.status,
      state.verification,
    ],
  );

  let content = children;
  if (state.status === "instance-required") {
    content = (
      <NativeInstanceScreen
        configureInstance={configureInstance}
        restoreOnPhone={restoreOnPhone}
        {...(startOnPhone === undefined ? {} : { startOnPhone })}
      />
    );
  } else if (state.status === "unauthenticated") {
    content = (
      <NativeLoginScreen
        instanceOrigin={state.instanceOrigin}
        signIn={signInNative}
        disconnectInstance={disconnectInstance}
      />
    );
  }

  return <AuthContext value={value}>{content}</AuthContext>;
}

function NativeInstanceScreen({
  configureInstance,
  startOnPhone,
  restoreOnPhone,
}: {
  restoreOnPhone: ReactNode;
  startOnPhone?: () => Promise<void>;
  configureInstance: (
    instanceUrl: string,
    allowInsecureHttp?: boolean,
  ) => Promise<"success" | "error">;
}) {
  const { t } = useTranslation();
  const [instanceUrl, setInstanceUrl] = useState("");
  const [pending, setPending] = useState(false);
  const [failed, setFailed] = useState(false);
  const [allowInsecureHttp, setAllowInsecureHttp] = useState(false);
  const [withServer, setWithServer] = useState(startOnPhone === undefined);
  const [startFailed, setStartFailed] = useState(false);

  if (!withServer && startOnPhone !== undefined)
    return (
      <AuthScreen
        title={t("auth.place.title")}
        subtitle={t("auth.place.subtitle")}
      >
        <div className="stack">
          {startFailed ? (
            <AuthMessage>{t("auth.place.failed")}</AuthMessage>
          ) : null}
          <button
            type="button"
            className="btn btn--primary btn--block"
            disabled={pending}
            onClick={() => {
              setPending(true);
              setStartFailed(false);
              startOnPhone().catch(() => {
                setStartFailed(true);
                setPending(false);
              });
            }}
          >
            {t("auth.place.phone")}
          </button>
          <p className="field__hint">{t("auth.place.phoneHint")}</p>
          <button
            type="button"
            className="btn btn--secondary btn--block"
            disabled={pending}
            onClick={() => {
              setWithServer(true);
            }}
          >
            {t("auth.place.server")}
          </button>
          <p className="field__hint">{t("auth.place.serverHint")}</p>
          {restoreOnPhone}
        </div>
      </AuthScreen>
    );

  return (
    <AuthScreen
      title={t("auth.instance.title")}
      subtitle={t("auth.instance.subtitle")}
    >
      <form
        className="stack"
        onSubmit={(event) => {
          event.preventDefault();
          setPending(true);
          setFailed(false);
          void configureInstance(instanceUrl, allowInsecureHttp).then(
            (result) => {
              if (result === "error") {
                setFailed(true);
                setPending(false);
              }
            },
          );
        }}
      >
        {failed ? <AuthMessage>{t("auth.instance.error")}</AuthMessage> : null}
        <TextField
          id="instance-url"
          label={t("auth.instance.urlLabel")}
          type="url"
          value={instanceUrl}
          autoComplete="url"
          placeholder="https://books.example.org"
          disabled={pending}
          onChange={setInstanceUrl}
        />
        <p className="field__hint">{t("auth.instance.hint")}</p>
        <label className="notice notice--warn flex items-start gap-3">
          <input
            className="mt-1 size-4 accent-brand"
            type="checkbox"
            checked={allowInsecureHttp}
            disabled={pending}
            onChange={(event) => {
              setAllowInsecureHttp(event.target.checked);
            }}
          />
          <span>
            <strong className="block">
              {t("auth.instance.insecureLabel")}
            </strong>
            <span className="text-muted">
              {t("auth.instance.insecureWarning")}
            </span>
          </span>
        </label>
        <SubmitButton
          pending={pending}
          idle={t("auth.instance.submit")}
          busy={t("auth.instance.checking")}
        />
      </form>
    </AuthScreen>
  );
}

function NativeLoginScreen({
  instanceOrigin,
  signIn,
  disconnectInstance,
}: {
  instanceOrigin: string | null;
  signIn: () => Promise<LoginResultKind>;
  disconnectInstance: () => Promise<void>;
}) {
  const { t } = useTranslation();
  const [pending, setPending] = useState(false);
  const [failed, setFailed] = useState(false);

  return (
    <AuthScreen
      title={t("auth.login.nativeTitle")}
      subtitle={t("auth.login.nativeSubtitle", { instance: instanceOrigin })}
    >
      <div className="stack">
        {failed ? (
          <AuthMessage>{t("auth.login.nativeError")}</AuthMessage>
        ) : null}
        <button
          type="button"
          disabled={pending}
          onClick={() => {
            setPending(true);
            setFailed(false);
            void signIn().then((result) => {
              if (result !== "authenticated") {
                setFailed(true);
                setPending(false);
              }
            });
          }}
          className="btn btn--primary btn--block"
        >
          {pending
            ? t("auth.login.nativeOpening")
            : t("auth.login.nativeSubmit")}
        </button>
        <button
          type="button"
          disabled={pending}
          onClick={() => void disconnectInstance()}
          className="btn btn--secondary btn--block"
        >
          {t("auth.instance.change")}
        </button>
      </div>
    </AuthScreen>
  );
}
