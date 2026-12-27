import { SystemBars, SystemBarsStyle } from "@capacitor/core";

import type { ThemePreference } from "../ui/themePreference";

const systemIsDark = "(prefers-color-scheme: dark)";
let chosen: ThemePreference = "system";

// The page reaches behind Android's bars, so their clock and icons must stand
// out from the theme the reader chose, which need not be the phone's.
export function matchSystemBars(preference: ThemePreference): void {
  chosen = preference;
  const dark =
    preference === "system"
      ? window.matchMedia(systemIsDark).matches
      : preference === "dark";
  void SystemBars.setStyle({
    style: dark ? SystemBarsStyle.Dark : SystemBarsStyle.Light,
  }).catch(() => {
    // The bars keep the phone's own colours.
  });
}

export function followSystemTheme(): void {
  window.matchMedia(systemIsDark).addEventListener("change", () => {
    matchSystemBars(chosen);
  });
}
