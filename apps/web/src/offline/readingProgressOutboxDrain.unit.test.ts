import { describe, expect, it, vi } from "vitest";

import type { ReadingProgressOutboxOperation } from "./localDataStore";
import {
  classifyReadingProgressSyncFailure,
  computeReadingProgressRetryDelay,
  drainReadingProgressOutbox,
  type ReadingProgressOutboxStore,
  type ReadingProgressSyncTransport,
} from "./readingProgressOutboxDrain";

const now = Date.parse("2026-08-30T12:00:00.000Z");

describe("reading progress outbox drain", () => {
  it("removes an applied operation using the current lease owner", async () => {
    const operation = queuedOperation();
    const store = outboxStore([operation]);
    const transport = vi.fn<ReadingProgressSyncTransport>().mockResolvedValue({
      kind: "applied",
      resultingRevision: "4",
    });

    const result = await drainReadingProgressOutbox({
      now: () => now,
      random: () => 0.5,
      store,
      transport,
      workerId: "worker-a",
    });

    expect(result).toMatchObject({ applied: 1, processed: 1 });
    expect(transport).toHaveBeenCalledWith(operation, expect.any(AbortSignal));
    expect(store.completeReadingProgress).toHaveBeenCalledWith(
      operation.operationId,
      "worker-a",
    );
  });

  it("schedules a lost response and later replays the same operation ID", async () => {
    const firstAttempt = queuedOperation();
    const secondAttempt = { ...firstAttempt, attemptCount: 1 };
    const firstStore = outboxStore([firstAttempt]);
    const secondStore = outboxStore([secondAttempt]);
    const transport = vi
      .fn<ReadingProgressSyncTransport>()
      .mockResolvedValueOnce({ kind: "retryable", failureCode: "network" })
      .mockResolvedValueOnce({ kind: "applied", resultingRevision: "4" });

    await drainReadingProgressOutbox({
      now: () => now,
      random: () => 0,
      store: firstStore,
      transport,
      workerId: "worker-a",
    });
    expect(firstStore.recordReadingProgressFailure).toHaveBeenCalledWith(
      firstAttempt.operationId,
      "worker-a",
      {
        failureCode: "network",
        nextAttemptAt: now + 4_000,
        state: "Retryable",
      },
    );

    await drainReadingProgressOutbox({
      now: () => now + 4_000,
      random: () => 0.5,
      store: secondStore,
      transport,
      workerId: "worker-b",
    });
    expect(transport.mock.calls.map(([item]) => item.operationId)).toEqual([
      firstAttempt.operationId,
      firstAttempt.operationId,
    ]);
  });

  it("moves the eighth retryable failure to intervention", async () => {
    const operation = { ...queuedOperation(), attemptCount: 7 };
    const store = outboxStore([operation]);

    await drainReadingProgressOutbox({
      now: () => now,
      random: () => 0.5,
      store,
      transport: () =>
        Promise.resolve({
          kind: "retryable",
          failureCode: "server_unavailable",
        }),
      workerId: "worker-a",
    });

    expect(store.recordReadingProgressFailure).toHaveBeenCalledWith(
      operation.operationId,
      "worker-a",
      {
        failureCode: "retry_exhausted",
        nextAttemptAt: now,
        state: "InterventionRequired",
      },
    );
  });

  it("leaves the lease untouched when the caller aborts an in-flight send", async () => {
    const operation = queuedOperation();
    const store = outboxStore([operation]);
    const controller = new AbortController();

    const result = await drainReadingProgressOutbox({
      now: () => now,
      signal: controller.signal,
      store,
      transport: () => {
        controller.abort();
        return Promise.reject(new DOMException("Aborted", "AbortError"));
      },
      workerId: "worker-a",
    });

    expect(result).toMatchObject({ processed: 1, retryable: 0, terminal: 0 });
    expect(store.completeReadingProgress).not.toHaveBeenCalled();
    expect(store.recordReadingProgressFailure).not.toHaveBeenCalled();
  });

  it.each([
    [400, "legivum.sync.csrf_invalid", "rejected"],
    [400, "legivum.sync.invalid_request", "intervention"],
    [401, "legivum.identity.unauthorized", "rejected"],
    [404, "legivum.sync.not_found", "rejected"],
    [409, "legivum.sync.revision_conflict", "conflict"],
    [409, "legivum.sync.state_conflict", "conflict"],
    [409, "legivum.sync.operation_id_reused", "intervention"],
    [429, null, "retryable"],
    [503, null, "retryable"],
    [418, "unexpected-untrusted-code", "intervention"],
  ] as const)(
    "classifies HTTP %s and %s as %s",
    (status, failureCode, expectedKind) => {
      expect(classifyReadingProgressSyncFailure(status, failureCode).kind).toBe(
        expectedKind,
      );
    },
  );

  it("bounds deterministic exponential backoff with jitter", () => {
    expect(computeReadingProgressRetryDelay(1, 0)).toBe(4_000);
    expect(computeReadingProgressRetryDelay(1, 1)).toBe(6_000);
    expect(computeReadingProgressRetryDelay(8, 0.5)).toBe(640_000);
    expect(computeReadingProgressRetryDelay(32, 1)).toBe(900_000);
  });
});

function queuedOperation(): ReadingProgressOutboxOperation {
  return {
    attemptCount: 0,
    createdAt: now,
    expectedRevision: "3",
    failureCode: null,
    leaseExpiresAt: now + 30_000,
    leaseOwner: "worker-a",
    nextAttemptAt: now,
    observedAt: "2026-08-30T11:59:00.000Z",
    operationId: "018f1e3a-7a00-7000-8000-000000000001",
    readingId: "reading-1",
    readingAttemptId: "attempt-1",
    state: "Pending",
    unit: "Page",
    value: 48,
  };
}

function outboxStore(
  claims: readonly ReadingProgressOutboxOperation[],
): ReadingProgressOutboxStore & {
  completeReadingProgress: ReturnType<typeof vi.fn>;
  recordReadingProgressFailure: ReturnType<typeof vi.fn>;
} {
  const claimDueReadingProgress = vi
    .fn<ReadingProgressOutboxStore["claimDueReadingProgress"]>()
    .mockResolvedValueOnce(claims)
    .mockResolvedValue([]);
  return {
    claimDueReadingProgress,
    completeReadingProgress: vi.fn().mockResolvedValue(true),
    recordReadingProgressFailure: vi.fn().mockResolvedValue(true),
  };
}
