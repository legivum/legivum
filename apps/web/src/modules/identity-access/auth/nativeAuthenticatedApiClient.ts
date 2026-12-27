import {
  createLegivumApiClient,
  type LegivumApiClient,
} from "../../../shared/api/apiClient";
import type { NativeAccessToken } from "../native/nativeAuthBridge";
import { gatewayStatus, UNREADABLE_CREDENTIALS } from "./nativeSessionCheck";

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
    const token = await getAccessToken().catch(rejectAsUnreachable);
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
    if (isGatewayAnswer(response)) throw serverAway();
    if (response.status === 401) {
      onUnauthorized(generation);
    }
    return response;
  };

  return bearerFetch;
}

// Screens open their saved copy after the error a browser gives without a
// connection. The app learns of a missing server in two more ways.
const serverAway = () => new TypeError("The server did not answer.");

/** A client for the time before the server has confirmed the session. */
export function createUnreachableApiClient(baseUrl: string): LegivumApiClient {
  return createLegivumApiClient({
    baseUrl: new URL(baseUrl).origin,
    fetch: () => Promise.reject(serverAway()),
  });
}

function rejectAsUnreachable(error: unknown): never {
  const { code, message } = error as { code?: unknown; message?: unknown };
  if (code === "REFRESH_FAILED" && message !== UNREADABLE_CREDENTIALS)
    throw serverAway();
  throw error;
}

// What stands in front of the server answers for it; Legivum's own errors are
// always JSON.
function isGatewayAnswer(response: Response): boolean {
  return (
    gatewayStatus(response.status) &&
    !/\bjson\b/iu.test(response.headers.get("Content-Type") ?? "")
  );
}
