import { parseSetupToken, resetPasswordPath } from "./setupToken";

// A password reset credential arrives only in the URL fragment of
// /reset-password. Like the setup token it is parsed exactly once, stripped
// from the address bar immediately and kept only in process memory until the
// reset request consumes it.

let captured = false;
let token: string | null = null;

export function readResetToken(): string | null {
  if (captured) return token;
  captured = true;
  if (typeof window === "undefined") return null;

  const { hash, pathname } = window.location;
  token = pathname === resetPasswordPath ? parseSetupToken(hash) : null;
  if (hash.length > 0 && pathname === resetPasswordPath) {
    const url = new URL(window.location.href);
    window.history.replaceState(
      window.history.state,
      "",
      `${url.pathname}${url.search}`,
    );
  }
  return token;
}

export function clearResetToken(): void {
  token = null;
}

// Test-only reset so isolated cases can exercise the single-parse guard.
export function resetResetTokenForTesting(): void {
  captured = false;
  token = null;
}
