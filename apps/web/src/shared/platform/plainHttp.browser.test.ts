import { afterEach, expect, it, vi } from "vitest";

import { copyText } from "./copyText";
import { createRandomId } from "./randomId";
import { sha256Hex } from "./sha256";

afterEach(() => {
  vi.restoreAllMocks();
  document.body.replaceChildren();
});

it("makes version 4 identifiers that do not repeat", () => {
  const ids = Array.from({ length: 500 }, createRandomId);
  expect(new Set(ids).size).toBe(500);
  for (const id of ids)
    expect(id).toMatch(
      /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/u,
    );
});

it("computes the digest the browser computes", async () => {
  // Every length around the padding of one and two blocks, and other letters.
  const texts = Array.from({ length: 130 }, (_, length) => "a".repeat(length));
  for (const text of [...texts, "http://umbrel.local:8095\nİğüşöç 📚"]) {
    const digest = await crypto.subtle.digest(
      "SHA-256",
      new TextEncoder().encode(text),
    );
    const expected = [...new Uint8Array(digest)]
      .map((value) => value.toString(16).padStart(2, "0"))
      .join("");
    expect(sha256Hex(text)).toBe(expected);
  }
});

it("copies without the clipboard of encrypted addresses", async () => {
  vi.spyOn(navigator, "clipboard", "get").mockReturnValue(
    undefined as unknown as Clipboard,
  );
  const button = document.createElement("button");
  document.body.append(button);
  button.focus();
  let copied = "";
  const copy = vi.spyOn(document, "execCommand").mockImplementation(() => {
    copied = (document.activeElement as HTMLTextAreaElement).value;
    return true;
  });
  await copyText("https://example.org/#token");
  expect(copy).toHaveBeenCalledWith("copy");
  expect(copied).toBe("https://example.org/#token");
  expect(document.activeElement).toBe(button);
  expect(document.querySelector("textarea")).toBeNull();

  copy.mockReturnValue(false);
  await expect(copyText("x")).rejects.toThrow("could not be copied");
});
