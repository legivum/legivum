import { describe, expect, it } from "vitest";

import { parseSetupToken } from "./setupToken";

const validToken = `v1.${"A".repeat(43)}`;

describe("parseSetupToken", () => {
  it("extracts a well-formed token from the fragment", () => {
    expect(parseSetupToken(`#token=${validToken}`)).toBe(validToken);
    expect(parseSetupToken(`token=${validToken}`)).toBe(validToken);
  });

  it("returns null when no token parameter is present", () => {
    expect(parseSetupToken("")).toBeNull();
    expect(parseSetupToken("#")).toBeNull();
    expect(parseSetupToken("#other=value")).toBeNull();
  });

  it("rejects malformed tokens", () => {
    expect(parseSetupToken("#token=")).toBeNull();
    expect(parseSetupToken("#token=v1.short")).toBeNull();
    expect(parseSetupToken(`#token=v2.${"A".repeat(43)}`)).toBeNull();
    expect(parseSetupToken(`#token=v1.${"A".repeat(43)}!`)).toBeNull();
    expect(parseSetupToken(`#token=v1.${"=".repeat(43)}`)).toBeNull();
  });
});
