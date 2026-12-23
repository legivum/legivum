import { describe, expect, it } from "vitest";

import {
  createSessionRecords,
  erasedMarkerBlocks,
  LOCAL_DATA_ERASED_KEY,
  PENDING_REVOCATION_KEY,
  SESSION_HINT_KEY,
} from "./sessionHint";

const origin = "https://library.example";
const accountId = "01989d56-e1db-7d8f-8f38-4f4b5ec04001";

function memoryStorage(): Storage {
  const values = new Map<string, string>();
  return {
    get length() {
      return values.size;
    },
    clear: () => {
      values.clear();
    },
    getItem: (key) => values.get(key) ?? null,
    key: (index) => [...values.keys()][index] ?? null,
    removeItem: (key) => {
      values.delete(key);
    },
    setItem: (key, value) => {
      values.set(key, value);
    },
  };
}

const erased = {
  partitionName: "legivum-offline-abc",
  state: "deleting",
  nonce: "first",
  updatedAt: 5,
} as const;

describe("session records", () => {
  it("round-trips every record", () => {
    const records = createSessionRecords(memoryStorage(), origin);
    expect(records.readHint()).toBeNull();
    expect(records.readPendingRevocation()).toBeNull();
    expect(records.readErased()).toBeNull();

    const hint = { accountId, username: "Reader", verifiedAt: 1 };
    expect(records.writeHint(hint)).toBe(true);
    expect(records.readHint()).toEqual(hint);
    const marker = { accountId, requestedAt: 2 };
    expect(records.writePendingRevocation(marker)).toBe(true);
    expect(records.readPendingRevocation()).toEqual(marker);
    expect(records.writeErased(erased)).toBe(true);
    expect(records.readErased()).toEqual({ kind: "known", ...erased });

    records.clearHint();
    records.clearPendingRevocation();
    records.clearErased();
    expect(records.readHint()).toBeNull();
    expect(records.readPendingRevocation()).toBeNull();
    expect(records.readErased()).toBeNull();
  });

  it("stores no credential even when the caller passes one along", () => {
    const storage = memoryStorage();
    const records = createSessionRecords(storage, origin);
    const account = {
      accountId,
      username: "Reader",
      verifiedAt: 1,
      requestedAt: 1,
      csrfToken: "csrf-canary",
      password: "password-canary",
      setupToken: "setup-canary",
      ...erased,
      cookie: "cookie-canary",
    };
    records.writeHint(account);
    records.writePendingRevocation(account);
    records.writeErased(account);
    const serialized = [
      SESSION_HINT_KEY,
      PENDING_REVOCATION_KEY,
      LOCAL_DATA_ERASED_KEY,
    ]
      .map((key) => storage.getItem(key) ?? "")
      .join("\n");
    expect(serialized).not.toContain("canary");
    // The erased marker names no account at all.
    expect(storage.getItem(LOCAL_DATA_ERASED_KEY)).not.toContain(accountId);
    expect(storage.getItem(LOCAL_DATA_ERASED_KEY)).not.toContain("Reader");
  });

  it.each([
    ["broken JSON", "{"],
    ["another shape", "[]"],
    [
      "an unknown version",
      JSON.stringify({ ...erased, version: 2, instanceOrigin: origin }),
    ],
    [
      "a foreign origin",
      JSON.stringify({
        ...erased,
        accountId,
        username: "Reader",
        verifiedAt: 1,
        requestedAt: 1,
        version: 1,
        instanceOrigin: "https://other.example",
      }),
    ],
  ])("fails closed on %s", (_, raw) => {
    const storage = memoryStorage();
    const records = createSessionRecords(storage, origin);
    for (const key of [
      SESSION_HINT_KEY,
      PENDING_REVOCATION_KEY,
      LOCAL_DATA_ERASED_KEY,
    ])
      storage.setItem(key, raw);
    // No offline access, no sign-in before revocation, no partition opened.
    expect(records.readHint()).toBeNull();
    expect(storage.getItem(SESSION_HINT_KEY)).toBeNull();
    expect(records.readPendingRevocation()).toEqual({
      accountId: null,
      requestedAt: 0,
    });
    expect(records.readErased()).toEqual({ kind: "unknown" });
    expect(erasedMarkerBlocks(records.readErased(), "any partition")).toBe(
      true,
    );
  });

  it("applies a known erased marker only to its partition", () => {
    const records = createSessionRecords(memoryStorage(), origin);
    expect(erasedMarkerBlocks(null, erased.partitionName)).toBe(false);
    records.writeErased(erased);
    expect(erasedMarkerBlocks(records.readErased(), erased.partitionName)).toBe(
      true,
    );
    expect(erasedMarkerBlocks(records.readErased(), "legivum-offline-b")).toBe(
      false,
    );
  });

  it("completes only the deletion that wrote the marker", () => {
    const records = createSessionRecords(memoryStorage(), origin);
    expect(records.markErased("first", 9)).toBe(false);
    expect(records.readErased()).toBeNull();
    records.writeErased(erased);
    expect(records.markErased("second", 9)).toBe(false);
    expect(records.markErased("first", 9)).toBe(true);
    expect(records.readErased()).toMatchObject({
      state: "erased",
      updatedAt: 9,
    });
    expect(records.markErased("first", 10)).toBe(false);
  });

  it("survives storage that throws", () => {
    const blocked = () => {
      throw new Error("blocked");
    };
    const storage = Object.assign(memoryStorage(), {
      getItem: blocked,
      setItem: blocked,
      removeItem: blocked,
    });
    const records = createSessionRecords(storage, origin);
    expect(records.readHint()).toBeNull();
    // Nothing could have been stored, so sessions must not be revoked for it.
    expect(records.readPendingRevocation()).toBeNull();
    expect(records.readErased()).toEqual({ kind: "unknown" });
    expect(
      records.writeHint({ accountId, username: "Reader", verifiedAt: 1 }),
    ).toBe(false);
    expect(records.writeErased(erased)).toBe(false);
    expect(() => {
      records.clearPendingRevocation();
    }).not.toThrow();
  });
});
