import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { I18nextProvider } from "react-i18next";

import { createAppI18n } from "./i18n";
import { LanguageSwitcher } from "./LanguageSwitcher";

const storyI18n = await createAppI18n({
  storage: {
    getItem: () => null,
  },
});

const meta = {
  title: "Foundation/Language switcher",
  component: LanguageSwitcher,
  decorators: [
    (Story) => (
      <I18nextProvider i18n={storyI18n}>
        <div className="min-h-40 bg-canvas p-8 text-ink">
          <Story />
        </div>
      </I18nextProvider>
    ),
  ],
  async beforeEach() {
    window.localStorage.clear();
    await storyI18n.changeLanguage("en");
  },
} satisfies Meta<typeof LanguageSwitcher>;

export default meta;

type Story = StoryObj<typeof meta>;

export const ChangesLanguage: Story = {
  play: async ({ canvas, userEvent }) => {
    await userEvent.click(canvas.getByRole("button", { name: "Language EN" }));
    await userEvent.click(canvas.getByRole("menuitem", { name: "Türkçe" }));

    // The texts of the language come first.
    await userEvent.click(
      await canvas.findByRole("button", { name: "Dil TR" }),
    );
    await expect(
      canvas.getByRole("menuitem", { name: "Türkçe" }),
    ).toBeVisible();
    await expect(window.localStorage.getItem("legivum.language")).toBe("tr");
  },
};
