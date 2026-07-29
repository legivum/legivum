import { describe, expect, it } from "vitest";

import {
  normalizeLanguage,
  readLanguagePreference,
  writeLanguagePreference,
} from "./languagePreference";

describe("language preferences", () => {
  it("normalizes supported regional languages", () => {
    expect(normalizeLanguage("TR-tr")).toBe("tr");
    expect(normalizeLanguage("en-US")).toBe("en");
  });

  it("falls back to English for an unsupported stored value", () => {
    const storage = { getItem: () => "de" };

    expect(readLanguagePreference(storage)).toBe("en");
  });

  it("defaults to English when no preference was stored", () => {
    const storage = { getItem: () => null };

    expect(readLanguagePreference(storage)).toBe("en");
  });

  it("persists only an explicit supported language", () => {
    let storedValue: string | undefined;
    const storage = {
      setItem: (_key: string, value: string) => {
        storedValue = value;
      },
    };

    writeLanguagePreference(storage, "tr");

    expect(storedValue).toBe("tr");
  });

  it("continues in English when storage is unavailable", () => {
    const storage = {
      getItem: () => {
        throw new Error("Storage is unavailable.");
      },
      setItem: () => {
        throw new Error("Storage is unavailable.");
      },
    };

    expect(readLanguagePreference(storage)).toBe("en");
    expect(() => {
      writeLanguagePreference(storage, "tr");
    }).not.toThrow();
  });
});
