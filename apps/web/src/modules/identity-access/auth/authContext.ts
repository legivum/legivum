import { createContext, useContext } from "react";

import type { ServerDoor } from "../../../local/layer/serverDoor";
import type { LegivumApiClient } from "../../../shared/api/apiClient";

export type AuthStatus =
  | "loading"
  | "authenticated"
  | "unauthenticated"
  | "setup-required"
  | "instance-required"
  | "error";

export type AuthAccount = Readonly<{
  accountId: string;
  username: string;
  isInstanceAdmin: boolean;
}>;

export type EstablishedSession = AuthAccount & Readonly<{ csrfToken: string }>;

// `revocation-pending`: an earlier sign-out has not reached the server yet, so
// no new session was requested.
export type LoginResultKind =
  "authenticated" | "invalid" | "rateLimited" | "revocation-pending" | "error";

export type SetupResultKind =
  "authenticated" | "invalid" | "revocation-pending" | "error";

// `local`: signed out on this device; the server session is revoked later.
export type SignOutResultKind = "success" | "local" | "error";

export type SessionVerification = "verified" | "offline-unverified";

export type SessionNotice = "local-sign-out" | "account-switched";

export interface AuthContextValue {
  readonly status: AuthStatus;
  readonly account: AuthAccount | null;
  readonly setupTokenPresent: boolean;
  /** The server wrote a setup code that can be typed instead of a link. */
  readonly setupCodeAccepted: boolean;
  readonly apiClient: LegivumApiClient;
  /** Where the layer for working without a connection stands; not without a server. */
  readonly serverDoor?: ServerDoor;
  /** `local`: everything is on this phone; there is no server. */
  readonly mode: "web" | "native" | "local";
  readonly instanceOrigin: string | null;
  readonly retry: () => void;
  readonly signIn: (
    username: string,
    password: string,
  ) => Promise<LoginResultKind>;
  readonly signInNative: () => Promise<LoginResultKind>;
  readonly configureInstance: (
    instanceUrl: string,
    allowInsecureHttp?: boolean,
  ) => Promise<"success" | "error">;
  readonly disconnectInstance: () => Promise<void>;
  readonly completeSetup: (
    username: string,
    password: string,
    code?: string,
  ) => Promise<SetupResultKind>;
  readonly signOut: () => Promise<SignOutResultKind>;
  /** `offline-unverified`: opened from saved data; the server has not answered. */
  readonly sessionVerification: SessionVerification;
  /** Whether an earlier session still has to be revoked before signing in. */
  readonly pendingRevocation: "none" | "pending" | "revoking";
  /** A one-time message for the shell to show and dismiss. */
  readonly sessionNotice: SessionNotice | null;
  readonly dismissSessionNotice: () => void;
  /**
   * The only way to start a session: revokes a pending one first, then sends
   * the request and adopts the account it returns, without another tab
   * signing in or out in between. The signal bounds how long that may take.
   */
  readonly runSessionTransition: <T>(
    request: (signal: AbortSignal | null) => Promise<T>,
    accountOf: (result: T) => EstablishedSession | null,
  ) => Promise<T | { readonly kind: "revocation-pending" }>;
  /** Rechecks the session after the local partition disappeared. */
  readonly confirmLocalData: () => Promise<"reopen" | "closed">;
  /** Asks the server now about a session that it has not confirmed yet. */
  readonly recheckSession?: () => Promise<unknown>;
}

export const AuthContext = createContext<AuthContextValue | null>(null);

export function useAuth(): AuthContextValue {
  const value = useContext(AuthContext);
  if (value === null) {
    throw new Error("useAuth must be used within an AuthProvider.");
  }
  return value;
}

/**
 * Whether there is a server behind the app. Without one the app leaves out what
 * only a server can do; see `serverOnlyPaths` in the phone module.
 */
export function useHasServer(): boolean {
  return useContext(AuthContext)?.mode !== "local";
}

export function useAuthenticatedApiClient(): LegivumApiClient {
  return useAuth().apiClient;
}
