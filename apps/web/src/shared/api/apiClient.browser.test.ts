import { describe, expect, it, vi } from "vitest";
import {
  createLegivumApiClient,
  type ApiProblemDetails,
  type ApiRootResponse,
} from "./apiClient";
import { unhandledRequestGuard } from "../../test/unhandledRequestGuard";
import type { components } from "./generated/schema";

describe("generated API client", () => {
  it("reads typed library sync pages without losing bigint version precision", async () => {
    const expected: components["schemas"]["LibraryPullResponse"] = {
      phase: "Changes",
      items: [
        {
          libraryId: "11111111-1111-4111-8111-111111111111",
          version: "9007199254740993",
          state: "Removed",
        },
      ],
      nextCursor: "opaque-account-cursor",
      hasMore: false,
      offlineAccessExpiresAt: "2026-12-14T00:00:00Z",
    };
    const client = createLegivumApiClient({
      baseUrl: "https://legivum.example",
      fetch: (input) => {
        const request = new Request(input);
        expect(new URL(request.url).searchParams.get("limit")).toBe("500");
        return Promise.resolve(
          new Response(JSON.stringify(expected), {
            headers: { "Content-Type": "application/json" },
          }),
        );
      },
    });
    const response = await client.GET("/api/v1/sync/libraries", {
      params: { query: { limit: 500 } },
    });
    expect(response.data?.items[0]?.version).toBe("9007199254740993");
    expect(response.error).toBeUndefined();
    // @ts-expect-error Sync versions must survive beyond Number.MAX_SAFE_INTEGER.
    const unsafe: components["schemas"]["LibraryPullItemResponse"]["version"] = 1;
    void unsafe;
  });

  it("calls the English versioned API route and parses its generated type", async () => {
    const expected: ApiRootResponse = {
      name: "Legivum",
      apiVersion: "v1",
    };
    const client = createLegivumApiClient({
      baseUrl: "https://legivum.example",
    });

    const result = await client.GET("/api/v1");

    expect(result.data).toEqual(expected);
    expect(result.error).toBeUndefined();
  });

  it("fails tests that make requests without explicit MSW handlers", async () => {
    const errorLog = vi
      .spyOn(console, "error")
      .mockImplementation(() => undefined);
    const externalUrl = "https://unhandled.legivum.invalid/resource";
    const sameOriginUrl = new URL("/api/v1/unhandled", window.location.origin)
      .href;

    try {
      const outcomes = await Promise.all(
        [externalUrl, sameOriginUrl].map((url) =>
          fetch(url).then(
            () => "resolved",
            () => "blocked",
          ),
        ),
      );

      expect(outcomes).toEqual(["blocked", "resolved"]);
      expect(errorLog).toHaveBeenCalledTimes(2);
      expect(() => {
        unhandledRequestGuard.assertNoUnhandledRequests();
      }).toThrow(
        `Unhandled browser requests: GET ${externalUrl}, GET ${sameOriginUrl}`,
      );
    } finally {
      unhandledRequestGuard.reset();
      errorLog.mockRestore();
    }
  });

  it("keeps RFC 9457 status numeric in the generated contract", () => {
    const numericStatus: ApiProblemDetails["status"] = 500;
    // @ts-expect-error RFC 9457 status is a JSON number, never a string.
    const stringStatus: ApiProblemDetails["status"] = "500";

    expect(numericStatus).toBe(500);
    void stringStatus;
  });
});
