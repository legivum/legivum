import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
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
} from "./authContext";
import { readSetupToken } from "./setupToken";

interface AuthState {
  readonly status: AuthStatus;
  readonly account: AuthAccount | null;
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const csrfToken = useRef<string | null>(null);

  // Parsed once during the first render; the fragment is cleared immediately
  // and the token lives only in this component's memory.
  const [setupToken] = useState<string | null>(() => readSetupToken());
  const setupTokenPresent = setupToken !== null;
  const [state, setState] = useState<AuthState>({
    status: "loading",
    account: null,
  });
  const [reloadKey, setReloadKey] = useState(0);

  const applyAuthenticated = useCallback((account: AuthenticatedAccount) => {
    csrfToken.current = account.csrfToken;
    setState({
      status: "authenticated",
      account: {
        accountId: account.accountId,
        username: account.username,
        isInstanceAdmin: account.isInstanceAdmin,
      },
    });
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    const cancelled = () => controller.signal.aborted;
    csrfToken.current = null;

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
  }, [applyAuthenticated, reloadKey]);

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
        applyAuthenticated(outcome.account);
      }
      return outcome.kind;
    },
    [applyAuthenticated, setupToken],
  );

  const signOut = useCallback(async () => {
    const token = csrfToken.current;
    csrfToken.current = null;
    if (token !== null) {
      await logoutRequest(token);
    }
    setState({ status: "unauthenticated", account: null });
  }, []);

  const value = useMemo<AuthContextValue>(
    () => ({
      status: state.status,
      account: state.account,
      setupTokenPresent,
      retry,
      signIn,
      completeSetup,
      signOut,
    }),
    [
      state.status,
      state.account,
      setupTokenPresent,
      retry,
      signIn,
      completeSetup,
      signOut,
    ],
  );

  return <AuthContext value={value}>{children}</AuthContext>;
}
