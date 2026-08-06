import { createContext, useContext } from "react";

export type AuthStatus =
  "loading" | "authenticated" | "unauthenticated" | "setup-required" | "error";

export type AuthAccount = Readonly<{
  accountId: string;
  username: string;
  isInstanceAdmin: boolean;
}>;

export type LoginResultKind =
  "authenticated" | "invalid" | "rateLimited" | "error";

export type SetupResultKind = "authenticated" | "invalid" | "error";

export type SignOutResultKind = "success" | "error";

export interface AuthContextValue {
  readonly status: AuthStatus;
  readonly account: AuthAccount | null;
  readonly setupTokenPresent: boolean;
  readonly retry: () => void;
  readonly signIn: (
    username: string,
    password: string,
  ) => Promise<LoginResultKind>;
  readonly completeSetup: (
    username: string,
    password: string,
  ) => Promise<SetupResultKind>;
  readonly signOut: () => Promise<SignOutResultKind>;
}

export const AuthContext = createContext<AuthContextValue | null>(null);

export function useAuth(): AuthContextValue {
  const value = useContext(AuthContext);
  if (value === null) {
    throw new Error("useAuth must be used within an AuthProvider.");
  }
  return value;
}
