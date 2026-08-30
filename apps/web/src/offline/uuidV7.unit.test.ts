import { describe, expect, it } from "vitest";

import { createUuidV7 } from "./uuidV7";

describe("createUuidV7", () => {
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
