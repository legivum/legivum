import type { LegivumApiClient } from "../shared/api/apiClient";
import type { LibraryPullPage, LocalDataStore } from "./localDataStore";
import {
  LibraryPullProtocolError,
  parseLibraryPullPage,
} from "./libraryPullProtocol";

export const LIBRARY_PULL_BATCH_LIMIT = 20;
const REQUEST_TIMEOUT_MS = 15_000;

export type LibraryPullOutcome =
  | { readonly kind: "page"; readonly page: LibraryPullPage }
  | { readonly kind: "stale" }
  | { readonly kind: "cursor-invalid" }
  | { readonly kind: "unauthorized" }
  | { readonly kind: "retryable" }
  | { readonly kind: "invalid" }
  | { readonly kind: "cancelled" };
export type LibraryPullTransport = (
  cursor: string | null,
  signal: AbortSignal,
) => Promise<LibraryPullOutcome>;
export type LibraryPullStore = Pick<
  LocalDataStore,
  | "initializeLibrarySync"
  | "readLibrarySyncCheckpoint"
  | "resetLibrarySync"
  | "applyLibraryPullPage"
>;
export interface LibraryPullResult {
  readonly status:
    | "caught-up"
    | "more"
    | "unauthorized"
    | "retryable"
    | "invalid"
    | "storage-error"
    | "cancelled";
  readonly requests: number;
  readonly applied: number;
  readonly visibleChanged: boolean;
}

export function createLibraryPullTransport(
  client: LegivumApiClient,
): LibraryPullTransport {
  return async (cursor, signal) => {
    if (isAborted(signal)) return { kind: "cancelled" };
    try {
      const { data, error, response } = await client.GET(
        "/api/v1/sync/libraries",
        {
          signal,
          params: {
            query: { limit: 100, ...(cursor === null ? {} : { cursor }) },
          },
        },
      );
      if (isAborted(signal)) return { kind: "cancelled" };
      if (response.status === 401) return { kind: "unauthorized" };
      if (
        response.status === 410 &&
        error?.code === "legivum.sync.cursor_stale"
      )
        return { kind: "stale" };
      if (
        response.status === 400 &&
        error?.code === "legivum.sync.cursor_invalid"
      )
        return { kind: "cursor-invalid" };
      if (response.status === 429 || response.status >= 500)
        return { kind: "retryable" };
      if (response.status !== 200 || data === undefined)
        return { kind: "invalid" };
      return { kind: "page", page: parseLibraryPullPage(data) };
    } catch (error) {
      if (isAborted(signal)) return { kind: "cancelled" };
      return {
        kind:
          error instanceof LibraryPullProtocolError ||
          error instanceof SyntaxError
            ? "invalid"
            : "retryable",
      };
    }
  };
}

/** One bounded run. Its caller yields before continuing a remaining backlog. */
export async function drainLibraryPull({
  store,
  transport,
  signal,
  now = Date.now,
  limit = LIBRARY_PULL_BATCH_LIMIT,
}: {
  readonly store: LibraryPullStore;
  readonly transport: LibraryPullTransport;
  readonly signal?: AbortSignal;
  readonly now?: () => number;
  readonly limit?: number;
}): Promise<LibraryPullResult> {
  if (!Number.isInteger(limit) || limit < 1 || limit > LIBRARY_PULL_BATCH_LIMIT)
    throw new RangeError("Invalid library pull batch limit.");
  let requests = 0;
  let applied = 0;
  let visibleChanged = false;
  let reset = false;
  const result = (status: LibraryPullResult["status"]): LibraryPullResult => ({
    status,
    requests,
    applied,
    visibleChanged,
  });
  try {
    if (signal?.aborted === true) return result("cancelled");
    await store.initializeLibrarySync(now());
    while (requests < limit) {
      if (isAborted(signal)) return result("cancelled");
      const checkpoint = await store.readLibrarySyncCheckpoint();
      if (checkpoint === null) return result("storage-error");
      const timeout = AbortSignal.timeout(REQUEST_TIMEOUT_MS);
      const requestSignal =
        signal === undefined ? timeout : AbortSignal.any([signal, timeout]);
      requests += 1;
      let outcome: LibraryPullOutcome;
      try {
        outcome = await transport(checkpoint.cursor, requestSignal);
      } catch {
        outcome = { kind: isAborted(signal) ? "cancelled" : "retryable" };
      }
      if (isAborted(signal)) return result("cancelled");
      if (outcome.kind === "cancelled") return result("cancelled");
      if (outcome.kind === "unauthorized") {
        visibleChanged =
          (await store.resetLibrarySync(checkpoint.revision, now())) ||
          visibleChanged;
        return result("unauthorized");
      }
      if (outcome.kind === "stale" || outcome.kind === "cursor-invalid") {
        if (reset || checkpoint.cursor === null) return result("invalid");
        const changed = await store.resetLibrarySync(
          checkpoint.revision,
          now(),
        );
        if (!changed) return result("more");
        reset = true;
        visibleChanged = true;
        continue;
      }
      if (outcome.kind === "retryable" || outcome.kind === "invalid")
        return result(outcome.kind);
      const at = now();
      const committed = await store.applyLibraryPullPage(
        checkpoint.revision,
        outcome.page,
        at,
      );
      if (!committed) return result("more");
      applied += 1;
      visibleChanged =
        visibleChanged ||
        (outcome.page.phase === "Changes" && outcome.page.items.length > 0) ||
        (!outcome.page.hasMore &&
          (checkpoint.offlineAccessExpiresAt === null ||
            Date.parse(checkpoint.offlineAccessExpiresAt) <= at));
      if (!outcome.page.hasMore) return result("caught-up");
    }
    return result("more");
  } catch (error) {
    if (isAborted(signal)) return result("cancelled");
    return result(
      error instanceof LibraryPullProtocolError ? "invalid" : "storage-error",
    );
  }
}
function isAborted(signal: AbortSignal | undefined): boolean {
  return signal?.aborted === true;
}
