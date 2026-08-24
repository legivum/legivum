import { describe, expect, it, vi } from "vitest";

import { readAndClearJoinCredential } from "./joinCredential";

describe("join invitation credential", () => {
  it("captures a canonical fragment and clears it before requests can run", () => {
    const credential = `v1.${"A".repeat(43)}`;
    const replaceState = vi.fn();

    expect(
      readAndClearJoinCredential(
        { pathname: "/join", search: "", hash: `#${credential}` },
        { state: null, replaceState },
      ),
    ).toBe(credential);
    expect(replaceState).toHaveBeenCalledWith(null, "", "/join");
  });

  it("clears and rejects malformed fragments", () => {
    const replaceState = vi.fn();

    expect(
      readAndClearJoinCredential(
        { pathname: "/join", search: "?source=invite", hash: "#invalid" },
        { state: { safe: true }, replaceState },
      ),
    ).toBeNull();
    expect(replaceState).toHaveBeenCalledWith(
      { safe: true },
      "",
      "/join?source=invite",
    );
  });
});
