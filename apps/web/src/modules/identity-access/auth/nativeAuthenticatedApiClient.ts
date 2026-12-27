import {
  createLegivumApiClient,
  type LegivumApiClient,
} from "../../../shared/api/apiClient";
import type { NativeAccessToken } from "../native/nativeAuthBridge";

export type NativeAuthenticatedApiClientOptions = Readonly<{
  baseUrl: string;
  getAccessToken: () => Promise<NativeAccessToken>;
  /** The session the request belongs to. */
  getSessionGeneration: () => number;
  /** Told which session was refused; a later one is not affected. */
  onUnauthorized: (generation: number) => void;
  fetch?: typeof globalThis.fetch;
}>;

export function createNativeAuthenticatedApiClient({
  baseUrl,
  getAccessToken,
  getSessionGeneration,
  onUnauthorized,
  fetch = globalThis.fetch,
}: NativeAuthenticatedApiClientOptions): LegivumApiClient {
  return createLegivumApiClient({
    baseUrl: new URL(baseUrl).origin,
    fetch: createNativeAuthenticatedApiFetch({
      baseUrl,
      getAccessToken,
      getSessionGeneration,
      onUnauthorized,
      fetch,
    }),
  });
}

export function createNativeAuthenticatedApiFetch({
  baseUrl,
  getAccessToken,
  getSessionGeneration,
  onUnauthorized,
  fetch = globalThis.fetch,
}: NativeAuthenticatedApiClientOptions): typeof globalThis.fetch {
  const origin = new URL(baseUrl).origin;
  const bearerFetch: typeof globalThis.fetch = async (input, init) => {
    const request = new Request(input, init);
    const url = new URL(request.url);
    if (
      url.origin !== origin ||
      (url.pathname !== "/api/v1" && !url.pathname.startsWith("/api/v1/"))
    ) {
      throw new Error(
        "Authenticated API requests must stay on the configured instance.",
      );
    }

    request.signal.throwIfAborted();
    const generation = getSessionGeneration();
    const token = await getAccessToken();
    request.signal.throwIfAborted();
    if (!token.authenticated) {
      onUnauthorized(generation);
      throw new Error("Native authentication is required.");
    }

    const headers = new Headers(request.headers);
    headers.set("Authorization", `Bearer ${token.accessToken}`);
    headers.delete("X-CSRF-Token");
    const response = await fetch(
      new Request(request, {
        credentials: "omit",
        headers,
        redirect: "error",
      }),
    );
    if (response.redirected) {
      throw new Error("Authenticated API redirects are not allowed.");
    }
    if (response.status === 401) {
      onUnauthorized(generation);
    }
    return response;
  };

  return bearerFetch;
}
