import type {
  NativeAccessToken,
  NativeConfiguration,
} from "../native/nativeAuthBridge";
import type { AuthAccount } from "./authContext";

/** What the server said about the session kept on this phone. */
export type NativeSessionCheck =
  | { readonly kind: "verified"; readonly account: AuthAccount }
  | { readonly kind: "unauthenticated" }
  // No network, a timeout, or something else answering in its place.
  | { readonly kind: "unreachable" }
  | { readonly kind: "error" };

export interface NativeCredentials {
  readonly getAccessToken: () => Promise<NativeAccessToken>;
  readonly getConfiguration: () => Promise<NativeConfiguration>;
}

/** Renewing a token alone may take the app 25 seconds. */
export const NATIVE_CHECK_LIMIT_MS = 8_000;

// The plugin gives this one the same code as a failed connection.
export const UNREADABLE_CREDENTIALS = "Stored credentials could not be read.";

/**
 * Asks the server once. The limit covers the whole attempt, because neither
 * the token nor its renewal can be interrupted; a late answer is ignored here
 * and the app keeps the renewed token.
 */
export async function checkNativeSession({
  credentials,
  origin,
  fetch = globalThis.fetch,
  limitMs = NATIVE_CHECK_LIMIT_MS,
}: Readonly<{
  credentials: NativeCredentials;
  origin: string;
  fetch?: typeof globalThis.fetch;
  limitMs?: number;
}>): Promise<NativeSessionCheck> {
  const abort = new AbortController();
  let timer: number | undefined;
  const limit = new Promise<NativeSessionCheck>((resolve) => {
    timer = window.setTimeout(() => {
      abort.abort();
      resolve({ kind: "unreachable" });
    }, limitMs);
  });
  try {
    return await Promise.race([
      attempt(credentials, origin, fetch, abort.signal),
      limit,
    ]);
  } finally {
    window.clearTimeout(timer);
  }
}

async function attempt(
  credentials: NativeCredentials,
  origin: string,
  fetch: typeof globalThis.fetch,
  signal: AbortSignal,
): Promise<NativeSessionCheck> {
  let token: NativeAccessToken;
  try {
    token = await credentials.getAccessToken();
  } catch (error) {
    return await readRenewalFailure(credentials, error);
  }
  if (!token.authenticated) return { kind: "unauthenticated" };

  let response: Response;
  let body: unknown;
  try {
    response = await fetch(new URL("/api/v1/auth/me", origin), {
      credentials: "omit",
      headers: { Authorization: `Bearer ${token.accessToken}` },
      redirect: "error",
      signal,
    });
    if (response.status === 401) return { kind: "unauthenticated" };
    if (gatewayStatus(response.status)) return { kind: "unreachable" };
    if (!response.ok) return { kind: "error" };
    body = await response.json();
  } catch {
    return { kind: "unreachable" };
  }
  const account = readAccount(body);
  // A login page of a hotel network answers 200 as well.
  return account === null
    ? { kind: "unreachable" }
    : { kind: "verified", account };
}

// A session the server ended and a lost connection fail alike. Only the first
// has made the app forget its token by now.
async function readRenewalFailure(
  credentials: NativeCredentials,
  error: unknown,
): Promise<NativeSessionCheck> {
  const { code, message } = error as { code?: unknown; message?: unknown };
  if (code !== "REFRESH_FAILED" || message === UNREADABLE_CREDENTIALS)
    return { kind: "error" };
  try {
    const { hasRefreshToken } = await credentials.getConfiguration();
    return { kind: hasRefreshToken ? "unreachable" : "unauthenticated" };
  } catch {
    return { kind: "error" };
  }
}

/** 52x and 530 come from a tunnel whose own computer is off. */
export function gatewayStatus(status: number): boolean {
  return (
    (status >= 502 && status <= 504) ||
    (status >= 520 && status <= 527) ||
    status === 530
  );
}

// With a bearer token the server sends an empty CSRF token, so it is neither
// asked for nor kept.
function readAccount(value: unknown): AuthAccount | null {
  if (typeof value !== "object" || value === null) return null;
  const { accountId, username, isInstanceAdmin } = value as Record<
    string,
    unknown
  >;
  return typeof accountId === "string" &&
    accountId !== "" &&
    typeof username === "string" &&
    typeof isInstanceAdmin === "boolean"
    ? { accountId, username, isInstanceAdmin }
    : null;
}
