import { describe, expect, it, vi } from "vitest";
import {
  createLegivumApiClient,
  type ApiProblemDetails,
  type ApiRootResponse,
} from "./apiClient";
import { unhandledRequestGuard } from "../../test/unhandledRequestGuard";

describe("generated API client", () => {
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
