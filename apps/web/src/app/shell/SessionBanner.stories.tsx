import type { Meta, StoryObj } from "@storybook/react-vite";
import { I18nextProvider } from "react-i18next";
import { MemoryRouter } from "react-router";
import { expect, fn } from "storybook/test";

import {
  OfflineDataContext,
  type OfflineDataContextValue,
} from "../../offline/offlineDataContext";
import {
  AuthContext,
  type AuthContextValue,
} from "../../modules/identity-access";
import { createAppI18n } from "../../shared/i18n/i18n";
import { ToastProvider } from "../../shared/ui/toast";
import { SessionBanner } from "./AppShell";
import { WaitingChanges } from "./WaitingChanges";

const enI18n = await createAppI18n({ storage: { getItem: () => null } });
const trI18n = await createAppI18n({ storage: { getItem: () => "tr" } });

const erased = (erasure: "complete" | "pending" | "unknown") => ({
  status: "erased" as const,
  store: null,
  erasure,
});

const meta = {
  title: "App shell/Session banner",
  component: SessionBanner,
  parameters: {
    verification: "verified",
    offlineData: { status: "opening", store: null },
  },
  decorators: [
    (Story, context) => (
      <I18nextProvider
        i18n={context.parameters.language === "tr" ? trI18n : enI18n}
      >
        <MemoryRouter>
          <AuthContext
            value={
              {
                sessionVerification: context.parameters.verification as string,
                signOut: fn(),
              } as unknown as AuthContextValue
            }
          >
            <OfflineDataContext
              value={context.parameters.offlineData as OfflineDataContextValue}
            >
              <ToastProvider>
                <div className="min-h-48 bg-canvas text-ink">
                  <Story />
                </div>
              </ToastProvider>
            </OfflineDataContext>
          </AuthContext>
        </MemoryRouter>
      </I18nextProvider>
    ),
  ],
} satisfies Meta<typeof SessionBanner>;

export default meta;

type Story = StoryObj<typeof meta>;

/** One notice says that there is no connection and what waits for it. */
export const Offline: Story = {
  render: () => <WaitingChanges offline />,
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("status")).toHaveTextContent(/offline/u);
  },
};

export const Deleted: Story = {
  parameters: { offlineData: erased("complete") },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("status")).toHaveTextContent(/was deleted/u);
    await expect(
      canvas.getByRole("button", { name: "Sign out" }),
    ).toBeVisible();
  },
};

export const DeletionPending: Story = {
  parameters: { offlineData: erased("pending") },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("button", { name: "Try again" }),
    ).toBeVisible();
  },
};

export const Unknown: Story = {
  parameters: { offlineData: erased("unknown") },
  play: async ({ canvas }) => {
    await expect(
      canvas.queryByRole("button", { name: "Try again" }),
    ).toBeNull();
    await expect(
      canvas.getByRole("button", { name: "Sign out" }),
    ).toBeVisible();
  },
};

export const Turkish: Story = {
  parameters: { language: "tr", offlineData: erased("pending") },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("button", { name: "Çıkış yap" }),
    ).toBeVisible();
  },
};
