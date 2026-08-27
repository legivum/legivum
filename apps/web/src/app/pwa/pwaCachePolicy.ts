export const PWA_NAVIGATION_FALLBACK_DENYLIST = [
  /^\/api(?:\/|$)/i,
  /^\/auth(?:\/|$)/i,
  /^\/login(?:\/|$)/i,
  /^\/setup(?:\/|$)/i,
  /^\/join(?:\/|$)/i,
  /^\/health(?:\/|$)/i,
  /^\/openapi(?:\/|$)/i,
] as const;

export interface PwaNavigationRequest {
  readonly appOrigin: string;
  readonly method: string;
  readonly mode: string;
  readonly requestUrl: string;
}

export function shouldUsePwaNavigationFallback(
  request: PwaNavigationRequest,
): boolean {
  if (request.method.toUpperCase() !== "GET" || request.mode !== "navigate") {
    return false;
  }

  try {
    const appOrigin = new URL(request.appOrigin).origin;
    const requestUrl = new URL(request.requestUrl);
    if (
      requestUrl.origin !== appOrigin ||
      requestUrl.username.length > 0 ||
      requestUrl.password.length > 0
    ) {
      return false;
    }

    return !PWA_NAVIGATION_FALLBACK_DENYLIST.some((pattern) =>
      pattern.test(requestUrl.pathname),
    );
  } catch {
    return false;
  }
}
