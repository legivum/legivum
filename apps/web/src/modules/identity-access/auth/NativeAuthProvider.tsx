import {
  useCallback,
  useEffect,
  useMemo,
  useState,
  type ReactNode,
} from "react";
import { useTranslation } from "react-i18next";

import { createLegivumApiClient } from "../../../shared/api/apiClient";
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
} from "./authContext";
import { createNativeAuthenticatedApiClient } from "./nativeAuthenticatedApiClient";

type NativeState = Readonly<{
  status: AuthStatus;
  account: AuthAccount | null;
  instanceOrigin: string | null;
}>;

const unavailableClient = createLegivumApiClient({
  baseUrl: "https://localhost",
  fetch: () => Promise.resolve(new Response(null, { status: 503 })),
});

export function NativeAuthProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<NativeState>({
    status: "loading",
    account: null,
    instanceOrigin: null,
  });
  const [reloadKey, setReloadKey] = useState(0);

  const markUnauthenticated = useCallback(() => {
    setState((current) => ({
      ...current,
      status: "unauthenticated",
      account: null,
    }));
  }, []);

  const apiClient = useMemo(
    () =>
      state.instanceOrigin === null
        ? unavailableClient
        : createNativeAuthenticatedApiClient({
            baseUrl: state.instanceOrigin,
            getAccessToken: () => NativeAuth.getAccessToken(),
            onUnauthorized: markUnauthenticated,
          }),
    [markUnauthenticated, state.instanceOrigin],
  );

  const resolveAccount = useCallback(
    async (instanceOrigin: string): Promise<boolean> => {
      const client = createNativeAuthenticatedApiClient({
        baseUrl: instanceOrigin,
        getAccessToken: () => NativeAuth.getAccessToken(),
        onUnauthorized: markUnauthenticated,
      });
      try {
        const { data, response } = await client.GET("/api/v1/auth/me");
        if (data !== undefined) {
          setState({
            status: "authenticated",
            instanceOrigin,
            account: {
              accountId: data.accountId,
              username: data.username,
              isInstanceAdmin: data.isInstanceAdmin,
            },
          });
          return true;
        }
        setState({
          status: response.status === 401 ? "unauthenticated" : "error",
          account: null,
          instanceOrigin,
        });
        return false;
      } catch {
        setState({ status: "error", account: null, instanceOrigin });
        return false;
      }
    },
    [markUnauthenticated],
  );

  useEffect(() => {
    let cancelled = false;
    const load = async () => {
      try {
        const configuration = await NativeAuth.getConfiguration();
        if (cancelled) return;
        if (configuration.instanceOrigin === undefined) {
          setState({
            status: "instance-required",
            account: null,
            instanceOrigin: null,
          });
          return;
        }
        if (!configuration.hasRefreshToken) {
          setState({
            status: "unauthenticated",
            account: null,
            instanceOrigin: configuration.instanceOrigin,
          });
          return;
        }
        await resolveAccount(configuration.instanceOrigin);
      } catch {
        if (!cancelled) {
          setState((current) => ({
            ...current,
            status: "error",
            account: null,
          }));
        }
      }
    };
    void load();
    return () => {
      cancelled = true;
    };
  }, [reloadKey, resolveAccount]);

  const configureInstance = useCallback(
    async (instanceUrl: string, allowInsecureHttp = false) => {
      try {
        const result = await NativeAuth.configureInstance({
          instanceUrl,
          allowInsecureHttp,
        });
        setState({
          status: "unauthenticated",
          account: null,
          instanceOrigin: result.instanceOrigin,
        });
        return "success" as const;
      } catch {
        return "error" as const;
      }
    },
    [],
  );

  const disconnectInstance = useCallback(async () => {
    await NativeAuth.disconnectInstance();
    setState({
      status: "instance-required",
      account: null,
      instanceOrigin: null,
    });
  }, []);

  const signInNative = useCallback(async () => {
    if (state.instanceOrigin === null) return "error" as const;
    try {
      const result = await NativeAuth.authorize();
      if (!result.authenticated) return "invalid" as const;
      return (await resolveAccount(state.instanceOrigin))
        ? ("authenticated" as const)
        : ("error" as const);
    } catch {
      return "error" as const;
    }
  }, [resolveAccount, state.instanceOrigin]);

  const value = useMemo<AuthContextValue>(
    () => ({
      status: state.status,
      account: state.account,
      setupTokenPresent: false,
      apiClient,
      mode: "native" as const,
      instanceOrigin: state.instanceOrigin,
      retry: () => {
        setState((current) => ({ ...current, status: "loading" }));
        setReloadKey((key) => key + 1);
      },
      signIn: () => Promise.resolve("error" as const),
      signInNative,
      configureInstance,
      disconnectInstance,
      completeSetup: () => Promise.resolve("error" as const),
      signOut: async () => {
        await NativeAuth.logout();
        markUnauthenticated();
        return "success" as const;
      },
      // The browser session lifecycle does not apply to native credentials.
      sessionVerification: "verified" as const,
      pendingRevocation: "none" as const,
      sessionNotice: null,
      dismissSessionNotice: () => undefined,
      runSessionTransition: <T,>(
        request: (signal: AbortSignal | null) => Promise<T>,
      ) => request(null),
      confirmLocalData: () => Promise.resolve("reopen" as const),
    }),
    [
      apiClient,
      configureInstance,
      disconnectInstance,
      markUnauthenticated,
      signInNative,
      state.account,
      state.instanceOrigin,
      state.status,
    ],
  );

  let content = children;
  if (state.status === "instance-required") {
    content = <NativeInstanceScreen configureInstance={configureInstance} />;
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
}: {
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
