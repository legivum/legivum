export function readAuthorizationReturnUrl(
  search: string,
  origin: string,
): string | null {
  const candidate = new URLSearchParams(search).get("returnUrl");
  if (
    candidate === null ||
    !candidate.startsWith("/") ||
    candidate.startsWith("//")
  ) {
    return null;
  }
  try {
    const url = new URL(candidate, origin);
    return url.origin === origin && url.pathname === "/connect/authorize"
      ? `${url.pathname}${url.search}`
      : null;
  } catch {
    return null;
  }
}
