export type ThemePreference = "system" | "light" | "dark";

export const themePreferences: readonly ThemePreference[] = [
  "system",
  "light",
  "dark",
];

const storageKey = "legivum.theme";

export function readThemePreference(): ThemePreference {
  try {
    const stored = window.localStorage.getItem(storageKey);
    return stored === "light" || stored === "dark" ? stored : "system";
  } catch {
    return "system";
  }
}

// "system" removes the attribute so the operating system's preference applies.
export function applyThemePreference(preference: ThemePreference): void {
  const root = document.documentElement;
  if (preference === "system") delete root.dataset.theme;
  else root.dataset.theme = preference;
}

export function storeThemePreference(preference: ThemePreference): void {
  applyThemePreference(preference);
  try {
    if (preference === "system") window.localStorage.removeItem(storageKey);
    else window.localStorage.setItem(storageKey, preference);
  } catch {
    // The choice still applies for this visit.
  }
}
