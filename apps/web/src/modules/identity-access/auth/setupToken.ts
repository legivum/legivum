// The first-administrator setup token arrives only in the URL fragment. It is
// parsed exactly once, stripped from the address bar immediately, and kept in
// process memory. It never touches localStorage, sessionStorage, IndexedDB,
// the query string, the path, logs, or telemetry, and it leaves memory only in
// the setup-completion request body.

const tokenParameter = "token";
export const resetPasswordPath = "/reset-password";

// 32 CSPRNG bytes encoded as unpadded base64url produce exactly 43 characters.
const wellFormedToken = /^v1\.[A-Za-z0-9_-]{43}$/;

let captured = false;
let token: string | null = null;

export function parseSetupToken(hash: string): string | null {
  const raw = hash.startsWith("#") ? hash.slice(1) : hash;
  const value = new URLSearchParams(raw).get(tokenParameter);
  if (value === null) {
    return null;
  }
  const trimmed = value.trim();
  return wellFormedToken.test(trimmed) ? trimmed : null;
}

export function readSetupToken(): string | null {
  if (captured) {
    return token;
  }
  captured = true;

  if (typeof window === "undefined") {
    return null;
  }

  // A password reset link carries a credential of the same shape; it belongs to
  // the reset screen, which captures it under the same rules.
  if (window.location.pathname === resetPasswordPath) {
    return null;
  }

  const { hash } = window.location;
  token = parseSetupToken(hash);
  if (hash.length > 0) {
    clearFragment();
  }
  return token;
}

function clearFragment(): void {
  const url = new URL(window.location.href);
  const cleaned = `${url.pathname}${url.search}`;
  window.history.replaceState(window.history.state, "", cleaned);
}

// Erase the retained token once a successful setup has consumed it. The
// single-parse guard stays set so a StrictMode remount never re-reads the
// (already stripped) fragment and cannot resurrect the credential.
export function clearSetupToken(): void {
  token = null;
}

// Test-only reset so isolated cases can exercise the single-parse guard.
export function resetSetupTokenForTesting(): void {
  captured = false;
  token = null;
}
