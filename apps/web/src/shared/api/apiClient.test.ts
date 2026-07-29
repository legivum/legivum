import { describe, expect, it, vi } from "vitest";
import {
  createLegivumApiClient,
  type ApiProblemDetails,
  type ApiRootResponse,
} from "./apiClient";

describe("generated API client", () => {
  it("calls the English versioned API route and parses its generated type", async () => {
    const expected: ApiRootResponse = {
      name: "Legivum",
      apiVersion: "v1",
    };
    const fetchMock = vi.fn<typeof globalThis.fetch>((input) => {
      const request = input instanceof Request ? input : new Request(input);

      expect(request.method).toBe("GET");
      expect(request.url).toBe("https://legivum.example/api/v1");

      return Promise.resolve(
        new Response(JSON.stringify(expected), {
          headers: { "content-type": "application/json" },
          status: 200,
        }),
      );
    });
    const client = createLegivumApiClient({
      baseUrl: "https://legivum.example",
      fetch: fetchMock,
    });

    const result = await client.GET("/api/v1");

    expect(result.data).toEqual(expected);
    expect(result.error).toBeUndefined();
    expect(fetchMock).toHaveBeenCalledOnce();
  });

  it("keeps RFC 9457 status numeric in the generated contract", () => {
    const numericStatus: ApiProblemDetails["status"] = 500;
    // @ts-expect-error RFC 9457 status is a JSON number, never a string.
    const stringStatus: ApiProblemDetails["status"] = "500";

    expect(numericStatus).toBe(500);
    void stringStatus;
  });
});
