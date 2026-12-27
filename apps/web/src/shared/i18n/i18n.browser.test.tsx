import { cleanup, render, screen } from "@testing-library/react";
import type { BackendModule } from "i18next";
import { I18nextProvider } from "react-i18next";
import { afterEach, describe, expect, it, vi } from "vitest";
import { userEvent } from "vitest/browser";

import { Menu } from "../ui/Menu";
import { createAppI18n } from "./i18n";
import { LanguageMenuItems } from "./LanguageSwitcher";

const languagePreferenceKey = "legivum.language";

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  window.localStorage.clear();
});

async function openMenu() {
  window.localStorage.setItem(languagePreferenceKey, "en");
  const i18n = await createAppI18n({ storage: window.localStorage });
  render(
    <I18nextProvider i18n={i18n}>
      <Menu label="Account">
        <LanguageMenuItems />
      </Menu>
    </I18nextProvider>,
  );
  await userEvent.click(screen.getByRole("button", { name: "Account" }));
  return i18n;
}

describe("the texts of a language", () => {
  it("come when the reader changes to it", async () => {
    const i18n = await openMenu();
    expect(i18n.hasResourceBundle("tr", "translation")).toBe(false);

    await userEvent.click(screen.getByText("Türkçe"));

    await vi.waitFor(() => {
      expect(i18n.t("ui.close")).toBe("Kapat");
    });
    expect(window.localStorage.getItem(languagePreferenceKey)).toBe("tr");
  });

  it("leave the page as it is when they do not come", async () => {
    const i18n = await openMenu();
    const files = (
      i18n.services.backendConnector as unknown as { backend: BackendModule }
    ).backend;
    vi.spyOn(files, "read").mockImplementation((_language, _texts, done) => {
      done(new Error("offline"), null);
    });

    await userEvent.click(screen.getByText("Türkçe"));

    expect(i18n.language).toBe("en");
    expect(window.localStorage.getItem(languagePreferenceKey)).toBe("en");
  });
});
