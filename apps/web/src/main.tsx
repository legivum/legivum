import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { I18nextProvider } from "react-i18next";
import { RouterProvider } from "react-router";

import { createAppRouter } from "./app/router";
import "./app/styles.css";
import { createAppI18n } from "./shared/i18n/i18n";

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
}

void bootstrap();
