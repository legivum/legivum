import {
  useCallback,
  useEffect,
  lazy,
  useMemo,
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
} from "../api/identityApi";
import {
  AuthContext,
  type AuthAccount,
  type AuthContextValue,
  type AuthStatus,
  type LoginResultKind,
  type SetupResultKind,
  type SignOutResultKind,
} from "./authContext";
import { clearSetupToken, readSetupToken } from "./setupToken";
import { createAuthenticatedApiClient } from "./authenticatedApiClient";
import { isNativeAndroidApp } from "../../../shared/platform/runtimePlatform";

const NativeAuthProvider = lazy(async () => {
  const module = await import("./NativeAuthProvider");
  return { default: module.NativeAuthProvider };
});

interface AuthState {
  readonly status: AuthStatus;
  readonly account: AuthAccount | null;
}

class PrivateCsrfToken {
  #value: string | null = null;
  #authenticationGeneration = 0;

  read = (): string | null => this.#value;
  readAuthenticationGeneration = (): number => this.#authenticationGeneration;

  replace(value: string): void {
    this.#value = value;
    this.#authenticationGeneration += 1;
  }

  clear(): void {
    this.#value = null;
    this.#authenticationGeneration += 1;
  }
}

export function AuthProvider({ children }: { children: ReactNode }) {
  if (isNativeAndroidApp()) {
    return (
      <Suspense fallback={null}>
        <NativeAuthProvider>{children}</NativeAuthProvider>
      </Suspense>
    );
  }
  return <WebAuthProvider>{children}</WebAuthProvider>;
}

function WebAuthProvider({ children }: { children: ReactNode }) {
  const [csrfToken] = useState(() => new PrivateCsrfToken());

  // Parsed once during the first render; the fragment is cleared immediately
  // and the token lives only in this component's memory until it is consumed.
  const [setupToken, setSetupToken] = useState<string | null>(() =>
    readSetupToken(),
  );
  const setupTokenPresent = setupToken !== null;
  const [state, setState] = useState<AuthState>({
    status: "loading",
    account: null,
  });
  const [reloadKey, setReloadKey] = useState(0);
  const [apiClient] = useState(() =>
    createAuthenticatedApiClient({
      baseUrl: window.location.origin,
      getCsrfToken: csrfToken.read,
      getAuthenticationGeneration: csrfToken.readAuthenticationGeneration,
      onUnauthorized: () => {
        csrfToken.clear();
        setState({ status: "unauthenticated", account: null });
      },
    }),
  );

  const applyAuthenticated = useCallback(
    (account: AuthenticatedAccount) => {
      csrfToken.replace(account.csrfToken);
      setState({
        status: "authenticated",
        account: {
          accountId: account.accountId,
          username: account.username,
          isInstanceAdmin: account.isInstanceAdmin,
        },
      });
    },
    [csrfToken],
  );

  useEffect(() => {
    const controller = new AbortController();
    const cancelled = () => controller.signal.aborted;
    csrfToken.clear();

    const load = async () => {
      const me = await fetchCurrentAccount();
      if (cancelled()) {
        return;
      }
      if (me.kind === "authenticated") {
        applyAuthenticated(me.account);
        return;
      }
      if (me.kind === "error") {
        setState({ status: "error", account: null });
        return;
      }

      const setup = await fetchSetupStatus();
      if (cancelled()) {
        return;
      }
      if (setup.kind === "error") {
        setState({ status: "error", account: null });
        return;
      }
      setState({
        status: setup.setupRequired ? "setup-required" : "unauthenticated",
        account: null,
      });
    };

    void load();
    return () => {
      controller.abort();
    };
  }, [applyAuthenticated, csrfToken, reloadKey]);

  const retry = useCallback(() => {
    setState({ status: "loading", account: null });
    setReloadKey((key) => key + 1);
  }, []);

  const signIn = useCallback(
    async (username: string, password: string): Promise<LoginResultKind> => {
      const outcome = await loginRequest(username, password);
      if (outcome.kind === "authenticated") {
        applyAuthenticated(outcome.account);
      }
      return outcome.kind;
    },
    [applyAuthenticated],
  );

  const completeSetup = useCallback(
    async (username: string, password: string): Promise<SetupResultKind> => {
      if (setupToken === null) {
        return "invalid";
      }
      const outcome = await completeSetupRequest(
        setupToken,
        username,
        password,
      );
      if (outcome.kind === "authenticated") {
        // Erase every retained copy of the consumed one-time credential: the
        // module cache and this provider's state. A rejected attempt keeps the
        // token so the user can correct the details and retry.
        clearSetupToken();
        setSetupToken(null);
        applyAuthenticated(outcome.account);
      }
      return outcome.kind;
    },
    [applyAuthenticated, setupToken],
  );

  const signOut = useCallback(async (): Promise<SignOutResultKind> => {
    const token = csrfToken.read();
    const result = token === null ? "error" : await logoutRequest(token);
    if (result !== "success") {
      // The server session may still be valid, so keep the authenticated state
      // and CSRF token intact for a retry instead of falsely signing out.
      return "error";
    }
    // Only a confirmed 204 revocation clears the local session.
    csrfToken.clear();
    setState({ status: "unauthenticated", account: null });
    return "success";
  }, [csrfToken]);

  const value = useMemo<AuthContextValue>(
    () => ({
      status: state.status,
      account: state.account,
      setupTokenPresent,
      apiClient,
      mode: "web",
      instanceOrigin: window.location.origin,
      retry,
      signIn,
      signInNative: () => Promise.resolve("error"),
      configureInstance: () => Promise.resolve("error"),
      disconnectInstance: () => Promise.resolve(),
      completeSetup,
      signOut,
      adoptSession: applyAuthenticated,
    }),
    [
      state.status,
      state.account,
      setupTokenPresent,
      apiClient,
      retry,
      signIn,
      completeSetup,
      signOut,
      applyAuthenticated,
    ],
  );

  return <AuthContext value={value}>{children}</AuthContext>;
}
