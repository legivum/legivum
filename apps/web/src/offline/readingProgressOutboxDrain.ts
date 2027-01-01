import { anySignal } from "../shared/platform/anySignal";
import {
  LOCAL_READING_PROGRESS_DRAIN_LIMIT,
  type LocalDataStore,
  type ReadingProgressOutboxOperation,
  type ReadingProgressOutboxState,
} from "./localDataStore";

const LEASE_DURATION_MS = 30_000;
const REQUEST_TIMEOUT_MS = 15_000;
const INITIAL_RETRY_DELAY_MS = 5_000;
const MAX_RETRY_DELAY_MS = 15 * 60_000;
const MAX_AUTOMATIC_FAILURES = 8;

export type ReadingProgressOutboxStore = Pick<
  LocalDataStore,
  | "claimDueReadingProgress"
  | "completeReadingProgress"
  | "recordReadingProgressFailure"
>;

export type ReadingProgressSyncOutcome =
  | { readonly kind: "applied"; readonly resultingRevision: string }
  | { readonly kind: "retryable"; readonly failureCode: string }
  | { readonly kind: "conflict"; readonly failureCode: string }
  | { readonly kind: "rejected"; readonly failureCode: string }
  | { readonly kind: "intervention"; readonly failureCode: string };

export type ReadingProgressSyncTransport = (
  operation: ReadingProgressOutboxOperation,
  signal?: AbortSignal,
) => Promise<ReadingProgressSyncOutcome>;

export interface DrainReadingProgressOutboxOptions {
  readonly store: ReadingProgressOutboxStore;
  readonly transport: ReadingProgressSyncTransport;
  readonly workerId: string;
  readonly now?: () => number;
  readonly random?: () => number;
  readonly signal?: AbortSignal;
  readonly limit?: number;
}

export interface ReadingProgressDrainResult {
  readonly processed: number;
  readonly applied: number;
  readonly retryable: number;
  readonly terminal: number;
  readonly staleLease: number;
  readonly appliedReadingAttemptIds: readonly string[];
}

export async function drainReadingProgressOutbox({
  store,
  transport,
  workerId,
  now = Date.now,
  random = Math.random,
  signal,
  limit = LOCAL_READING_PROGRESS_DRAIN_LIMIT,
}: DrainReadingProgressOutboxOptions): Promise<ReadingProgressDrainResult> {
  if (
    !Number.isInteger(limit) ||
    limit < 1 ||
    limit > LOCAL_READING_PROGRESS_DRAIN_LIMIT
  ) {
    throw new Error("Invalid reading progress drain limit.");
  }

  let processed = 0;
  let applied = 0;
  let retryable = 0;
  let terminal = 0;
  let staleLease = 0;
  const appliedReadingAttemptIds: string[] = [];

  while (processed < limit && signal?.aborted !== true) {
    const claimTime = now();
    const [operation] = await store.claimDueReadingProgress({
      leaseDurationMs: LEASE_DURATION_MS,
      limit: 1,
      now: claimTime,
      workerId,
    });
    if (operation === undefined) break;
    processed += 1;

    let outcome: ReadingProgressSyncOutcome;
    try {
      const timeoutSignal = AbortSignal.timeout(REQUEST_TIMEOUT_MS);
      const requestSignal =
        signal === undefined
          ? timeoutSignal
          : anySignal([signal, timeoutSignal]);
      outcome = await transport(operation, requestSignal);
    } catch {
      if (signalIsAborted(signal)) break;
      outcome = { kind: "retryable", failureCode: "network" };
    }

    if (outcome.kind === "applied") {
      if (
        await store.completeReadingProgress(operation.operationId, workerId)
      ) {
        applied += 1;
        appliedReadingAttemptIds.push(operation.readingAttemptId);
      } else {
        staleLease += 1;
      }
      continue;
    }

    const failureCount = operation.attemptCount + 1;
    const outcomeTime = now();
    const failure = toStoredFailure(outcome, failureCount, outcomeTime, random);
    if (
      await store.recordReadingProgressFailure(
        operation.operationId,
        workerId,
        failure,
      )
    ) {
      if (failure.state === "Retryable") retryable += 1;
      else terminal += 1;
    } else {
      staleLease += 1;
    }
  }

  return {
    applied,
    appliedReadingAttemptIds,
    processed,
    retryable,
    staleLease,
    terminal,
  };
}

