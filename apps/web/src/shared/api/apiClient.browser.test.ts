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
    const client = createLegivumApiClient({
      baseUrl: "https://legivum.example",
    });

    const result = await client.GET("/api/v1");

    expect(result.data).toEqual(expected);
    expect(result.error).toBeUndefined();
  });

  it("blocks a browser request without an explicit MSW handler", async () => {
    const errorLog = vi
      .spyOn(console, "error")
      .mockImplementation(() => undefined);
    const warningLog = vi
      .spyOn(console, "warn")
      .mockImplementation(() => undefined);

    try {
      const response = await fetch(
        "https://unhandled.legivum.invalid/resource",
      );

      expect(response.status).toBe(500);
      expect(errorLog).toHaveBeenCalled();
      expect(warningLog).toHaveBeenCalled();
    } finally {
      errorLog.mockRestore();
      warningLog.mockRestore();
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
