import { describe, expect, it, vi } from "vitest";

import { createUuidV7 } from "./uuidV7";

describe("createUuidV7", () => {
  it("works on HTTP origins without the secure-context randomUUID API", () => {
    vi.stubGlobal("crypto", {
      getRandomValues: globalThis.crypto.getRandomValues.bind(
        globalThis.crypto,
      ),
    });
    try {
      const first = createUuidV7();
      expect(first).toMatch(
        /^[0-9a-f]{8}-[0-9a-f]{4}-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/,
      );
      expect(createUuidV7()).not.toBe(first);
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it("encodes the timestamp, version and RFC variant with injected randomness", () => {
    const value = createUuidV7(0x0123456789ab, (bytes) => bytes.fill(0xff));

    expect(value).toBe("01234567-89ab-7fff-bfff-ffffffffffff");
  });

  it.each([-1, Number.NaN, 0x1_0000_0000_0000])(
    "rejects the invalid timestamp %s",
    (timestamp) => {
      expect(() => createUuidV7(timestamp, (bytes) => bytes.fill(0))).toThrow(
        "Invalid UUIDv7 timestamp",
      );
    },
  );
});
