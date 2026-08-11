import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { I18nextProvider } from "react-i18next";

import { createAppI18n } from "../../../shared/i18n/i18n";
import { LoginForm } from "./LoginForm";

const enI18n = await createAppI18n({ storage: { getItem: () => null } });
const trI18n = await createAppI18n({ storage: { getItem: () => "tr" } });

const meta = {
  title: "Identity/Login form",
  component: LoginForm,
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
} satisfies Meta<typeof LoginForm>;

export default meta;

type Story = StoryObj<typeof meta>;

export const English: Story = {
  play: async ({ canvas }) => {
    await expect(canvas.getByLabelText("Username")).toBeVisible();
    await expect(canvas.getByLabelText("Password")).toBeVisible();
  },
};

export const InvalidCredentials: Story = {
  args: {
    errorMessage: "The username or password is incorrect.",
  },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("alert")).toBeVisible();
  },
};

export const Submitting: Story = {
  args: {
    pending: true,
  },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("button", { name: "Signing in…" }),
    ).toBeDisabled();
  },
};

export const Turkish: Story = {
  parameters: { language: "tr" },
  play: async ({ canvas }) => {
    await expect(canvas.getByLabelText("Kullanıcı adı")).toBeVisible();
  },
};
