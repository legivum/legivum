import type { Meta, StoryObj } from "@storybook/react-vite";
import { I18nextProvider } from "react-i18next";
import { expect } from "storybook/test";

import { createAppI18n } from "../../../shared/i18n/i18n";
import { AuthContext, type AuthContextValue } from "../auth/authContext";
import { PendingRevocationNote } from "./PendingRevocationNote";

const enI18n = await createAppI18n({ storage: { getItem: () => null } });
const trI18n = await createAppI18n({ storage: { getItem: () => "tr" } });

const meta = {
  title: "Identity/Pending revocation note",
  component: PendingRevocationNote,
  parameters: { pendingRevocation: "pending" },
  decorators: [
    (Story, context) => (
      <I18nextProvider
        i18n={context.parameters.language === "tr" ? trI18n : enI18n}
      >
        <AuthContext
          value={
            {
              pendingRevocation: context.parameters.pendingRevocation as string,
            } as unknown as AuthContextValue
          }
        >
          <div className="mx-auto max-w-md bg-canvas p-8 text-ink">
            <Story />
          </div>
        </AuthContext>
      </I18nextProvider>
    ),
  ],
} satisfies Meta<typeof PendingRevocationNote>;

export default meta;

type Story = StoryObj<typeof meta>;

export const Waiting: Story = {
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("status")).toHaveTextContent(
      /isn't closed on the server yet/u,
    );
  },
};

export const Revoking: Story = {
  parameters: { pendingRevocation: "revoking" },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("status")).toHaveTextContent(/Closing/u);
  },
};

export const Turkish: Story = {
  parameters: { language: "tr" },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("status")).toBeVisible();
  },
};
