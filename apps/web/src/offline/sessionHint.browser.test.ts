import { expect, it, vi } from "vitest";

import { browserLocalStorage, createSessionRecords } from "./sessionHint";

const hint = {
  accountId: "01989d56-e1db-7d8f-8f38-4f4b5ec04001",
  username: "Reader",
  verifiedAt: 1,
};

it("keeps records in the browser's own storage", () => {
  createSessionRecords(browserLocalStorage, window.location.origin).writeHint(
    hint,
  );
  expect(
    createSessionRecords(
      browserLocalStorage,
      window.location.origin,
    ).readHint(),
  ).toEqual(hint);
});

it("reports a full or blocked storage instead of throwing", () => {
  const records = createSessionRecords(
    browserLocalStorage,
    window.location.origin,
  );
  vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
    throw new DOMException("full", "QuotaExceededError");
  });
  expect(records.writeHint(hint)).toBe(false);
  vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
    throw new DOMException("blocked", "SecurityError");
  });
  expect(records.readHint()).toBeNull();
  expect(records.readErased()).toEqual({ kind: "unknown" });
});
