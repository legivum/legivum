import {
  createLegivumApiClient,
  type LegivumApiClient,
} from "../../../shared/api/apiClient";

const safeMethods = new Set(["GET", "HEAD", "OPTIONS"]);

export type AuthenticatedApiClientOptions = Readonly<{
  baseUrl: string;
  getCsrfToken: () => string | null;
  getAuthenticationGeneration: () => number;
  onUnauthorized: () => void;
  fetch?: typeof globalThis.fetch;
}>;

export function createAuthenticatedApiClient({
  baseUrl,
  getCsrfToken,
  getAuthenticationGeneration,
  onUnauthorized,
  fetch = globalThis.fetch,
}: AuthenticatedApiClientOptions): LegivumApiClient {
  const guardedFetch = createAuthenticatedApiFetch({
    baseUrl,
    getCsrfToken,
    getAuthenticationGeneration,
    onUnauthorized,
    fetch,
  });
  return createLegivumApiClient({
    baseUrl: new URL(baseUrl).origin,
    fetch: guardedFetch,
  });
}

export function createAuthenticatedApiFetch({
  baseUrl,
  getCsrfToken,
  getAuthenticationGeneration,
  onUnauthorized,
  fetch = globalThis.fetch,
}: AuthenticatedApiClientOptions): typeof globalThis.fetch {
  const origin = new URL(baseUrl).origin;

  const guardedFetch: typeof globalThis.fetch = async (input, init) => {
    const requestAuthenticationGeneration = getAuthenticationGeneration();
    const request = new Request(input, init);
    const url = new URL(request.url);
    if (
      url.origin !== origin ||
      (url.pathname !== "/api/v1" && !url.pathname.startsWith("/api/v1/"))
    ) {
      throw new Error(
        "Authenticated API requests must stay on the versioned API.",
      );
    }

    const headers = new Headers(request.headers);
    if (!safeMethods.has(request.method.toUpperCase())) {
      const csrfToken = getCsrfToken();
      if (csrfToken === null || csrfToken.length === 0) {
        throw new Error("An authenticated mutation cannot be started.");
      }
      headers.set("X-CSRF-Token", csrfToken);
    }

    const guardedRequest = new Request(request, {
      credentials: "same-origin",
      headers,
      redirect: "error",
    });
    const response = await fetch(guardedRequest);
    if (response.redirected) {
      throw new Error("Authenticated API redirects are not allowed.");
    }
    if (
      response.status === 401 &&
      getAuthenticationGeneration() === requestAuthenticationGeneration
    ) {
      onUnauthorized();
    }
    return response;
  };

  return guardedFetch;
}
