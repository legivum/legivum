import type { Meta, StoryObj } from "@storybook/react-vite";
import { I18nextProvider } from "react-i18next";
import { expect, fn, userEvent } from "storybook/test";

import type { WaitingChange } from "../../local/layer/serverLayer";
import {
  ServerLayerContext,
  type ServerLayerValue,
} from "../../local/layer/serverLayerContext";
import { ConnectionContext } from "../../offline";
import { createAppI18n } from "../../shared/i18n/i18n";
import { OfflineSign } from "./OfflineSign";
import { SyncDialog, SyncNotice } from "./Sync";

const en = await createAppI18n({ storage: { getItem: () => null } });
const tr = await createAppI18n({ storage: { getItem: () => "tr" } });

const waiting: WaitingChange = {
  id: "1",
  operation: "applySyncReadingProgress",
  title: "Işık Bahçesi",
  createdAt: "2026-08-17T12:00:00Z",
  state: "waiting",
  isRefused: false,
  followers: 0,
  place: { unit: "Page", value: 90 },
  placeThere: null,
};
const layer = {
  tryNow: () => Promise.resolve(),
  keep: () => Promise.resolve(true),
  discard: () => Promise.resolve(),
} as unknown as ServerLayerValue["layer"];

const meta = {
  title: "App shell/Sync",
  component: SyncDialog,
  args: { onClose: fn() },
  parameters: { isOffline: false, waiting: [waiting] },
  decorators: [
    (Story, { parameters }) => (
      <I18nextProvider i18n={parameters.language === "tr" ? tr : en}>
        <ConnectionContext value={parameters.isOffline as boolean}>
          <ServerLayerContext
            value={{
              layer,
              waiting: parameters.waiting as WaitingChange[],
              decisions: 0,
              inStepAt: "2026-08-17T09:30:00Z",
            }}
          >
            <div className="flex min-h-96 justify-end bg-canvas text-ink">
              <Story />
            </div>
          </ServerLayerContext>
        </ConnectionContext>
      </I18nextProvider>
    ),
  ],
} satisfies Meta<typeof SyncDialog>;

export default meta;

type Story = StoryObj<typeof meta>;

export const Waiting: Story = {
  parameters: { isOffline: true },
  play: async ({ canvas }) => {
    await expect(canvas.getByText(/1 change waits/u)).toBeVisible();
  },
};

export const InStepTurkish: Story = {
  parameters: { language: "tr", waiting: [] },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("button", { name: "Şimdi dene" }),
    ).toBeVisible();
  },
};

export const Sign: Story = {
  parameters: { isOffline: true },
  render: () => <OfflineSign />,
  play: async ({ canvas }) => {
    await userEvent.click(canvas.getByRole("button", { name: "Offline" }));
    await expect(canvas.getByText(/go on reading/u)).toBeVisible();
  },
};

export const Refused: Story = {
  parameters: {
    waiting: [{ ...waiting, state: "conflict", isRefused: true }],
  },
  render: () => <SyncNotice />,
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("status")).toHaveTextContent(
      /not accepted by the server/u,
    );
  },
};