function signalIsAborted(signal: AbortSignal | undefined): boolean {
  return signal?.aborted === true;
}

export function computeReadingProgressRetryDelay(
  failureCount: number,
  randomValue: number,
): number {
  if (!Number.isInteger(failureCount) || failureCount < 1) {
    throw new Error("Invalid reading progress failure count.");
  }
  if (!Number.isFinite(randomValue) || randomValue < 0 || randomValue > 1) {
    throw new Error("Invalid reading progress retry random value.");
  }
  const exponent = Math.min(failureCount - 1, 30);
  const baseDelay = Math.min(
    INITIAL_RETRY_DELAY_MS * 2 ** exponent,
    MAX_RETRY_DELAY_MS,
  );
  const jitterFactor = 0.8 + randomValue * 0.4;
  return Math.min(MAX_RETRY_DELAY_MS, Math.round(baseDelay * jitterFactor));
}

export function classifyReadingProgressSyncFailure(
  status: number,
  failureCode: string | null,
): Exclude<ReadingProgressSyncOutcome, { readonly kind: "applied" }> {
  if (status === 429 || status >= 500) {
    return { kind: "retryable", failureCode: "server_unavailable" };
  }
  if (status === 401) {
    return { kind: "rejected", failureCode: "unauthorized" };
  }
  if (status === 404) {
    return { kind: "rejected", failureCode: "resource_unavailable" };
  }
  if (status === 400 && failureCode === "legivum.sync.csrf_invalid") {
    return { kind: "rejected", failureCode: "session_rejected" };
  }
  if (
    status === 409 &&
    (failureCode === "legivum.sync.revision_conflict" ||
      failureCode === "legivum.sync.state_conflict")
  ) {
    return { kind: "conflict", failureCode };
  }
  if (status === 409 && failureCode === "legivum.sync.operation_id_reused") {
    return { kind: "intervention", failureCode: "operation_id_reused" };
  }
  if (
    status === 400 &&
    (failureCode === "legivum.sync.invalid_operation_id" ||
      failureCode === "legivum.sync.invalid_request")
  ) {
    return { kind: "intervention", failureCode: "invalid_request" };
  }
  return { kind: "intervention", failureCode: `http_${status.toString()}` };
}

function toStoredFailure(
  outcome: Exclude<ReadingProgressSyncOutcome, { readonly kind: "applied" }>,
  failureCount: number,
  now: number,
  random: () => number,
): {
  readonly failureCode: string;
  readonly nextAttemptAt: number;
  readonly state: Exclude<ReadingProgressOutboxState, "Pending">;
} {
  if (outcome.kind === "retryable" && failureCount < MAX_AUTOMATIC_FAILURES) {
    const delay = computeReadingProgressRetryDelay(failureCount, random());
    return {
      failureCode: outcome.failureCode,
      nextAttemptAt: Math.min(Number.MAX_SAFE_INTEGER, now + delay),
      state: "Retryable",
    };
  }
  if (outcome.kind === "retryable") {
    return {
      failureCode: "retry_exhausted",
      nextAttemptAt: now,
      state: "InterventionRequired",
    };
  }
  let state: Exclude<ReadingProgressOutboxState, "Pending" | "Retryable">;
  if (outcome.kind === "conflict") state = "Conflict";
  else if (outcome.kind === "rejected") state = "Rejected";
  else state = "InterventionRequired";
  return { failureCode: outcome.failureCode, nextAttemptAt: now, state };
}
