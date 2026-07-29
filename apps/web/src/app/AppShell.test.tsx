import { cleanup, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import axe from "axe-core";
import { afterEach, describe, expect, it } from "vitest";
import { I18nextProvider } from "react-i18next";
import { createMemoryRouter, RouterProvider } from "react-router";

import { createAppI18n } from "../shared/i18n/i18n";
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
  it("renders the lazy home route in English by default", async () => {
    await renderApplication();

    expect(
      await screen.findByRole("heading", { name: /keep the books/i }),
    ).toBeVisible();
    expect(screen.getByText("Private by default")).toBeVisible();
    expect(screen.getByRole("link", { name: "Skip to content" })).toBeVisible();
    expect(document.documentElement).toHaveAttribute("lang", "en");
  });

  it("has no detectable semantic accessibility violations", async () => {
    await renderApplication();
    await screen.findByRole("heading", { name: /keep the books/i });

    const results = await axe.run(document.body, {
      rules: {
        "color-contrast": { enabled: false },
      },
    });

    expect(results.violations).toEqual([]);
  });

  it("changes and persists the selected language", async () => {
    const user = userEvent.setup();
    await renderApplication();

    await user.selectOptions(
      await screen.findByRole("combobox", { name: "Language" }),
      "tr",
    );

    expect(
      await screen.findByRole("heading", { name: /kitapları sakla/i }),
    ).toBeVisible();
    expect(document.documentElement).toHaveAttribute("lang", "tr");
    expect(window.localStorage.getItem("legivum.language")).toBe("tr");
  });

  it("renders the localized not-found route", async () => {
    await renderApplication("/missing-page", "tr");

    expect(
      await screen.findByRole("heading", { name: "Bu sayfa rafta değil." }),
    ).toBeVisible();
    expect(
      screen.getByRole("link", { name: "Ana sayfaya dön" }),
    ).toHaveAttribute("href", "/");
  });
});
