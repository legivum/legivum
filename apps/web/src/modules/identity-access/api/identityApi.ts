import {
  createLegivumApiClient,
  type LegivumApiClient,
} from "../../../shared/api/apiClient";

export type AuthenticatedAccount = Readonly<{
  accountId: string;
  username: string;
  isInstanceAdmin: boolean;
  csrfToken: string;
}>;

let client: LegivumApiClient | undefined;

function getClient(): LegivumApiClient {
  client ??= createLegivumApiClient({ baseUrl: window.location.origin });
  return client;
}

/** Bounds session checks so a stalled network falls back to offline access. */
export const SESSION_REQUEST_TIMEOUT_MS = 8_000;

export type CurrentAccountResult =
  | { readonly kind: "authenticated"; readonly account: AuthenticatedAccount }
  | { readonly kind: "unauthenticated" }
  // The instance did not answer: no network, a timeout, a gateway error, or
  // something else (such as a captive portal) answering in its place.
  | { readonly kind: "unreachable" }
  | { readonly kind: "error" };

function isGatewayFailure(status: number): boolean {
  return status === 502 || status === 503 || status === 504;
}

function isAuthenticatedAccount(value: unknown): value is AuthenticatedAccount {
  if (typeof value !== "object" || value === null) return false;
  const account = value as Record<string, unknown>;
  return (
    typeof account.accountId === "string" &&
    account.accountId.length > 0 &&
    typeof account.username === "string" &&
    typeof account.isInstanceAdmin === "boolean" &&
    typeof account.csrfToken === "string" &&
    account.csrfToken.length > 0
  );
}

export async function fetchCurrentAccount(
  timeoutMs = SESSION_REQUEST_TIMEOUT_MS,
): Promise<CurrentAccountResult> {
  try {
    const { data, response } = await getClient().GET("/api/v1/auth/me", {
      signal: AbortSignal.timeout(timeoutMs),
    });
    if (response.ok) {
      return isAuthenticatedAccount(data)
        ? { kind: "authenticated", account: data }
        : { kind: "unreachable" };
    }
    if (response.status === 401) return { kind: "unauthenticated" };
    return {
      kind: isGatewayFailure(response.status) ? "unreachable" : "error",
    };
  } catch {
    // A network failure, a timeout, or a success body that is not JSON.
    return { kind: "unreachable" };
  }
}

export type SetupStatusResult =
  | {
      readonly kind: "ok";
      readonly setupRequired: boolean;
      readonly acceptsCode: boolean;
    }
  | { readonly kind: "error" };

export async function fetchSetupStatus(): Promise<SetupStatusResult> {
  try {
    const { data } = await getClient().GET("/api/v1/setup/status");
    if (data !== undefined) {
      return {
        kind: "ok",
        setupRequired: data.setupRequired,
        acceptsCode: data.acceptsCode,
      };
    }
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export type LoginOutcome =
  | { readonly kind: "authenticated"; readonly account: AuthenticatedAccount }
  | { readonly kind: "invalid" }
  | { readonly kind: "rateLimited" }
  | { readonly kind: "error" };

export async function login(
  username: string,
  password: string,
  signal: AbortSignal | null = null,
): Promise<LoginOutcome> {
  try {
    const { data, response } = await getClient().POST("/api/v1/auth/login", {
      body: { username, password },
      signal,
    });
    if (data !== undefined) {
      return { kind: "authenticated", account: data };
    }
    if (response.status === 401) {
      return { kind: "invalid" };
    }
    if (response.status === 429) {
      return { kind: "rateLimited" };
    }
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export type SetupOutcome =
  | { readonly kind: "authenticated"; readonly account: AuthenticatedAccount }
  | { readonly kind: "invalid" }
  | { readonly kind: "error" };

export async function completeSetup(
  credential: string,
  username: string,
  password: string,
  signal: AbortSignal | null = null,
): Promise<SetupOutcome> {
  try {
    const { data, response } = await getClient().POST(
      "/api/v1/setup/complete",
      {
        body: { credential, username, password },
        signal,
      },
    );
    if (data !== undefined) {
      return { kind: "authenticated", account: data };
    }
    if (response.status === 400) {
      return { kind: "invalid" };
    }
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export type LogoutResult =
  "revoked" | "csrf-rejected" | "unreachable" | "error";

export async function logout(
  csrfToken: string,
  timeoutMs = SESSION_REQUEST_TIMEOUT_MS,
): Promise<LogoutResult> {
  try {
    const { response } = await getClient().POST("/api/v1/auth/logout", {
      params: {
        header: { "X-CSRF-Token": csrfToken },
      },
      signal: AbortSignal.timeout(timeoutMs),
    });
    if (response.status === 204) return "revoked";
    if (response.status === 400) return "csrf-rejected";
    return isGatewayFailure(response.status) ? "unreachable" : "error";
  } catch {
    return "unreachable";
  }
}

export type PasswordResetOutcome =
  "reset" | "invalid" | "weak-password" | "rate-limited" | "error";

export async function completePasswordReset(
  credential: string,
  password: string,
): Promise<PasswordResetOutcome> {
  try {
    const { response, error } = await getClient().POST(
      "/api/v1/password-reset/complete",
      { body: { credential, password } },
    );
    if (response.status === 204) return "reset";
    if (response.status === 400) {
      // The password is checked before the link, so this keeps the link usable.
      const code = (error as { code?: unknown } | undefined)?.code;
      return code === "legivum.identity.password_reset_password_invalid"
        ? "weak-password"
        : "invalid";
    }
    if (response.status === 429) return "rate-limited";
    return "error";
  } catch {
    return "error";
  }
}
