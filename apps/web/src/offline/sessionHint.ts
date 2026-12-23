// Credential-free session records kept in localStorage (M2-AUTH-001, D-128).
// None of them grants access: the hint only says which partition an offline
// cold start may probe, the revocation marker blocks new sessions until the
// old server session is revoked, and the erased marker keeps a deleted
// partition from being recreated until the next explicit sign-in.

export const SESSION_HINT_KEY = "legivum.session-hint.v1";
export const PENDING_REVOCATION_KEY = "legivum.pending-revocation.v1";
export const LOCAL_DATA_ERASED_KEY = "legivum.local-data-erased.v1";

const VERSION = 1;

export interface SessionHint {
  readonly accountId: string;
  readonly username: string;
  readonly verifiedAt: number;
}

export interface PendingRevocation {
  /** `null` when the stored marker was unreadable; it still blocks sign-in. */
  readonly accountId: string | null;
  readonly requestedAt: number;
}

export type ErasureState = "deleting" | "erased";

export type ErasedMarker =
  | {
      readonly kind: "known";
      readonly partitionName: string;
      readonly state: ErasureState;
      readonly nonce: string;
      readonly updatedAt: number;
    }
  | { readonly kind: "unknown" };

export interface SessionRecords {
  readHint(): SessionHint | null;
  writeHint(hint: SessionHint): boolean;
  clearHint(): void;
  readPendingRevocation(): PendingRevocation | null;
  writePendingRevocation(marker: PendingRevocation): boolean;
  clearPendingRevocation(): void;
  readErased(): ErasedMarker | null;
  writeErased(
    marker: Omit<Extract<ErasedMarker, { kind: "known" }>, "kind">,
  ): boolean;
  /**
   * Moves a `deleting` marker to `erased` only if it still carries `nonce`.
   * Callers hold the `legivum-session` lock (localStorage is not atomic
   * across tabs).
   */
  markErased(nonce: string, now: number): boolean;
  clearErased(): void;
}

type StorageSource = Storage | null | (() => Storage | null);

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function isText(value: unknown, maxLength = 512): value is string {
  return (
    typeof value === "string" && value.length > 0 && value.length <= maxLength
  );
}

function isTime(value: unknown): value is number {
  return typeof value === "number" && Number.isFinite(value) && value >= 0;
}

export function createSessionRecords(
  source: StorageSource,
  instanceOrigin: string,
): SessionRecords {
  const storage = (): Storage | null =>
    typeof source === "function" ? source() : source;

  // `undefined` = storage unreadable; `null` = no record.
  function read(key: string): unknown {
    let raw: string | null;
    try {
      raw = storage()?.getItem(key) ?? null;
    } catch {
      return undefined;
    }
    if (raw === null) return null;
    try {
      return JSON.parse(raw) as unknown;
    } catch {
      return { invalid: true };
    }
  }

  function write(key: string, value: Record<string, unknown>): boolean {
    try {
      const target = storage();
      if (target === null) return false;
      target.setItem(key, JSON.stringify(value));
      return true;
    } catch {
      return false;
    }
  }

  function remove(key: string): void {
    try {
      storage()?.removeItem(key);
    } catch {
      // Unwritable storage keeps nothing to remove.
    }
  }

  function belongsHere(value: Record<string, unknown>): boolean {
    return value.version === VERSION && value.instanceOrigin === instanceOrigin;
  }

  const records: SessionRecords = {
    readHint() {
      const value = read(SESSION_HINT_KEY);
      if (value === null || value === undefined) return null;
      if (
        isRecord(value) &&
        belongsHere(value) &&
        isText(value.accountId, 128) &&
        isText(value.username, 256) &&
        isTime(value.verifiedAt)
      ) {
        return {
          accountId: value.accountId,
          username: value.username,
          verifiedAt: value.verifiedAt,
        };
      }
      // A hint is not authority: anything unexpected is dropped.
      remove(SESSION_HINT_KEY);
      return null;
    },
    writeHint(hint) {
      // Built field by field so no credential can ride along.
      return write(SESSION_HINT_KEY, {
        version: VERSION,
        instanceOrigin,
        accountId: hint.accountId,
        username: hint.username,
        verifiedAt: hint.verifiedAt,
      });
    },
    clearHint() {
      remove(SESSION_HINT_KEY);
    },
    readPendingRevocation() {
      const value = read(PENDING_REVOCATION_KEY);
      // Blocked storage never held a marker; it must not end every session.
      if (value === null || value === undefined) return null;
      if (
        isRecord(value) &&
        belongsHere(value) &&
        isText(value.accountId, 128) &&
        isTime(value.requestedAt)
      ) {
        return { accountId: value.accountId, requestedAt: value.requestedAt };
      }
      // Fail closed: an unreadable marker still means "revoke before signing in".
      return { accountId: null, requestedAt: 0 };
    },
    writePendingRevocation(marker) {
      return write(PENDING_REVOCATION_KEY, {
        version: VERSION,
        instanceOrigin,
        accountId: marker.accountId,
        requestedAt: marker.requestedAt,
      });
    },
    clearPendingRevocation() {
      remove(PENDING_REVOCATION_KEY);
    },
    readErased() {
      const value = read(LOCAL_DATA_ERASED_KEY);
      if (value === null) return null;
      if (
        isRecord(value) &&
        belongsHere(value) &&
        isText(value.partitionName, 256) &&
        (value.state === "deleting" || value.state === "erased") &&
        isText(value.nonce, 128) &&
        isTime(value.updatedAt)
      ) {
        return {
          kind: "known",
          partitionName: value.partitionName,
          state: value.state,
          nonce: value.nonce,
          updatedAt: value.updatedAt,
        };
      }
      // Unreadable: keep every partition closed, but never trigger a deletion.
      return { kind: "unknown" };
    },
    writeErased(marker) {
      return write(LOCAL_DATA_ERASED_KEY, {
        version: VERSION,
        instanceOrigin,
        partitionName: marker.partitionName,
        state: marker.state,
        nonce: marker.nonce,
        updatedAt: marker.updatedAt,
      });
    },
    markErased(nonce, now) {
      const current = records.readErased();
      if (
        current?.kind !== "known" ||
        current.state !== "deleting" ||
        current.nonce !== nonce
      )
        return false;
      return records.writeErased({
        ...current,
        state: "erased",
        updatedAt: now,
      });
    },
    clearErased() {
      remove(LOCAL_DATA_ERASED_KEY);
    },
  };
  return records;
}

/** Whether the marker keeps the named partition closed. */
export function erasedMarkerBlocks(
  marker: ErasedMarker | null,
  partitionName: string,
): boolean {
  return (
    marker !== null &&
    (marker.kind === "unknown" || marker.partitionName === partitionName)
  );
}

/** The browser's localStorage, or `null` where reading it throws. */
export function browserLocalStorage(): Storage | null {
  try {
    return typeof window === "undefined" ? null : window.localStorage;
  } catch {
    return null;
  }
}
