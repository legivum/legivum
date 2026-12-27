import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { I18nextProvider } from "react-i18next";
import { RouterProvider } from "react-router";

import { createAppRouter } from "./app/router";
import { registerPwaServiceWorker } from "./app/pwa/registerServiceWorker";
import "./app/styles.css";
import { createAppI18n } from "./shared/i18n/i18n";
import { installNativeBackHandling } from "./shared/platform/nativeBackButton";
import { turnOffPageZoom } from "./shared/platform/nativePageZoom";
import {
  followSystemTheme,
  matchSystemBars,
} from "./shared/platform/nativeSystemBars";
import { isNativeAndroidApp } from "./shared/platform/runtimePlatform";
import {
  applyThemePreference,
  readThemePreference,
} from "./shared/ui/themePreference";

// Apply the reader's theme before the first paint.
applyThemePreference(readThemePreference());
if (isNativeAndroidApp()) {
  installNativeBackHandling();
  turnOffPageZoom();
  matchSystemBars(readThemePreference());
  followSystemTheme();
}

async function bootstrap(): Promise<void> {
  const rootElement = document.querySelector<HTMLElement>("#root");

  if (rootElement === null) {
    throw new Error("The application root element is missing.");
  }

  const i18n = await createAppI18n();
  const router = createAppRouter();

  document.documentElement.lang = i18n.resolvedLanguage ?? "en";

  createRoot(rootElement).render(
    <StrictMode>
      <I18nextProvider i18n={i18n}>
        <RouterProvider router={router} />
      </I18nextProvider>
    </StrictMode>,
  );

  // PWA installation is an enhancement; registration failure must not prevent
  // the online application from starting.
  void registerPwaServiceWorker().catch(() => undefined);
}

void bootstrap();
