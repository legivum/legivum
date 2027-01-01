import { describe, expect, it, vi } from "vitest";
import type { NativeAccessToken } from "../native/nativeAuthBridge";

import { createNativeAuthenticatedApiFetch } from "./nativeAuthenticatedApiClient";
import { createLegivumApiClient } from "../../../shared/api/apiClient";

const createNativeAuthenticatedApiClient = (
  options: Parameters<typeof createNativeAuthenticatedApiFetch>[0],
) =>
  createLegivumApiClient({
    baseUrl: new URL(options.baseUrl).origin,
    fetch: createNativeAuthenticatedApiFetch(options),
  });

const origin = "https://books.example";
const validToken = () =>
  Promise.resolve<NativeAccessToken>({
    authenticated: true,
    accessToken: "memory-only-token",
    expiresAtMillis: Date.now() + 60_000,
  });

describe("native authenticated API client", () => {
  it.each([true, false])(
    "cancels token resolution (%s)",
    async (authenticated) => {
      let complete: ((token: NativeAccessToken) => void) | undefined;
      const token = new Promise<NativeAccessToken>((resolve) => {
        complete = resolve;
      });
      const transport = vi.fn(() => Promise.resolve(Response.json([])));
      const onUnauthorized = vi.fn();
      const client = createNativeAuthenticatedApiClient({
        baseUrl: origin,
        getAccessToken: () => token,
        getSessionGeneration: () => 1,
        onUnauthorized,
        fetch: transport,
      });
      const controller = new AbortController();
      const result = client.GET("/api/v1/libraries", {
        params: { query: { limit: 20 } },
        signal: controller.signal,
      });
      controller.abort();
      complete?.(
        authenticated
          ? {
              authenticated: true,
              accessToken: "cancelled-memory-token",
              expiresAtMillis: Date.now() + 60_000,
            }
          : { authenticated: false },
      );
      await expect(result).rejects.toThrow();
      expect(transport).not.toHaveBeenCalled();
      expect(onUnauthorized).not.toHaveBeenCalled();
    },
  );
  it("adds a memory token, omits credentials and removes CSRF", async () => {
    let sent: Request | undefined;
    const client = createNativeAuthenticatedApiClient({
      baseUrl: origin,
      getAccessToken: () =>
        Promise.resolve({
          authenticated: true,
          accessToken: "memory-only-token",
          expiresAtMillis: Date.now() + 60_000,
        }),
      getSessionGeneration: () => 1,
      onUnauthorized: vi.fn(),
      fetch: (input, init) => {
        sent = new Request(input, init);
        return Promise.resolve(Response.json([]));
      },
    });

    await client.GET("/api/v1/libraries", {
      params: { query: { limit: 20 } },
    });

    expect(sent?.headers.get("authorization")).toBe("Bearer memory-only-token");
    expect(sent?.headers.has("x-csrf-token")).toBe(false);
    expect(sent?.credentials).toBe("omit");
  });

  it("rejects cross-instance requests before token or network access", async () => {
    const getAccessToken = vi.fn();
    const transport = vi.fn();
    const guardedFetch = createNativeAuthenticatedApiFetch({
      baseUrl: origin,
      getAccessToken,
      getSessionGeneration: () => 1,
      onUnauthorized: vi.fn(),
      fetch: transport,
    });

    await expect(
      guardedFetch("https://attacker.example/api/v1/libraries"),
    ).rejects.toThrow(/configured instance/i);
    await expect(guardedFetch(`${origin}/connect/token`)).rejects.toThrow(
      /configured instance/i,
    );
    expect(getAccessToken).not.toHaveBeenCalled();
    expect(transport).not.toHaveBeenCalled();
  });

  it("invalidates native state on a rejected bearer token", async () => {
    const onUnauthorized = vi.fn();
    const client = createNativeAuthenticatedApiClient({
      baseUrl: origin,
      getAccessToken: () =>
        Promise.resolve({
          authenticated: true,
          accessToken: "rejected",
          expiresAtMillis: Date.now() + 60_000,
        }),
      getSessionGeneration: () => 1,
      onUnauthorized,
      fetch: () => Promise.resolve(new Response(null, { status: 401 })),
    });

    await client.GET("/api/v1/libraries", {
      params: { query: { limit: 20 } },
    });
    expect(onUnauthorized).toHaveBeenCalledOnce();
  });

  it.each([
    [
      "a token that cannot be renewed",
      () =>
        Promise.reject(
          Object.assign(new Error("Session renewal failed."), {
            code: "REFRESH_FAILED",
          }),
        ),
      () => Promise.resolve(Response.json({})),
    ],
    [
      "a tunnel without its server",
      undefined,
      () =>
        Promise.resolve(
          new Response("<h1>error 1033</h1>", {
            status: 530,
            headers: { "Content-Type": "text/html" },
          }),
        ),
    ],
  ] as const)(
    "reports %s like a lost connection",
    async (_name, getToken, transport) => {
      const onUnauthorized = vi.fn();
      const client = createNativeAuthenticatedApiClient({
        baseUrl: origin,
        getAccessToken: getToken ?? validToken,
        getSessionGeneration: () => 1,
        onUnauthorized,
        fetch: transport,
      });
      await expect(
        client.GET("/api/v1/libraries", { params: { query: { limit: 1 } } }),
      ).rejects.toBeInstanceOf(TypeError);
      expect(onUnauthorized).not.toHaveBeenCalled();
    },
  );

  it("keeps an error the server itself reports", async () => {
    const client = createNativeAuthenticatedApiClient({
      baseUrl: origin,
      getAccessToken: validToken,
      getSessionGeneration: () => 1,
      onUnauthorized: vi.fn(),
      fetch: () =>
        Promise.resolve(
          new Response("{}", {
            status: 503,
            headers: { "Content-Type": "application/problem+json" },
          }),
        ),
    });
    const { response } = await client.GET("/api/v1/libraries", {
      params: { query: { limit: 1 } },
    });
    expect(response.status).toBe(503);
  });
});
