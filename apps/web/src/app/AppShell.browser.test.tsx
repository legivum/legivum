import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { userEvent } from "vitest/browser";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";

import { createAppI18n } from "../shared/i18n/i18n";
import { apiWorker } from "../test/mocks/apiWorker";
import {
  authenticatedMe,
  setupStatus,
  unauthenticatedMe,
} from "../test/mocks/identityHandlers";
import { appRoutes } from "./router";

afterEach(() => {
  cleanup();
  window.localStorage.clear();
  document.documentElement.lang = "en";
});

async function renderApplication(path = "/", storedLanguage?: "en" | "tr") {
  if (storedLanguage !== undefined) {
    window.localStorage.setItem("legivum.language", storedLanguage);
  }

  const i18n = await createAppI18n({
    storage: window.localStorage,
  });
  const router = createMemoryRouter(appRoutes, {
    initialEntries: [path],
  });

  render(
    <I18nextProvider i18n={i18n}>
      <RouterProvider router={router} />
    </I18nextProvider>,
  );

  return { i18n };
}

describe("application shell", () => {
  it("renders the signed-in shell in English by default", async () => {
    apiWorker.use(authenticatedMe(), setupStatus(false));
    await renderApplication();

    expect(window.navigator.userAgent).not.toContain("jsdom");
    expect(
      await screen.findByRole("heading", { name: /^hello,/i }),
    ).toBeVisible();
    // The desktop bar and the mobile tab bar share one label; CSS shows one.
    expect(
      screen.getAllByRole("navigation", { name: "Main" }).length,
    ).toBeGreaterThan(0);
    expect(screen.getByRole("link", { name: "Skip to content" })).toBeVisible();
    expect(document.documentElement).toHaveAttribute("lang", "en");
  });

  it("changes and persists the selected language", async () => {
    apiWorker.use(authenticatedMe(), setupStatus(false));
    await renderApplication();

    await screen.findByRole("heading", { name: /^hello,/i });
    await userEvent.click(screen.getByRole("button", { name: "Account" }));
    await userEvent.click(screen.getByRole("menuitem", { name: "Türkçe" }));

    expect(
      await screen.findByRole("heading", { name: /^merhaba/i }),
    ).toBeVisible();
    expect(document.documentElement).toHaveAttribute("lang", "tr");
    expect(window.localStorage.getItem("legivum.language")).toBe("tr");
  });

  it("renders the localized not-found route", async () => {
    apiWorker.use(unauthenticatedMe(), setupStatus(false));
    await renderApplication("/missing-page", "tr");

    expect(
      await screen.findByRole("heading", { name: "Bu sayfa rafta değil." }),
    ).toBeVisible();
    expect(
      screen.getByRole("link", { name: "Ana sayfaya dön" }),
    ).toHaveAttribute("href", "/");
  });
});
