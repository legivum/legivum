import { describe, expect, it } from "vitest";
import { HttpResponse, http } from "msw";

import { createLegivumApiClient } from "../../../shared/api/apiClient";
import { apiWorker } from "../../../test/mocks/apiWorker";
import type { ReadingProgressOutboxOperation } from "../../../offline/localDataStore";
import { createReadingProgressSyncTransport } from "./readingProgressSyncTransport";

const operation = {
  attemptCount: 0,
  createdAt: Date.parse("2026-08-30T12:00:00.000Z"),
  expectedRevision: "3",
  failureCode: null,
  leaseExpiresAt: Date.parse("2026-08-30T12:00:30.000Z"),
  leaseOwner: "worker-a",
  nextAttemptAt: Date.parse("2026-08-30T12:00:00.000Z"),
  observedAt: "2026-08-30T11:59:00.000Z",
  operationId: "018f1e3a-7a00-7000-8000-000000000001",
  readingId: "0198ba45-4b40-7d87-b299-5099e34e0a01",
  readingAttemptId: "0198ba45-4b40-7d87-b299-5099e34e0a02",
  state: "Pending",
  unit: "Page",
  value: 48,
} as const satisfies ReadingProgressOutboxOperation;

describe("reading progress sync transport", () => {
  it("uses the generated typed endpoint and returns the server revision", async () => {
    let receivedBody: unknown;
    let receivedCsrf: string | null = null;
    apiWorker.use(
      http.put(
        "/api/v1/sync/operations/:operationId/reading-progress",
        async ({ params, request }) => {
          expect(params.operationId).toBe(operation.operationId);
          receivedBody = await request.json();
          receivedCsrf = request.headers.get("x-csrf-token");
          return HttpResponse.json({
            outcome: "Applied",
            resultingRevision: 4,
          });
        },
      ),
    );
    const transport = createReadingProgressSyncTransport(
      createLegivumApiClient({ baseUrl: window.location.origin }),
    );

    await expect(transport(operation)).resolves.toEqual({
      kind: "applied",
      resultingRevision: "4",
    });
    expect(receivedBody).toEqual({
      expectedRevision: "3",
      observedAt: operation.observedAt,
      readingAttemptId: operation.readingAttemptId,
      unit: "Page",
      value: 48,
    });
    expect(receivedCsrf).toBe("managed-by-auth-provider");
  });

  it("maps a typed revision conflict without retaining raw problem data", async () => {
    apiWorker.use(
      http.put("/api/v1/sync/operations/:operationId/reading-progress", () =>
        HttpResponse.json(
          {
            code: "legivum.sync.revision_conflict",
            detail: "private server detail must not be stored",
            status: 409,
            traceId: "trace-test",
          },
          { status: 409 },
        ),
      ),
    );
    const transport = createReadingProgressSyncTransport(
      createLegivumApiClient({ baseUrl: window.location.origin }),
    );

    const outcome = await transport(operation);

    expect(outcome).toEqual({
      failureCode: "legivum.sync.revision_conflict",
      kind: "conflict",
    });
    expect(JSON.stringify(outcome)).not.toContain("private server detail");
    expect(JSON.stringify(outcome)).not.toContain("trace-test");
  });

  it("turns a network interruption into a stable retryable result", async () => {
    apiWorker.use(
      http.put("/api/v1/sync/operations/:operationId/reading-progress", () =>
        HttpResponse.error(),
      ),
    );
    const transport = createReadingProgressSyncTransport(
      createLegivumApiClient({ baseUrl: window.location.origin }),
    );

    await expect(transport(operation)).resolves.toEqual({
      failureCode: "network",
      kind: "retryable",
    });
  });
});
