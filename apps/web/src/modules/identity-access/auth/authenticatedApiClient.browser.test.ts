import { describe, expect, it, vi } from "vitest";

import { createAuthenticatedApiFetch } from "./authenticatedApiClient";
import { createLegivumApiClient } from "../../../shared/api/apiClient";

const createAuthenticatedApiClient = (
  options: Parameters<typeof createAuthenticatedApiFetch>[0],
) =>
  createLegivumApiClient({
    baseUrl: new URL(options.baseUrl).origin,
    fetch: createAuthenticatedApiFetch(options),
  });

const origin = "https://legivum.example";

function fakeFetch(
  handler: (request: Request) => Response | Promise<Response>,
): typeof globalThis.fetch {
  return async (input: RequestInfo | URL, init?: RequestInit) =>
    handler(new Request(input, init));
}

describe("authenticated API client", () => {
  it("rejects cross-origin and non-versioned requests before I/O", async () => {
    const transport = vi.fn<typeof globalThis.fetch>();
    const guardedFetch = createAuthenticatedApiFetch({
      baseUrl: origin,
      getCsrfToken: () => "private-token",
      getAuthenticationGeneration: () => 1,
      onUnauthorized: vi.fn(),
      fetch: transport,
    });

    await expect(
      guardedFetch("https://outside.example/api/v1/libraries"),
    ).rejects.toThrow(/versioned API/i);
    await expect(guardedFetch(`${origin}/libraries`)).rejects.toThrow(
      /versioned API/i,
    );
    expect(transport).not.toHaveBeenCalled();
  });

  it("rejects a mutation when no private CSRF token is available", async () => {
    const transport = vi.fn<typeof globalThis.fetch>();
    const guardedFetch = createAuthenticatedApiFetch({
      baseUrl: origin,
      getCsrfToken: () => null,
      getAuthenticationGeneration: () => 1,
      onUnauthorized: vi.fn(),
      fetch: transport,
    });

    await expect(
      guardedFetch(`${origin}/api/v1/libraries`, { method: "POST" }),
    ).rejects.toThrow(/cannot be started/i);
    expect(transport).not.toHaveBeenCalled();
  });

  it("overrides caller CSRF and forces same-origin no-redirect transport", async () => {
    let sentRequest: Request | undefined;
    const client = createAuthenticatedApiClient({
      baseUrl: origin,
      getCsrfToken: () => "private-token",
      getAuthenticationGeneration: () => 1,
      onUnauthorized: vi.fn(),
      fetch: fakeFetch((request) => {
        sentRequest = request;
        return Response.json(
          {
            id: crypto.randomUUID(),
            name: "Istanbul",
            description: null,
            isVisibleOnProfile: false,
            role: "Owner",
            createdAt: new Date().toISOString(),
          },
          { status: 201 },
        );
      }),
    });

    await client.POST("/api/v1/libraries", {
      body: {
        name: "Istanbul",
        description: null,
        isVisibleOnProfile: false,
      },
      params: {
        header: {
          "Idempotency-Key": crypto.randomUUID(),
          "X-CSRF-Token": "caller-token",
        },
      },
    });

    expect(sentRequest?.headers.get("x-csrf-token")).toBe("private-token");
    expect(sentRequest?.credentials).toBe("same-origin");
    expect(sentRequest?.redirect).toBe("error");
  });

  it("rejects a redirected response and invalidates a rejected session", async () => {
    const onUnauthorized = vi.fn();
    const redirected = new Response(null, { status: 200 });
    Object.defineProperty(redirected, "redirected", { value: true });
    const redirectedFetch = createAuthenticatedApiFetch({
      baseUrl: origin,
      getCsrfToken: () => "private-token",
      getAuthenticationGeneration: () => 1,
      onUnauthorized,
      fetch: fakeFetch(() => redirected),
    });

    await expect(redirectedFetch(`${origin}/api/v1/libraries`)).rejects.toThrow(
      /redirects are not allowed/i,
    );

    const unauthorizedFetch = createAuthenticatedApiFetch({
      baseUrl: origin,
      getCsrfToken: () => "private-token",
      getAuthenticationGeneration: () => 1,
      onUnauthorized,
      fetch: fakeFetch(() => new Response(null, { status: 401 })),
    });
    await unauthorizedFetch(`${origin}/api/v1/libraries`);
    expect(onUnauthorized).toHaveBeenCalledOnce();
  });

  it("ignores a stale unauthorized response after authentication changes", async () => {
    let releaseResponse!: () => void;
    const responseGate = new Promise<void>((resolve) => {
      releaseResponse = resolve;
    });
    let authenticationGeneration = 1;
    const onUnauthorized = vi.fn();
    const guardedFetch = createAuthenticatedApiFetch({
      baseUrl: origin,
      getCsrfToken: () => "private-token",
      getAuthenticationGeneration: () => authenticationGeneration,
      onUnauthorized,
      fetch: fakeFetch(async () => {
        await responseGate;
        return new Response(null, { status: 401 });
      }),
    });

    const staleRequest = guardedFetch(`${origin}/api/v1/libraries`);
    authenticationGeneration = 2;
    releaseResponse();
    await staleRequest;

    expect(onUnauthorized).not.toHaveBeenCalled();
  });
});
