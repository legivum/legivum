import type { LegivumApiClient } from "../../../shared/api/apiClient";
import type { ReadingProgressOutboxOperation } from "../../../offline/localDataStore";
import {
  classifyReadingProgressSyncFailure,
  type ReadingProgressSyncOutcome,
  type ReadingProgressSyncTransport,
} from "../../../offline/readingProgressOutboxDrain";

export function createReadingProgressSyncTransport(
  client: LegivumApiClient,
): ReadingProgressSyncTransport {
  return (operation, signal) => sendReadingProgress(client, operation, signal);
}

async function sendReadingProgress(
  client: LegivumApiClient,
  operation: ReadingProgressOutboxOperation,
  signal?: AbortSignal,
): Promise<ReadingProgressSyncOutcome> {
  try {
    const { data, error, response } = await client.PUT(
      "/api/v1/sync/operations/{operationId}/reading-progress",
      {
        body: {
          expectedRevision: operation.expectedRevision,
          observedAt: operation.observedAt,
          readingAttemptId: operation.readingAttemptId,
          unit: operation.unit,
          value: operation.value,
        },
        params: {
          header: { "X-CSRF-Token": "managed-by-auth-provider" },
          path: { operationId: operation.operationId },
        },
        ...(signal === undefined ? {} : { signal }),
      },
    );
    if (data !== undefined) {
      const resultingRevision = String(data.resultingRevision);
      if (!/^(0|[1-9][0-9]*)$/u.test(resultingRevision)) {
        return { kind: "intervention", failureCode: "invalid_response" };
      }
      return { kind: "applied", resultingRevision };
    }
    return classifyReadingProgressSyncFailure(
      response.status,
      readProblemCode(error),
    );
  } catch {
    return { kind: "retryable", failureCode: "network" };
  }
}

function readProblemCode(value: unknown): string | null {
  if (
    typeof value === "object" &&
    value !== null &&
    "code" in value &&
    typeof value.code === "string"
  ) {
    return value.code;
  }
  return null;
}
