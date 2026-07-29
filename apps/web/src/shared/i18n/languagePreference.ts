export const supportedLanguages = ["en", "tr"] as const;
export type SupportedLanguage = (typeof supportedLanguages)[number];

const languageStorageKey = "legivum.language";
const fallbackLanguage: SupportedLanguage = "en";

function isSupportedLanguage(value: string): value is SupportedLanguage {
  return supportedLanguages.some((language) => language === value);
}

export function normalizeLanguage(value: string | null | undefined) {
  const normalized = value?.trim().toLowerCase().split("-")[0];
  return normalized !== undefined && isSupportedLanguage(normalized)
    ? normalized
    : fallbackLanguage;
}

export function readLanguagePreference(
  storage: Pick<Storage, "getItem"> | undefined,
): SupportedLanguage {
  let storedLanguage: string | null | undefined;

  try {
    storedLanguage = storage?.getItem(languageStorageKey);
  } catch {
    storedLanguage = null;
  }

  return storedLanguage === null || storedLanguage === undefined
    ? fallbackLanguage
    : normalizeLanguage(storedLanguage);
}

export function writeLanguagePreference(
  storage: Pick<Storage, "setItem"> | undefined,
  language: SupportedLanguage,
): void {
  try {
    storage?.setItem(languageStorageKey, language);
  } catch {
    // Language changes must still work when browser storage is unavailable.
  }
}

export function getBrowserStorage(): Storage | undefined {
  if (typeof window === "undefined") {
    return undefined;
  }

  try {
    return window.localStorage;
  } catch {
    return undefined;
  }
}
