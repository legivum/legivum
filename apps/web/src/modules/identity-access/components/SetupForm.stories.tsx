import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { I18nextProvider } from "react-i18next";

import { createAppI18n } from "../../../shared/i18n/i18n";
import { SetupForm } from "./SetupForm";

const enI18n = await createAppI18n({ storage: { getItem: () => null } });
const trI18n = await createAppI18n({ storage: { getItem: () => "tr" } });

const meta = {
  title: "Identity/Setup form",
  component: SetupForm,
  args: {
    onSubmit: () => undefined,
  },
  decorators: [
    (Story, context) => (
      <I18nextProvider
        i18n={context.parameters.language === "tr" ? trI18n : enI18n}
      >
        <div className="mx-auto min-h-96 max-w-md bg-canvas p-8 text-ink">
          <Story />
        </div>
      </I18nextProvider>
    ),
  ],
} satisfies Meta<typeof SetupForm>;

export default meta;

type Story = StoryObj<typeof meta>;

export const English: Story = {
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("button", { name: "Create administrator" }),
    ).toBeVisible();
  },
};

export const ExpiredLink: Story = {
  args: {
    errorMessage:
      "Setup could not be completed. The link may have expired, or the details were invalid. Generate a new setup link and try again.",
  },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("alert")).toBeVisible();
  },
};

export const Turkish: Story = {
  parameters: { language: "tr" },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("button", { name: "Yöneticiyi oluştur" }),
    ).toBeVisible();
  },
};
