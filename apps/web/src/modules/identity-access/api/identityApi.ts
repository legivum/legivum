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

export type CurrentAccountResult =
  | { readonly kind: "authenticated"; readonly account: AuthenticatedAccount }
  | { readonly kind: "unauthenticated" }
  | { readonly kind: "error" };

export async function fetchCurrentAccount(): Promise<CurrentAccountResult> {
  try {
    const { data, response } = await getClient().GET("/api/v1/auth/me");
    if (data !== undefined) {
      return { kind: "authenticated", account: data };
    }
    if (response.status === 401) {
      return { kind: "unauthenticated" };
    }
    return { kind: "error" };
  } catch {
    return { kind: "error" };
  }
}

export type SetupStatusResult =
  | { readonly kind: "ok"; readonly setupRequired: boolean }
  | { readonly kind: "error" };

export async function fetchSetupStatus(): Promise<SetupStatusResult> {
  try {
    const { data } = await getClient().GET("/api/v1/setup/status");
    if (data !== undefined) {
      return { kind: "ok", setupRequired: data.setupRequired };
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
): Promise<LoginOutcome> {
  try {
    const { data, response } = await getClient().POST("/api/v1/auth/login", {
      body: { username, password },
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
): Promise<SetupOutcome> {
  try {
    const { data, response } = await getClient().POST(
      "/api/v1/setup/complete",
      {
        body: { credential, username, password },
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

export type LogoutResult = "success" | "error";

export async function logout(csrfToken: string): Promise<LogoutResult> {
  try {
    const { response } = await getClient().POST("/api/v1/auth/logout", {
      params: {
        header: { "X-CSRF-Token": csrfToken },
      },
    });
    return response.status === 204 ? "success" : "error";
  } catch {
    return "error";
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
