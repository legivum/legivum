import { createContext, useContext } from "react";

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

export type LoginResultKind =
  "authenticated" | "invalid" | "rateLimited" | "error";

export type SetupResultKind = "authenticated" | "invalid" | "error";

export type SignOutResultKind = "success" | "error";

export interface AuthContextValue {
  readonly status: AuthStatus;
  readonly account: AuthAccount | null;
  readonly setupTokenPresent: boolean;
  readonly apiClient: LegivumApiClient;
  readonly mode: "web" | "native";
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
  ) => Promise<SetupResultKind>;
  readonly signOut: () => Promise<SignOutResultKind>;
  readonly adoptSession: (session: EstablishedSession) => void;
}

export const AuthContext = createContext<AuthContextValue | null>(null);

export function useAuth(): AuthContextValue {
  const value = useContext(AuthContext);
  if (value === null) {
    throw new Error("useAuth must be used within an AuthProvider.");
  }
  return value;
}

export function useAuthenticatedApiClient(): LegivumApiClient {
  return useAuth().apiClient;
}
